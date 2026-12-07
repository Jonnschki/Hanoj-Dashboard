using System.Net;
using System.Text.RegularExpressions;
using LifeDashboard.Web.Accounts;
using LifeDashboard.Web.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LifeDashboard.Web.Tests;

/// <summary>Startet die echte Web-App im Testserver (Demo-Daten, kein Netzwerk) mit eigenem Datenordner.</summary>
public sealed class DashboardFactory : WebApplicationFactory<Program>
{
    public const string Password = "test-passwort-123";

    private static readonly string Hash = PasswordHash.Create(Password, iterations: 1000);

    public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), $"ld-web-{Guid.NewGuid():N}");

    public string PublicBaseUrl { get; init; } = "http://localhost";

    /// <summary>Optional: Dienste für einen Test ersetzen (z. B. Nachrichten ohne Netzwerk).</summary>
    public Action<IServiceCollection>? TestServices { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Web:DataDirectory", DataDirectory);
        builder.UseSetting("Web:PublicBaseUrl", PublicBaseUrl);
        builder.UseSetting("Auth:PasswordHash", Hash);
        builder.UseSetting("App:UseDemoData", "true");
        builder.UseSetting("MarketData:Provider", "Demo");
        builder.UseSetting("Google:ClientId", "google-client");
        builder.UseSetting("Google:ClientSecret", "google-secret");
        if (TestServices is not null)
        {
            builder.ConfigureTestServices(TestServices);
        }
    }

    /// <summary>Adresse, unter der der Test-Client die App aufruft.</summary>
    public Uri BaseAddress { get; init; } = new("http://localhost");

    public HttpClient Client() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true, BaseAddress = BaseAddress });

    /// <summary>Meldet sich über das echte Login-Formular an (inkl. Antiforgery-Token).</summary>
    public async Task<HttpClient> SignedInClientAsync()
    {
        var client = Client();
        var response = await PostLoginAsync(client, Password);
        response.StatusCode.Should().Be(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync());
        return client;
    }

    public static async Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string password, string returnUrl = "/")
    {
        var page = await client.GetStringAsync("/login");
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        return await client.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "login",
            ["__RequestVerificationToken"] = token,
            ["Password"] = password,
            ["ReturnUrl"] = returnUrl,
        }));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // SQLite-Datei kann unter Windows noch kurz gesperrt sein – Temp-Ordner, egal.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

public sealed class WebAppTests(DashboardFactory factory) : IClassFixture<DashboardFactory>
{
    [Theory]
    [InlineData("/")]
    [InlineData("/einstellungen")]
    [InlineData("/export/termine.csv")]
    [InlineData("/konten/google/verbinden")]
    public async Task Everything_requires_login(string path)
    {
        var response = await factory.Client().GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().Contain("/login?ReturnUrl=");
    }

    [Fact]
    public async Task Health_and_login_page_are_public()
    {
        var client = factory.Client();

        (await client.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);
        var login = await client.GetAsync("/login");
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        login.Headers.GetValues("X-Frame-Options").Should().Contain("DENY");
    }

