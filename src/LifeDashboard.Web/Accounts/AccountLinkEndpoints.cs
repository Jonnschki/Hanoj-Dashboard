using System.Text.Json;
using LifeDashboard.Web.Services;
using LifeDashboard.Web.Users;
using LifeDashboard.Core.Domain;
using LifeDashboard.Infrastructure.Auth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace LifeDashboard.Web.Accounts;

/// <summary>
/// Konten verbinden (Microsoft, Google, Strava) in der Web-App:
/// <c>/konten/{anbieter}/verbinden</c> leitet zum Anbieter, <c>/konten/{anbieter}/callback</c> nimmt die Antwort entgegen.
/// State und PKCE-Verifier liegen dazwischen verschlüsselt und höchstens 10 Minuten gültig in einem Cookie.
/// </summary>
public static class AccountLinkEndpoints
{
    public const string CookieName = "ld_oauth";
    private const string CookiePath = "/konten";
    private static readonly TimeSpan PendingLifetime = TimeSpan.FromMinutes(10);

    public static IEndpointRouteBuilder MapAccountLinks(this IEndpointRouteBuilder app)
    {
        app.MapGet("/konten/{provider}/verbinden", Start);
        app.MapGet("/konten/{provider}/callback", CallbackAsync);
        return app;
    }

    /// <summary>"microsoft" / "google" / "strava" → Anbieter (andere Werte: null).</summary>
    public static ProviderKind? ParseProvider(string? value) => value?.ToLowerInvariant() switch
    {
        "microsoft" => ProviderKind.Microsoft,
        "google" => ProviderKind.Google,
        "strava" => ProviderKind.Strava,
        _ => null,
    };

    /// <summary>Basisadresse für die Rückleitung: <see cref="WebOptions.PublicBaseUrl"/>, sonst die aufgerufene Adresse.</summary>
    public static Uri BaseUrl(HttpRequest request, WebOptions options)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);
        return Uri.TryCreate(options.PublicBaseUrl?.Trim().TrimEnd('/'), UriKind.Absolute, out var configured)
            ? configured
            : new Uri($"{request.Scheme}://{request.Host}");
    }

    private static IResult Start(string provider, HttpContext context, CurrentUser user, IOptions<WebOptions> options, IDataProtectionProvider protection)
    {
        if (ParseProvider(provider) is not { } kind || user.Services.GetKeyedService<OAuthSession>(kind) is not { } session)
        {
            return Results.NotFound();
        }

        // Der Login muss über die feste Adresse laufen, sonst landet das Cookie auf einem anderen Host als die Rückleitung.
        // Verglichen wird nur der Hostname: Cookies gelten unabhängig von Port und Schema. So entsteht auch keine
        // Weiterleitungsschleife, falls der Proxy das Schema (X-Forwarded-Proto) oder den Port anders meldet.
        var baseUrl = BaseUrl(context.Request, options.Value);
        if (!SameHost(baseUrl, context.Request))
        {
            return Results.Redirect(new Uri(baseUrl, context.Request.Path).ToString());
        }

        var redirect = new Uri(baseUrl, $"/konten/{kind.ToString().ToLowerInvariant()}/callback");
        var request = session.TryCreateAuthorizationRequest(redirect);
        if (request.IsFailure)
        {
            return BackToSettings(request.Error.Message);
        }

        var pending = new PendingLogin(user.Account!.Id, kind, request.Value.State, request.Value.CodeVerifier, request.Value.RedirectUri.ToString());
        var protector = Protector(protection);
        context.Response.Cookies.Append(CookieName, protector.Protect(JsonSerializer.Serialize(pending), PendingLifetime), new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax, // Rückleitung des Anbieters ist eine Top-Level-Navigation (GET)
            Path = CookiePath,
            MaxAge = PendingLifetime,
            IsEssential = true,
        });
        return Results.Redirect(request.Value.AuthorizeUrl.ToString());
    }

    private static async Task<IResult> CallbackAsync(string provider, HttpContext context, CurrentUser user, IDataProtectionProvider protection, SyncCoordinator sync)
    {
        if (ParseProvider(provider) is not { } kind || user.Services.GetKeyedService<OAuthSession>(kind) is not { } session)
        {
            return Results.NotFound();
        }

        var pending = ReadPending(context, protection);
        context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = CookiePath });
        if (pending is null || pending.Provider != kind || pending.UserId != user.Account?.Id)
        {
            return BackToSettings($"{kind}: Anmeldung abgelaufen oder in einem anderen Browser gestartet. Bitte erneut verbinden.");
        }

        var parameters = context.Request.Query.ToDictionary(q => q.Key, q => q.Value.ToString(), StringComparer.Ordinal);
        var request = new OAuthAuthorizationRequest(new Uri(pending.RedirectUri), new Uri(pending.RedirectUri), pending.State, pending.CodeVerifier);
        var result = await session.CompleteSignInAsync(request, parameters, context.RequestAborted);

        // Neue Kalender sofort in Auswahl, Dashboard und Sync berücksichtigen.
        sync.InvalidateCalendars();
        return BackToSettings(result.IsSuccess ? $"{Label(kind)} verbunden als {result.Value.DisplayName}." : result.Error.Message);
    }

    private static PendingLogin? ReadPending(HttpContext context, IDataProtectionProvider protection)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out var value) || string.IsNullOrEmpty(value))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<PendingLogin>(Protector(protection).Unprotect(value));
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException)
        {
            return null; // abgelaufen oder manipuliert
        }
    }

    private static ITimeLimitedDataProtector Protector(IDataProtectionProvider protection)
        => protection.CreateProtector("LifeDashboard.OAuthPending.v1").ToTimeLimitedDataProtector();

    private static bool SameHost(Uri baseUrl, HttpRequest request)
        => string.Equals(baseUrl.Host, request.Host.Host, StringComparison.OrdinalIgnoreCase);

    private static IResult BackToSettings(string message) => Results.Redirect($"/einstellungen?meldung={Uri.EscapeDataString(message)}");

    /// <summary>Anzeigename des Anbieters (wie in der App).</summary>
    public static string Label(ProviderKind kind) => kind switch
    {
        ProviderKind.Microsoft => "Microsoft 365 / Outlook",
        ProviderKind.Google => "Google Kalender",
        ProviderKind.Strava => "Strava",
        _ => kind.ToString(),
    };

    // UserId: Die Rückleitung zählt nur für das Konto, das die Anmeldung gestartet hat.
    private sealed record PendingLogin(string UserId, ProviderKind Provider, string State, string? CodeVerifier, string RedirectUri);
}
