using System.Globalization;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Common;
using LifeDashboard.Infrastructure;
using LifeDashboard.Web;
using LifeDashboard.Web.Accounts;
using LifeDashboard.Web.Components;
using LifeDashboard.Web.Export;
using LifeDashboard.Web.Mail;
using LifeDashboard.Web.Push;
using LifeDashboard.Web.Security;
using LifeDashboard.Web.Users;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

// Hilfsbefehl: Passwort-Hash für die .env erzeugen. Passwort kommt über die Standardeingabe (nicht als Argument,
// sonst stünde es in der Prozessliste bzw. Shell-History). Beispiel: siehe deploy/set-password.sh.
if (args is ["--hash-password", ..])
{
    var password = Console.In.ReadToEnd().TrimEnd('\r', '\n');
    if (password.Length < AccountService.MinPasswordLength)
    {
        Console.Error.WriteLine($"Passwort zu kurz (mindestens {AccountService.MinPasswordLength} Zeichen).");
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
var data = new DataLocation(dataDirectory);

builder.Services.Configure<WebOptions>(builder.Configuration.GetSection(WebOptions.Section));
builder.Services.Configure<MailOptions>(builder.Configuration.GetSection(MailOptions.Section));
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection(AuthOptions.Section));
builder.Services.AddLifeDashboardOptions(builder.Configuration);

// Schlüssel für Login-Cookies, OAuth-Zwischenstand und die Token-Speicher. Liegen im Datenordner (Volume),
// damit Anmeldungen und gespeicherte Tokens einen Neustart überstehen. Gemeinsam für alle Benutzer.
builder.Services.AddDataProtection()
    .SetApplicationName("LifeDashboard")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDirectory, "keys")));

// Benutzerkonten (accounts.json) und je Benutzer ein eigener Container mit eigener Datenbank und secrets.dat
// unter users/<id>/ (siehe UserDirectory). Seiten und Endpunkte bekommen die Dienste des angemeldeten Benutzers.
builder.Services.AddSingleton(data);
builder.Services.AddSingleton(_ => new AccountStore(Path.Combine(dataDirectory, "accounts.json")));
builder.Services.AddSingleton<UserDirectory>();
builder.Services.AddSingleton<AccountService>();
builder.Services.AddSingleton<AccountAdminService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CurrentUser>();
CurrentUser.AddForwardedUserServices(builder.Services);

// Zustandslos, für alle gleich.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddExport();

// E-Mail-Bot: ein Bot-Postfach aus der .env (MailOptions) für alle Benutzer.
builder.Services.AddSingleton<IMailTransport, SmtpMailTransport>();
builder.Services.AddSingleton(_ => new MailLog(Path.Combine(dataDirectory, "mail-log.db3")));
builder.Services.AddSingleton<MailSender>();

// Hintergrunddienste laufen für alle aktiven Konten: Digest zu den eingestellten Uhrzeiten, Strava-Abgleich, Aufgaben-Erinnerungen.
builder.Services.AddSingleton<DigestPushService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DigestPushService>());
builder.Services.AddHostedService<StravaSyncService>();
builder.Services.AddSingleton<TodoReminderService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<TodoReminderService>());
builder.Services.AddSingleton<WeeklyReviewScheduler>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<WeeklyReviewScheduler>());

// Login: E-Mail + Passwort, Cookie. Bei jeder Anfrage wird geprüft, ob das Konto noch aktiv ist.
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
        options.Events.OnValidatePrincipal = AccountEndpoints.ValidateAsync;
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

// Admin-Konto aus der .env anlegen und Daten aus der Zeit vor den Konten übernehmen (vor dem ersten Zugriff).
var authOptions = builder.Configuration.GetSection(AuthOptions.Section).Get<AuthOptions>() ?? new AuthOptions();
var accounts = app.Services.GetRequiredService<AccountStore>();
AccountBootstrap.Run(accounts, data, authOptions, TimeProvider.System, app.Logger);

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
app.MapAccounts();
app.MapAccountLinks();
app.MapExports();
app.MapPush();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

// SQLite-Migrationen aller Konten beim Start ausführen, damit Fehler sofort sichtbar sind.
foreach (var (_, services) in app.Services.GetRequiredService<UserDirectory>().Active())
{
    await services.GetRequiredService<IUserSettingsStore>().LoadAsync();
}

await app.RunAsync();
return 0;

/// <summary>Für Integrationstests (WebApplicationFactory).</summary>
public partial class Program;