    [Fact]
    public async Task Wrong_password_is_rejected()
    {
        var client = factory.Client();

        var response = await DashboardFactory.PostLoginAsync(client, "falsch-falsch");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Passwort falsch");
        (await client.GetAsync("/")).StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task Correct_password_opens_the_dashboard_and_return_url_is_kept()
    {
        var client = factory.Client();

        var login = await DashboardFactory.PostLoginAsync(client, DashboardFactory.Password, "/sync");

        login.Headers.Location!.ToString().Should().EndWith("/sync");
        var dashboard = await client.GetAsync("/");
        dashboard.StatusCode.Should().Be(HttpStatusCode.OK);
        (await dashboard.Content.ReadAsStringAsync()).Should().Contain("Aktualisieren");
    }

    [Theory]
    [InlineData("/sport", "Sport")]
    [InlineData("/einstellungen", "Strava &amp; Sport")]
    [InlineData("/digest", "Daily Digest")]
    public async Task Pages_render_for_signed_in_user(string path, string expected)
    {
        var client = await factory.SignedInClientAsync();

        var response = await client.GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain(expected);
    }

    [Fact]
    public async Task Strava_credentials_from_settings_are_used_for_connecting()
    {
        await factory.Services.GetRequiredService<LifeDashboard.Infrastructure.Strava.StravaCredentialStore>().SaveAsync("424242", new string('c', 40));
        var client = await factory.SignedInClientAsync();

        var response = await client.GetAsync("/konten/strava/verbinden");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().StartWith("https://www.strava.com/oauth/authorize").And.Contain("client_id=424242");
    }

    [Fact]
    public async Task Export_downloads_a_file()
    {
        var client = await factory.SignedInClientAsync();

        var response = await client.GetAsync("/export/termine.csv");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        response.Content.Headers.ContentDisposition!.FileName.Should().StartWith("Termine_").And.EndWith(".csv");
    }

    [Fact]
    public async Task Connecting_google_redirects_to_google_with_web_callback_and_pending_cookie()
    {
        var client = await factory.SignedInClientAsync();

        var response = await client.GetAsync("/konten/google/verbinden");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var location = response.Headers.Location!.ToString();
        location.Should().StartWith("https://accounts.google.com/")
            .And.Contain("redirect_uri=http%3A%2F%2Flocalhost%2Fkonten%2Fgoogle%2Fcallback")
            .And.Contain("code_challenge=");
        response.Headers.GetValues("Set-Cookie").Should().Contain(c => c.StartsWith(AccountLinkEndpoints.CookieName + "=", StringComparison.Ordinal) && c.Contains("httponly", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Callback_with_forged_state_does_not_connect()
    {
        var client = await factory.SignedInClientAsync();
        (await client.GetAsync("/konten/google/verbinden")).StatusCode.Should().Be(HttpStatusCode.Redirect);

        var response = await client.GetAsync("/konten/google/callback?code=EVIL&state=forged");

        response.Headers.Location!.ToString().Should().StartWith("/einstellungen?meldung=").And.Contain("Ung%C3%BCltige%20Antwort");
    }

    [Fact]
    public async Task Callback_without_pending_login_is_rejected()
    {
        var client = await factory.SignedInClientAsync();

        var response = await client.GetAsync("/konten/google/callback?code=X&state=Y");

        Uri.UnescapeDataString(response.Headers.Location!.ToString()).Should().Contain("Anmeldung abgelaufen");
    }

    [Fact]
    public async Task Unknown_provider_is_not_found()
    {
        var client = await factory.SignedInClientAsync();

        (await client.GetAsync("/konten/facebook/verbinden")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}

/// <summary>Aufruf über eine andere Adresse (z. B. IP im Heimnetz): Login muss über die feste Adresse laufen.</summary>
public sealed class PublicBaseUrlTests
{
    [Fact]
    public async Task Connect_from_other_host_moves_to_public_base_url()
    {
        using var factory = new DashboardFactory { PublicBaseUrl = "https://server.tailnet-name.ts.net:8443" };
        var client = await factory.SignedInClientAsync();

        var response = await client.GetAsync("/konten/google/verbinden");

        response.Headers.Location!.ToString().Should().Be("https://server.tailnet-name.ts.net:8443/konten/google/verbinden");
    }

    /// <summary>Eigenes Gerät im Tailnet: feste Adresse ohne Port, Aufruf über genau diese Adresse.</summary>
    [Fact]
    public async Task Connect_on_public_base_url_without_port_goes_to_provider()
    {
        using var factory = new DashboardFactory
        {
            PublicBaseUrl = "https://dashboard.tailnet-name.ts.net",
            BaseAddress = new Uri("https://dashboard.tailnet-name.ts.net"),
        };
        var client = await factory.SignedInClientAsync();

        var response = await client.GetAsync("/konten/google/verbinden");

        var location = response.Headers.Location!.ToString();
        location.Should().StartWith("https://accounts.google.com/")
            .And.Contain(Uri.EscapeDataString("https://dashboard.tailnet-name.ts.net/konten/google/callback"));
    }
}
