using System.Collections.Concurrent;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Infrastructure;
using LifeDashboard.Infrastructure.Strava;
using LifeDashboard.Web.Accounts;
using LifeDashboard.Web.Mail;
using LifeDashboard.Web.Platform;
using LifeDashboard.Web.Push;
using LifeDashboard.Web.Security;
using LifeDashboard.Web.Services;
using Microsoft.AspNetCore.DataProtection;

namespace LifeDashboard.Web.Users;

/// <summary>Wem ein Benutzer-Container gehört (im Container registriert, z. B. für die Mail-Adresse).</summary>
public sealed record UserIdentity(string Id, string Email);

/// <summary>Datenordner der App (Volume). Darin: keys/, accounts.json, users/&lt;id&gt;/.</summary>
public sealed record DataLocation(string Directory)
{
    public string UsersDirectory => Path.Combine(Directory, "users");

    public string UserDirectory(string id) => Path.Combine(UsersDirectory, id);
}

/// <summary>Für Tests: ändert die Dienste jedes Benutzer-Containers (z. B. Nachrichten ohne Netzwerk).</summary>
public sealed record UserServicesHook(Action<IServiceCollection> Configure);

/// <summary>
/// Ein eigener DI-Container je Benutzer: eigene SQLite-Datenbank und eigene secrets.dat unter users/&lt;id&gt;/,
/// eigene Kalender-, Strava- und Push-Anbindungen. So sieht niemand die Daten eines anderen.
/// Gemeinsam sind nur Konfiguration, Logging, Data-Protection-Schlüssel und das Bot-Postfach.
/// Container entstehen beim ersten Zugriff und bleiben, solange die App läuft.
/// </summary>
public sealed class UserDirectory(IServiceProvider root, AccountStore accounts, DataLocation data, IEnumerable<UserServicesHook> hooks) : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, Lazy<ServiceProvider>> _containers = new(StringComparer.Ordinal);

    /// <summary>Container eines aktiven Kontos.</summary>
    public IServiceProvider For(Account account)
    {
        ArgumentNullException.ThrowIfNull(account);
        // Gegen den aktuellen Stand prüfen: Ein in einer Verbindung zwischengespeichertes Konto kann inzwischen
        // gesperrt oder gelöscht sein und darf dann keinen (neuen) Container bekommen.
        if (accounts.Find(account.Id) is not { IsActive: true })
        {
            throw new InvalidOperationException("Konto ist nicht aktiv.");
        }

        return _containers.GetOrAdd(account.Id, _ => new Lazy<ServiceProvider>(() => Build(new UserIdentity(account.Id, account.Email)))).Value;
    }

    /// <summary>Alle aktiven Konten mit ihren Diensten (für Hintergrunddienste wie Digest und Strava).</summary>
    public IReadOnlyList<(Account Account, IServiceProvider Services)> Active()
        => [.. accounts.All.Where(a => a.IsActive).Select(a => (a, For(a)))];

    private ServiceProvider Build(UserIdentity user)
    {
        var directory = data.UserDirectory(user.Id);
        Directory.CreateDirectory(directory);
        var configuration = root.GetRequiredService<IConfiguration>();

        var services = new ServiceCollection();

        // Gemeinsam mit der App (eine Instanz für alle Benutzer).
        services.AddSingleton(configuration);
        services.AddSingleton(root.GetRequiredService<ILoggerFactory>());
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        services.AddSingleton(root.GetRequiredService<IDataProtectionProvider>());
        services.AddSingleton(root.GetRequiredService<TimeProvider>());
        services.AddSingleton(root.GetRequiredService<MailSender>());
        services.AddSingleton(user);
        services.Configure<WebOptions>(configuration.GetSection(WebOptions.Section));

        // Je Benutzer: Daten, Tokens, Anbindungen.
        services.AddLifeDashboard(configuration, Path.Combine(directory, "lifedashboard.db3"), SignInMode.Web);
        services.AddSingleton<ISecureTokenStore>(sp => new FileSecureTokenStore(sp.GetRequiredService<IDataProtectionProvider>(), Path.Combine(directory, "secrets.dat")));
        services.AddSingleton<IUrlLauncher, UnsupportedUrlLauncher>();
        services.AddSingleton<PushSubscriptionStore>();
        services.AddHttpClient<WebPushSender>(client => client.Timeout = TimeSpan.FromSeconds(20));
        services.AddTransient<INotificationService, WebPushNotificationService>();
        services.AddSingleton<SyncCoordinator>();
        services.AddSingleton<NewsCoordinator>();
        services.AddSingleton<DigestService>();
        services.AddSingleton(SportAccess.FromServices);
        services.AddSingleton<MailService>();

        foreach (var hook in hooks)
        {
            hook.Configure(services);
        }

        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        // Eigene Strava-Zugangsdaten des Kontos vor dem ersten "Strava verbinden" übernehmen (sonst gälte die .env).
        // Task.Run: kein Warten im Blazor-Synchronisationskontext.
        Task.Run(() => provider.GetRequiredService<StravaCredentialStore>().ApplyAsync()).GetAwaiter().GetResult();
        return provider;
    }

    /// <summary>Container eines Kontos schließen (z. B. nach dem Löschen).</summary>
    public async Task CloseAsync(string id)
    {
        if (_containers.TryRemove(id, out var container) && container.IsValueCreated)
        {
            await container.Value.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var id in _containers.Keys.ToList())
        {
            await CloseAsync(id).ConfigureAwait(false);
        }
    }
}
