using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Domain;
using LifeDashboard.Infrastructure.Strava;
using LifeDashboard.Web.Mail;
using LifeDashboard.Web.Push;
using LifeDashboard.Web.Security;
using LifeDashboard.Web.Services;
using LifeDashboard.Web.Users;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LifeDashboard.Web.Tests;

/// <summary>Benutzerkonten: Registrierung, Bestätigung, Login, Passwort vergessen und getrennte Daten je Konto.</summary>
public sealed partial class AccountTests : IDisposable
{
    private const string NewPassword = "neues-passwort-456";

    private readonly RecordingMailTransport mails = new();
    private readonly DashboardFactory factory;

    public AccountTests()
    {
        factory = new DashboardFactory
        {
            PublicBaseUrl = "https://dashboard.example",
            TestServices = services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IMailTransport>(mails));
                MailTests.UseBotMailbox(services);
                services.RemoveAll<INewsProvider>();
                services.AddSingleton<INewsProvider, NoNews>();
            },
        };
    }

    public void Dispose() => factory.Dispose();

    [GeneratedRegex(@"https://dashboard\.example/(konto/bestaetigen\?id=[0-9a-f]{32}&token=[A-Za-z0-9_\-]+)")]
    private static partial Regex ConfirmLink();

    [GeneratedRegex(@"https://dashboard\.example/(passwort/neu\?id=[0-9a-f]{32}&token=[A-Za-z0-9_\-]+)")]
    private static partial Regex ResetLink();

    private static string Body(HttpResponseMessage response) => WebUtility.HtmlDecode(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());

    private async Task<HttpResponseMessage> RegisterAsync(HttpClient client, string email, string password = DashboardFactory.Password, string? repeat = null)
        => await DashboardFactory.PostFormAsync(client, "/registrieren", "register", new()
        {
            ["Email"] = email,
            ["Password"] = password,
            ["Repeat"] = repeat ?? password,
        });

    private string LastLink(string to, Regex pattern)
        => "/" + pattern.Match(mails.Sent.Last(m => m.To == to).TextBody).Groups[1].Value;

    /// <summary>Registriert und bestätigt ein Konto, liefert einen angemeldeten Client.</summary>
    private async Task<HttpClient> NewUserAsync(string email)
    {
        var client = factory.Client();
        (await RegisterAsync(client, email)).StatusCode.Should().Be(HttpStatusCode.OK);
        await client.GetAsync(LastLink(email, ConfirmLink()));
        return await factory.SignedInClientAsync(email);
    }

    [Fact]
    public async Task Registration_needs_the_link_from_the_mail_before_login()
    {
        var client = factory.Client();

        var registered = await RegisterAsync(client, "Neu@Example.at");

        Body(registered).Should().Contain("Fast geschafft");
        var mail = mails.Sent.Should().ContainSingle().Subject;
        mail.To.Should().Be("neu@example.at", "Adressen werden kleingeschrieben gespeichert");
        mail.Subject.Should().Be("Bitte bestätige dein Konto");

        var early = await DashboardFactory.PostLoginAsync(client, DashboardFactory.Password, email: "neu@example.at");
        Body(early).Should().Contain("Bestätigungsmail");

        var confirmed = await client.GetAsync(LastLink("neu@example.at", ConfirmLink()));
        Uri.UnescapeDataString(confirmed.Headers.Location!.ToString()).Should().Contain("Konto bestätigt");

        var login = await DashboardFactory.PostLoginAsync(client, DashboardFactory.Password, email: "NEU@example.at");
        login.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var dashboard = await client.GetAsync("/");
        dashboard.StatusCode.Should().Be(HttpStatusCode.OK);
        Body(dashboard).Should().Contain("neu@example.at");
    }

    [Fact]
    public async Task Confirmation_link_with_wrong_token_does_nothing()
    {
        var client = factory.Client();
        await RegisterAsync(client, "falsch@example.at");
        var link = LastLink("falsch@example.at", ConfirmLink());

        var response = await client.GetAsync(link[..^4] + "AAAA");

        Uri.UnescapeDataString(response.Headers.Location!.ToString()).Should().Contain("ungültig");
        factory.Services.GetRequiredService<AccountStore>().FindByEmail("falsch@example.at")!.EmailConfirmed.Should().BeFalse();
    }

    [Fact]
    public async Task Registration_checks_password_and_address()
    {
        var client = factory.Client();

        Body(await RegisterAsync(client, "kurz@example.at", "zu-kurz")).Should().Contain("mindestens 10 Zeichen");
        Body(await RegisterAsync(client, "anders@example.at", DashboardFactory.Password, "etwas-anderes-123")).Should().Contain("stimmen nicht überein");
        Body(await RegisterAsync(client, "keine-adresse", DashboardFactory.Password)).Should().Contain("gültige E-Mail-Adresse");

        mails.Sent.Should().BeEmpty();
        factory.Services.GetRequiredService<AccountStore>().All.Should().ContainSingle("nur das Admin-Konto");
    }

    [Fact]
    public async Task Registering_a_taken_address_only_notifies_its_owner()
    {
        var client = factory.Client();
        var before = factory.Services.GetRequiredService<AccountStore>().FindByEmail(DashboardFactory.AdminEmail)!;

        var response = await RegisterAsync(client, DashboardFactory.AdminEmail, "fremdes-passwort-789");

        Body(response).Should().Contain("Fast geschafft", "gleiche Antwort wie bei einer neuen Adresse");
        mails.Sent.Should().ContainSingle().Which.Subject.Should().Be("Du hast schon ein Konto");
        factory.Services.GetRequiredService<AccountStore>().FindByEmail(DashboardFactory.AdminEmail).Should().Be(before, "Passwort bleibt");
        (await DashboardFactory.PostLoginAsync(factory.Client(), "fremdes-passwort-789")).StatusCode.Should().Be(HttpStatusCode.OK, "fremdes Passwort gilt nicht");
    }

    [Fact]
    public async Task Password_reset_by_mail_sets_a_new_password_and_ends_old_sessions()
    {
        var old = await factory.SignedInClientAsync();
        var client = factory.Client();

        var request = await DashboardFactory.PostFormAsync(client, "/passwort-vergessen", "forgot", new() { ["Email"] = DashboardFactory.AdminEmail });
        Body(request).Should().Contain("Wenn es zu dieser Adresse ein Konto gibt");
        var link = LastLink(DashboardFactory.AdminEmail, ResetLink());

        var reset = await DashboardFactory.PostFormAsync(client, link, "reset", new()
        {
            ["Password"] = NewPassword,
            ["Repeat"] = NewPassword,
            ["Id"] = Regex.Match(link, "id=([0-9a-f]+)").Groups[1].Value,
            ["Token"] = Uri.UnescapeDataString(Regex.Match(link, "token=([^&]+)").Groups[1].Value),
        });

        reset.StatusCode.Should().Be(HttpStatusCode.Redirect, Body(reset));
        (await old.GetAsync("/")).StatusCode.Should().Be(HttpStatusCode.Redirect, "alte Anmeldung gilt nach dem Passwortwechsel nicht mehr");
        (await DashboardFactory.PostLoginAsync(factory.Client(), DashboardFactory.Password)).StatusCode.Should().Be(HttpStatusCode.OK, "altes Passwort gilt nicht mehr");
        await factory.SignedInClientAsync(password: NewPassword);
        Body(await client.GetAsync(link)).Should().Contain("ungültig oder abgelaufen", "ein Link funktioniert nur einmal");
    }

    [Fact]
    public async Task Password_reset_for_unknown_address_looks_the_same_and_sends_nothing()
    {
        var response = await DashboardFactory.PostFormAsync(factory.Client(), "/passwort-vergessen", "forgot", new() { ["Email"] = "niemand@example.at" });

        Body(response).Should().Contain("Wenn es zu dieser Adresse ein Konto gibt");
        mails.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task Wrong_passwords_lock_only_that_address()
    {
        var attacker = factory.Client();
        for (var i = 0; i < LoginThrottle.MaxFailures; i++)
        {
            await DashboardFactory.PostLoginAsync(attacker, "falsch-falsch", email: "opfer@example.at");
        }

        Body(await DashboardFactory.PostLoginAsync(attacker, "falsch-falsch", email: "opfer@example.at")).Should().Contain("Zu viele Fehlversuche");
        await factory.SignedInClientAsync(); // andere Adressen sind nicht betroffen
    }

    [Fact]
    public async Task Each_account_sees_only_its_own_data()
    {
        var other = await NewUserAsync("zweite@example.at");
        var admin = factory.UserServices();
        var second = factory.UserServices("zweite@example.at");

        // Admin richtet Strava und Digest ein.
        await admin.GetRequiredService<StravaCredentialStore>().SaveAsync("424242", new string('c', 40));
        var sync = admin.GetRequiredService<SyncCoordinator>();
        await sync.SaveUserSettingsAsync((await sync.GetUserSettingsAsync()) with { DigestTimes = [new TimeOnly(5, 55)] });

        // Zweites Konto abonniert Push über die App.
        using var browser = new FakeBrowser();
        var subscribe = await other.PostAsJsonAsync("/push/abo", new { endpoint = "https://web.push.apple.com/zweite", keys = new { p256dh = browser.P256dh, auth = browser.Auth } });
        subscribe.StatusCode.Should().Be(HttpStatusCode.NoContent);

        second.Should().NotBeSameAs(admin);
        (await second.GetRequiredService<StravaCredentialStore>().GetAsync()).Should().BeNull("Strava-Zugang des Admins ist privat");
        (await second.GetRequiredService<SyncCoordinator>().GetUserSettingsAsync()).DigestTimes.Should().NotContain(new TimeOnly(5, 55));
        (await admin.GetRequiredService<PushSubscriptionStore>().GetAllAsync()).Should().BeEmpty("Geräte des zweiten Kontos gehören nicht dem Admin");
        (await second.GetRequiredService<PushSubscriptionStore>().GetAllAsync()).Should().ContainSingle();

        var location = factory.Services.GetRequiredService<DataLocation>();
        var ids = factory.Services.GetRequiredService<AccountStore>().All.Select(a => a.Id).ToList();
        ids.Should().HaveCount(2).And.OnlyHaveUniqueItems();
        ids.Should().AllSatisfy(id => File.Exists(Path.Combine(location.UserDirectory(id), "lifedashboard.db3")).Should().BeTrue());

        // Strava-Verbinden des zweiten Kontos nutzt nicht die Zugangsdaten des Admins.
        var connect = await other.GetAsync("/konten/strava/verbinden");
        connect.Headers.Location?.ToString().Should().NotContain("client_id=424242");
    }

    [Fact]
    public async Task Digest_mail_goes_to_each_account_itself_and_not_to_unconfirmed_ones()
    {
        await NewUserAsync("zweite@example.at");
        await RegisterAsync(factory.Client(), "offen@example.at");
        // Weit weg von der echten Uhrzeit, damit der laufende Hintergrunddienst nicht dazwischenfunkt.
        var slot = new TimeOnly((DateTime.UtcNow.Hour + 12) % 24, 30);
        var clock = new SettableClock(new DateTimeOffset(DateTime.UtcNow.Date.AddDays(3).Add(slot.ToTimeSpan()).AddMinutes(1), TimeSpan.Zero));
        foreach (var email in new[] { DashboardFactory.AdminEmail, "zweite@example.at" })
        {
            var sync = factory.UserServices(email).GetRequiredService<SyncCoordinator>();
            await sync.SaveUserSettingsAsync((await sync.GetUserSettingsAsync()) with { DigestTimes = [slot], DigestPushEnabled = false, DigestMailEnabled = true });
        }

        var before = mails.Sent.Count;
        var service = new DigestPushService(factory.Services.GetRequiredService<UserDirectory>(), clock, NullLogger<DigestPushService>.Instance);
        (await service.RunOnceAsync(CancellationToken.None)).Should().Be(slot);

        mails.Sent.Skip(before).Select(m => m.To).Should().BeEquivalentTo([DashboardFactory.AdminEmail, "zweite@example.at"]);
    }

    [Fact]
    public void Real_services_are_built_for_each_account()
    {
        using var real = new DashboardFactory { Configure = b => b.UseSetting("App:UseDemoData", "false") };
        var services = real.UserServices();

        services.GetRequiredService<SyncCoordinator>().Should().NotBeNull();
        services.GetRequiredService<DigestService>().Should().NotBeNull();
        services.GetRequiredService<IActivityProvider>().Should().NotBeNull();
        services.GetRequiredService<IMarketDataProvider>().Should().NotBeNull();
        services.GetRequiredService<StravaActivitySync>().Should().NotBeNull();
        services.GetRequiredService<MailService>().Should().NotBeNull();
        services.GetRequiredService<WebPushSender>().Should().NotBeNull();
        services.GetServices<IAccountConnector>().Should().NotBeEmpty();
        services.GetServices<ICalendarProvider>().Should().NotBeEmpty();
    }

    private sealed class NoNews : INewsProvider
    {
        public IReadOnlyList<NewsFeed> Feeds => [];

        public Task<NewsSnapshot> GetLatestAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new NewsSnapshot([], [], DateTimeOffset.UtcNow));
    }

    private sealed class SettableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;

        public TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}

