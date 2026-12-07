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
