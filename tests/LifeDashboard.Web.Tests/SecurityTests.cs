using LifeDashboard.Web.Components.Pages;
using LifeDashboard.Web.Security;
using Microsoft.AspNetCore.DataProtection;

namespace LifeDashboard.Web.Tests;

public sealed class PasswordHashTests
{
    [Fact]
    public void Correct_password_is_accepted_and_wrong_one_rejected()
    {
        var hash = PasswordHash.Create("richtig-langes-passwort", iterations: 1000);

        PasswordHash.Verify("richtig-langes-passwort", hash).Should().BeTrue();
        PasswordHash.Verify("falsch", hash).Should().BeFalse();
        PasswordHash.Verify(string.Empty, hash).Should().BeFalse();
    }

    [Fact]
    public void Hash_is_salted_and_contains_no_dollar_sign()
    {
        var a = PasswordHash.Create("gleiches-passwort", iterations: 1000);
        var b = PasswordHash.Create("gleiches-passwort", iterations: 1000);

        a.Should().NotBe(b);
        a.Should().StartWith("pbkdf2-sha256:1000:").And.NotContain("$", "Docker Compose liest $ in der .env als Variable");
        PasswordHash.LooksValid(a).Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("klartext")]
    [InlineData("pbkdf2-sha256:abc:salt:hash")]
    [InlineData("pbkdf2-sha256:1000:!!!:???")]
    [InlineData("md5:1000:AAAA:BBBB")]
    public void Invalid_hashes_never_match(string? encoded)
    {
        PasswordHash.Verify("klartext", encoded).Should().BeFalse();
        PasswordHash.LooksValid(encoded).Should().Be(encoded == "pbkdf2-sha256:1000:!!!:???");
    }
}

public sealed class LoginThrottleTests
{
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void Locks_after_five_failures_and_unlocks_after_fifteen_minutes()
    {
        var time = new ManualTime();
        var throttle = new LoginThrottle(time);

        for (var i = 0; i < LoginThrottle.MaxFailures - 1; i++)
        {
            throttle.RegisterFailure("a@example.at");
        }

        throttle.IsLocked("a@example.at", out _).Should().BeFalse();
        throttle.RegisterFailure("a@example.at");
        throttle.IsLocked("a@example.at", out var remaining).Should().BeTrue();
        remaining.Should().Be(LoginThrottle.LockDuration);

        time.Now += LoginThrottle.LockDuration;
        throttle.IsLocked("a@example.at", out _).Should().BeFalse();
        throttle.RegisterFailure("a@example.at");
        throttle.IsLocked("a@example.at", out _).Should().BeFalse("nach Ablauf der Sperre beginnt die Zählung neu");
    }

    [Fact]
    public void Successful_login_resets_the_counter()
    {
        var throttle = new LoginThrottle(new ManualTime());
        for (var i = 0; i < LoginThrottle.MaxFailures - 1; i++)
        {
            throttle.RegisterFailure("a@example.at");
        }

        throttle.Reset("a@example.at");
        throttle.RegisterFailure("a@example.at");

        throttle.IsLocked("a@example.at", out _).Should().BeFalse();
    }
}

public sealed class FileSecureTokenStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"ld-store-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public async Task Values_survive_a_restart_and_are_encrypted_on_disk()
    {
        var protection = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(_dir, "keys")));
        var path = Path.Combine(_dir, "secrets.dat");
        await new FileSecureTokenStore(protection, path).SetAsync("oauth:Google", "GEHEIMES-TOKEN");

        var reopened = new FileSecureTokenStore(protection, path);

        (await reopened.GetAsync("oauth:Google")).Should().Be("GEHEIMES-TOKEN");
        (await File.ReadAllTextAsync(path)).Should().NotContain("GEHEIMES-TOKEN").And.NotContain("oauth:Google");
    }

    [Fact]
    public async Task Remove_deletes_the_value()
    {
        var protection = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(_dir, "keys")));
        var path = Path.Combine(_dir, "secrets.dat");
        var store = new FileSecureTokenStore(protection, path);
        await store.SetAsync("a", "1");
        await store.SetAsync("b", "2");

        await store.RemoveAsync("a");

        var reopened = new FileSecureTokenStore(protection, path);
        (await reopened.GetAsync("a")).Should().BeNull();
        (await reopened.GetAsync("b")).Should().Be("2");
    }

    [Fact]
    public async Task Missing_file_means_empty_store()
        => (await new FileSecureTokenStore(DataProtectionProvider.Create("test"), Path.Combine(_dir, "nichts.dat")).GetAsync("x")).Should().BeNull();
}

public sealed class ReturnUrlTests
{
    [Theory]
    [InlineData("/sync", "/sync")]
    [InlineData("/konten/google/verbinden", "/konten/google/verbinden")]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("https://boese.example", "/")]
    [InlineData("//boese.example", "/")]
    [InlineData("/\\boese.example", "/")]
    public void Only_local_paths_are_allowed(string? input, string expected)
        => LoginPage.SafeReturnUrl(input).Should().Be(expected);
}