public sealed class AccountBootstrapTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"ld-boot-{Guid.NewGuid():N}");

    public AccountBootstrapTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static readonly string Hash = PasswordHash.Create("admin-passwort-1", iterations: 1000);

    [Fact]
    public void Admin_from_env_gets_the_data_from_before_accounts()
    {
        File.WriteAllText(Path.Combine(_dir, "lifedashboard.db3"), "db");
        File.WriteAllText(Path.Combine(_dir, "secrets.dat"), "secrets");
        var store = new AccountStore(Path.Combine(_dir, "accounts.json"));
        var data = new DataLocation(_dir);

        AccountBootstrap.Run(store, data, new AuthOptions { AdminEmail = " Ich@Example.at ", PasswordHash = Hash }, TimeProvider.System, NullLogger.Instance);

        var admin = store.All.Should().ContainSingle().Subject;
        admin.Email.Should().Be("ich@example.at");
        admin.Role.Should().Be(AccountRole.Admin);
        admin.IsActive.Should().BeTrue();
        File.ReadAllText(Path.Combine(data.UserDirectory(admin.Id), "lifedashboard.db3")).Should().Be("db");
        File.ReadAllText(Path.Combine(data.UserDirectory(admin.Id), "secrets.dat")).Should().Be("secrets");
        File.Exists(Path.Combine(_dir, "lifedashboard.db3")).Should().BeFalse();

        // Zweiter Start: nichts passiert, Konto bleibt (auch nach Neuladen der Datei).
        AccountBootstrap.Run(store, data, new AuthOptions { AdminEmail = "ich@example.at", PasswordHash = Hash }, TimeProvider.System, NullLogger.Instance);
        new AccountStore(Path.Combine(_dir, "accounts.json")).All.Should().ContainSingle().Which.Should().Be(admin);
    }

    [Fact]
    public void New_hash_in_env_becomes_the_admin_password_and_ends_sessions()
    {
        var store = new AccountStore(Path.Combine(_dir, "accounts.json"));
        var data = new DataLocation(_dir);
        AccountBootstrap.Run(store, data, new AuthOptions { AdminEmail = "ich@example.at", PasswordHash = Hash }, TimeProvider.System, NullLogger.Instance);
        var before = store.All.Single();

        // Unveränderter Hash: nichts passiert (ein über "Passwort vergessen" gesetztes Passwort bleibt).
        store.Update(before.Id, a => a with { PasswordHash = PasswordHash.Create("selbst-gesetzt-1", iterations: 1000) });
        AccountBootstrap.Run(store, data, new AuthOptions { AdminEmail = "ich@example.at", PasswordHash = Hash }, TimeProvider.System, NullLogger.Instance);
        PasswordHash.Verify("selbst-gesetzt-1", store.All.Single().PasswordHash).Should().BeTrue();

        var changed = PasswordHash.Create("neu-aus-der-env-1", iterations: 1000);
        AccountBootstrap.Run(store, data, new AuthOptions { AdminEmail = "ich@example.at", PasswordHash = changed }, TimeProvider.System, NullLogger.Instance);

        var after = store.All.Single();
        PasswordHash.Verify("neu-aus-der-env-1", after.PasswordHash).Should().BeTrue();
        after.SessionVersion.Should().Be(before.SessionVersion + 1);
    }

    [Fact]
    public void Without_admin_email_old_data_stays_where_it_is()
    {
        File.WriteAllText(Path.Combine(_dir, "secrets.dat"), "secrets");
        var store = new AccountStore(Path.Combine(_dir, "accounts.json"));

        AccountBootstrap.Run(store, new DataLocation(_dir), new AuthOptions { PasswordHash = Hash }, TimeProvider.System, NullLogger.Instance);

        store.All.Should().BeEmpty();
        File.Exists(Path.Combine(_dir, "secrets.dat")).Should().BeTrue();
    }
}
