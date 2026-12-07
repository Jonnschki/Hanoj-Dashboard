using LifeDashboard.Core.Abstractions;

namespace LifeDashboard.Web.Platform;

/// <summary>
/// Auf dem Server gibt es keinen System-Browser. Logins laufen in der Web-App über eine Rückleitung
/// (siehe <see cref="Accounts.AccountLinkEndpoints"/>), dieser Weg darf also nie benutzt werden.
/// </summary>
public sealed class UnsupportedUrlLauncher : IUrlLauncher
{
    public Task OpenAsync(Uri url, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Die Web-App öffnet keinen System-Browser. Konten über /konten/{anbieter}/verbinden verbinden.");
}

/// <summary>
/// Benachrichtigungen gibt es in der ersten Web-Version nicht (Entscheidung: Digest steht auf seiner Seite).
/// </summary>
public sealed class NoNotificationService : INotificationService
{
    public Task<bool> EnsurePermissionAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);

    public Task ShowAsync(string title, string body, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task ScheduleDailyAsync(TimeOnly localTime, string title, string body, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task CancelDailyAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
