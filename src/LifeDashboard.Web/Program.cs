using System.Globalization;
using LifeDashboard.Web.Mail;
using LifeDashboard.Web.Services;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Infrastructure;
using LifeDashboard.Web;
using LifeDashboard.Web.Accounts;
using LifeDashboard.Web.Components;
using LifeDashboard.Web.Export;
using LifeDashboard.Web.Platform;
using LifeDashboard.Web.Push;
using LifeDashboard.Web.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

// Hilfsbefehl: Passwort-Hash für die .env erzeugen. Passwort kommt über die Standardeingabe (nicht als Argument,
// sonst stünde es in der Prozessliste bzw. Shell-History). Beispiel: siehe deploy/set-password.sh.
if (args is ["--hash-password", ..])
{
    var password = Console.In.ReadToEnd().TrimEnd('\r', '\n');
    if (password.Length < 10)
    {
        Console.Error.WriteLine("Passwort zu kurz (mindestens 10 Zeichen).");
        return 2;
    }

    Console.WriteLine(PasswordHash.Create(password));
    return 0;
}

var builder = WebApplication.CreateBuilder(args);

// Deutsch (Österreich) für Zahlen und Datumsangaben, wie die App auf einem deutschsprachigen Windows.
var culture = CultureInfo.GetCultureInfo("de-AT");
CultureInfo.DefaultThreadCurrentCulture = culture;
CultureInfo.DefaultThreadCurrentUICulture = culture;

var web = builder.Configuration.GetSection(WebOptions.Section).Get<WebOptions>() ?? new WebOptions();
var dataDirectory = Path.GetFullPath(string.IsNullOrWhiteSpace(web.DataDirectory) ? Path.Combine(builder.Environment.ContentRootPath, "data") : web.DataDirectory);
Directory.CreateDirectory(dataDirectory);

builder.Services.Configure<WebOptions>(builder.Configuration.GetSection(WebOptions.Section));
builder.Services.Configure<MailOptions>(builder.Configuration.GetSection(MailOptions.Section));
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection(AuthOptions.Section));

// Schlüssel für Login-Cookies, OAuth-Zwischenstand und den Token-Speicher. Liegen im Datenordner (Volume),
// damit Anmeldungen und gespeicherte Tokens einen Neustart überstehen.
builder.Services.AddDataProtection()
    .SetApplicationName("LifeDashboard")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDirectory, "keys")));

// Core + Infrastructure wie in der App; Anmeldung über Rückleitung an die Web-Adresse.
builder.Services.AddLifeDashboard(builder.Configuration, Path.Combine(dataDirectory, "lifedashboard.db3"), SignInMode.Web);
builder.Services.AddSingleton<ISecureTokenStore>(sp => new FileSecureTokenStore(sp.GetRequiredService<IDataProtectionProvider>(), Path.Combine(dataDirectory, "secrets.dat")));
builder.Services.AddSingleton<IUrlLauncher, UnsupportedUrlLauncher>();

// Push-Benachrichtigungen an die Geräte (Home-Bildschirm-App, Browser). Abos und VAPID-Schlüssel in secrets.dat.
builder.Services.AddSingleton<PushSubscriptionStore>();
builder.Services.AddHttpClient<WebPushSender>(client => client.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddTransient<INotificationService, WebPushNotificationService>();

// Gemeinsame Dienste (Services/). Ein Benutzer → Singletons.
builder.Services.AddSingleton<SyncCoordinator>();
builder.Services.AddSingleton<NewsCoordinator>();
builder.Services.AddSingleton<DigestService>();

// Digest-Push zu den Uhrzeiten aus den Einstellungen (prüft jede Minute).
builder.Services.AddSingleton<DigestPushService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DigestPushService>());

// Strava: Zugangsdaten aus den Einstellungen übernehmen, Aktivitäten alle 30 Minuten abgleichen.
builder.Services.AddHostedService<StravaSyncService>();
builder.Services.AddSingleton(SportAccess.FromServices); // Sport bleibt gesperrt, bis Strava angebunden ist

// E-Mail-Bot: Bot-Postfach aus der .env (MailOptions), Empfänger erst nach Bestätigung
builder.Services.AddSingleton<MailStore>();
builder.Services.AddSingleton<IMailTransport, SmtpMailTransport>();
builder.Services.AddSingleton<MailService>();

// Login: ein Benutzer, Passwort-Hash aus der Konfiguration, Cookie.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<LoginThrottle>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.LogoutPath = "/abmelden";
        options.AccessDeniedPath = "/login";
        options.Cookie.Name = "ld_auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromDays(Math.Max(1, builder.Configuration.GetValue<int?>("Auth:SessionDays") ?? 30));
        options.SlidingExpiration = true;
    });
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services.AddCascadingAuthenticationState();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(options => options.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(10));

// Hinter Caddy: Schema (https) und Client-IP aus den Weiterleitungs-Headern übernehmen.
// Die App ist nur im internen Docker-Netz erreichbar (kein veröffentlichter Port), daher alle Absender zulassen.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

var authOptions = builder.Configuration.GetSection(AuthOptions.Section).Get<AuthOptions>() ?? new AuthOptions();
if (!PasswordHash.LooksValid(authOptions.PasswordHash))
{
    app.Logger.LogWarning("Kein gültiger Passwort-Hash konfiguriert (Auth__PasswordHash). Login ist nicht möglich, siehe README.");
}

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/fehler", createScopeForErrors: true);
}

app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers.XContentTypeOptions = "nosniff";
    headers.XFrameOptions = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    await next();
});

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets().AllowAnonymous();
app.MapGet("/health", () => Results.Text("ok")).AllowAnonymous();
app.MapPost("/abmelden", async (HttpContext context) =>
{
    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/login");
});
app.MapAccountLinks();
app.MapExports();
app.MapPush();
app.MapMail();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

// SQLite-Migrationen beim Start ausführen (wie in der App beim ersten Zugriff), damit Fehler sofort sichtbar sind.
await app.Services.GetRequiredService<IUserSettingsStore>().LoadAsync();

await app.RunAsync();
return 0;

/// <summary>Für Integrationstests (WebApplicationFactory).</summary>
public partial class Program;
