using System.Security.Claims;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Digest;
using LifeDashboard.Infrastructure.Persistence;
using LifeDashboard.Infrastructure.Strava;
using LifeDashboard.Web.Accounts;
using LifeDashboard.Web.Mail;
using LifeDashboard.Web.Push;
using LifeDashboard.Web.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace LifeDashboard.Web.Users;

/// <summary>
/// Der angemeldete Benutzer der aktuellen Anfrage bzw. Blazor-Verbindung und seine Dienste.
/// Ohne Anmeldung gibt es keine Dienste (Ausnahme statt fremder Daten).
/// </summary>
public sealed class CurrentUser(IHttpContextAccessor http, AuthenticationStateProvider authState, AccountStore accounts, UserDirectory users)
{
    public const string SessionVersionClaim = "ld_sv";

    private Account? _account;
    private bool _resolved;

    /// <summary>Aktives Konto oder null.</summary>
    public Account? Account
    {
        get
        {
            if (!_resolved)
            {
                _account = Principal() is { } principal ? FromPrincipal(principal, accounts) : null;
                _resolved = true;
            }

            return _account;
        }
    }

    /// <summary>Dienste des angemeldeten Benutzers.</summary>
    public IServiceProvider Services => users.For(Account ?? throw new InvalidOperationException("Kein angemeldeter Benutzer."));

    public T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    /// <summary>Konto zu einem Login-Cookie, nur wenn es noch aktiv ist und die Sitzung noch gilt (kein Passwortwechsel seither).</summary>
    public static Account? FromPrincipal(ClaimsPrincipal principal, AccountStore accounts)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(accounts);
        if (principal.Identity?.IsAuthenticated != true
            || accounts.Find(principal.FindFirstValue(ClaimTypes.NameIdentifier)) is not { IsActive: true } account
            || principal.FindFirstValue(SessionVersionClaim) != account.SessionVersion.ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
            return null;
        }

        return account;
    }

    private ClaimsPrincipal? Principal()
    {
        // Normale Anfragen (Seiten, Endpunkte): Cookie der Anfrage.
        if (http.HttpContext?.User is { Identity.IsAuthenticated: true } user)
        {
            return user;
        }

        // Blazor-Verbindung: Anmeldestand, mit dem die Verbindung aufgebaut wurde.
        try
        {
            var task = authState.GetAuthenticationStateAsync();
            return task.IsCompletedSuccessfully ? task.Result.User : null;
        }
        catch (InvalidOperationException)
        {
            return null; // außerhalb von Blazor nicht gesetzt
        }
    }

    /// <summary>
    /// Die Dienste, die Seiten und Endpunkte direkt anfordern, kommen aus dem Container des angemeldeten Benutzers.
    /// </summary>
    public static void AddForwardedUserServices(IServiceCollection services)
    {
        Forward<SyncCoordinator>(services);
        Forward<TodoCalendarService>(services);
        Forward<NewsCoordinator>(services);
        Forward<DigestService>(services);
        Forward<WeeklyReviewService>(services);
        Forward<DailyDigestBuilder>(services);
        Forward<SportAccess>(services);
        Forward<PushSubscriptionStore>(services);
        Forward<WebPushSender>(services);
        Forward<MailService>(services);
        Forward<IActivityProvider>(services);
        Forward<IMarketDataProvider>(services);
        Forward<StravaCredentialStore>(services);
        Forward<SqliteActivityStore>(services);
        Forward<SqliteTodoStore>(services);
        Forward<SqliteHabitStore>(services);
        Forward<SqliteFinanceStore>(services);
        Forward<SqliteBrokerStore>(services);
        Forward<LifeDashboard.Core.Weather.IWeatherProvider>(services);
    }

    private static void Forward<T>(IServiceCollection services)
        where T : class
        => services.AddScoped(sp =>
        {
            var instance = sp.GetRequiredService<CurrentUser>().Get<T>();

            // Der Anfrage-Scope würde sonst Dienste des Benutzer-Containers am Ende der Anfrage wegräumen.
            return instance is IDisposable or IAsyncDisposable
                ? throw new InvalidOperationException($"{typeof(T).Name} ist IDisposable und darf nicht weitergereicht werden. Über CurrentUser.Get verwenden.")
                : instance;
        });
}
