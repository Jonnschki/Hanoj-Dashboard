using System.Net;
using System.Text.RegularExpressions;
using LifeDashboard.Web.Accounts;
using LifeDashboard.Web.Security;
using LifeDashboard.Web.Users;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LifeDashboard.Web.Tests;

/// <summary>Startet die echte Web-App im Testserver (Demo-Daten, kein Netzwerk) mit eigenem Datenordner.</summary>
public sealed class DashboardFactory : WebApplicationFactory<Program>
{
    public const string Password = "test-passwort-123";

    /// <summary>Admin-Konto aus der Konfiguration (wie ADMIN_EMAIL in der .env).</summary>
    public const string AdminEmail = "admin@example.at";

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
        builder.UseSetting("Auth:AdminEmail", AdminEmail);
        builder.UseSetting("Auth:PasswordHash", Hash);
        builder.UseSetting("App:UseDemoData", "true");
        builder.UseSetting("MarketData:Provider", "Demo");
        builder.UseSetting("Google:ClientId", "google-client");
        builder.UseSetting("Google:ClientSecret", "google-secret");
        Configure?.Invoke(builder);
        if (TestServices is not null)
        {
            // Für die App und für jeden Benutzer-Container.
            builder.ConfigureTestServices(TestServices);
            builder.ConfigureTestServices(services => services.AddSingleton(new UserServicesHook(TestServices)));
        }
    }

    /// <summary>Optional: weitere Einstellungen für einen Test.</summary>
    public Action<IWebHostBuilder>? Configure { get; init; }

    /// <summary>Dienste eines Kontos (Standard: Admin).</summary>
    public IServiceProvider UserServices(string email = AdminEmail)
    {
        var accounts = Services.GetRequiredService<AccountStore>();
        return Services.GetRequiredService<UserDirectory>().For(accounts.FindByEmail(email) ?? throw new InvalidOperationException($"Kein Konto {email}"));
    }

    /// <summary>Adresse, unter der der Test-Client die App aufruft.</summary>
    public Uri BaseAddress { get; init; } = new("http://localhost");

    public HttpClient Client() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true, BaseAddress = BaseAddress });

    /// <summary>Meldet sich über das echte Login-Formular an (inkl. Antiforgery-Token).</summary>
    public async Task<HttpClient> SignedInClientAsync(string email = AdminEmail, string password = Password)
    {
        var client = Client();
        var response = await PostLoginAsync(client, password, email: email);
        response.StatusCode.Should().Be(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync());
        return client;
    }

    public static async Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string password, string returnUrl = "/", string email = AdminEmail)
        => await PostFormAsync(client, "/login", "login", new()
        {
            ["Email"] = email,
            ["Password"] = password,
            ["ReturnUrl"] = returnUrl,
        });

    /// <summary>Schickt ein Blazor-SSR-Formular ab (holt vorher Seite und Antiforgery-Token).</summary>
    public static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string path, string formName, Dictionary<string, string> fields)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(fields);
        var page = await client.GetStringAsync(path);
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        fields["_handler"] = formName;
        fields["__RequestVerificationToken"] = token;
        return await client.PostAsync(path, new FormUrlEncodedContent(fields));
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
    [InlineData("/finanzen/position")]
    [InlineData("/finanzen/import")]
    [InlineData("/finanzen/kategorien")]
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
    public async Task Privacy_page_is_public_for_the_google_consent_screen()
    {
        var response = await factory.Client().GetAsync("/datenschutz");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Zugriff widerrufen");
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
        (await dashboard.Content.ReadAsStringAsync()).Should().Contain("Aktualisieren").And.Contain("href=\"sync?autostart=true\"", "Sync mit einem Tippen vom Dashboard");
    }

    [Theory]
    [InlineData("/sport", "Sport")]
    [InlineData("/einstellungen", "Strava &amp; Sport")]
    [InlineData("/digest", "Daily Digest")]
    [InlineData("/finanzen", "href=\"finanzen/position\"")]
    [InlineData("/finanzen", "href=\"finanzen/import\"")]
    [InlineData("/finanzen/position", "Einstandspreis")]
    [InlineData("/finanzen/import", "CSV-Datei")]
    [InlineData("/finanzen/kategorien", "Regel merken")]
    [InlineData("/news", "aria-label=\"Region\"")]
    [InlineData("/mehr", "Finanzen")]
    [InlineData("/mehr", "href=\"rueckblick\"")]
    [InlineData("/mehr", "href=\"gewohnheiten\"")]
    [InlineData("/gewohnheiten", "href=\"gewohnheiten/neu\"")]
    [InlineData("/gewohnheiten/neu", "Wie oft?")]
    [InlineData("/gewohnheiten/gibt-es-nicht", "nicht gefunden")]
    public async Task Pages_render_for_signed_in_user(string path, string expected)
    {
        var client = await factory.SignedInClientAsync();

        var response = await client.GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain(expected);
    }

    [Fact]
    public async Task Habit_detail_page_shows_history_and_yesterday_action()
    {
        var store = factory.UserServices().GetRequiredService<LifeDashboard.Infrastructure.Persistence.SqliteHabitStore>();
        var reading = (await store.GetHabitsAsync()).First(h => h.Name == "Lesen");
        var client = await factory.SignedInClientAsync();

        var list = await (await client.GetAsync("/gewohnheiten")).Content.ReadAsStringAsync();
        var detail = await client.GetAsync($"/gewohnheiten/{reading.Id}");

        list.Should().Contain($"href=\"gewohnheiten/{reading.Id}\"").And.NotContain("Gestern nachtragen", "nachtragen geht nur noch in den Details");
        detail.StatusCode.Should().Be(HttpStatusCode.OK);
        (await detail.Content.ReadAsStringAsync()).Should().Contain("Serie").And.Contain("Diese Woche").And.Contain("Gestern erledigt").And.Contain("Archivieren");
    }

    [Fact]
    public async Task Strava_credentials_from_settings_are_used_for_connecting()
    {
        await factory.UserServices().GetRequiredService<LifeDashboard.Infrastructure.Strava.StravaCredentialStore>().SaveAsync("424242", new string('c', 40));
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

    /// <summary>Meldet der Proxy Schema oder Port anders, darf keine Weiterleitungsschleife entstehen (Cookies hängen nur am Hostnamen).</summary>
    [Fact]
    public async Task Connect_on_same_host_with_other_scheme_goes_to_provider()
    {
        using var factory = new DashboardFactory
        {
            PublicBaseUrl = "https://dashboard.tailnet-name.ts.net",
            BaseAddress = new Uri("http://dashboard.tailnet-name.ts.net:8080"),
        };
        var client = await factory.SignedInClientAsync();

        var response = await client.GetAsync("/konten/google/verbinden");

        response.Headers.Location!.ToString().Should().StartWith("https://accounts.google.com/")
            .And.Contain(Uri.EscapeDataString("https://dashboard.tailnet-name.ts.net/konten/google/callback"));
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
