using System.Text.Json;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Common;
using LifeDashboard.Core.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace LifeDashboard.Infrastructure.Strava;

/// <summary>Zugangsdaten der eigenen Strava-API-App (strava.com/settings/api).</summary>
public sealed record StravaAppCredentials(string ClientId, string ClientSecret);

/// <summary>
/// Strava-Zugangsdaten aus den Einstellungen: verschlüsselt im <see cref="ISecureTokenStore"/>
/// (nie in SQLite oder Logs) und sofort in der Strava-Anmeldung aktiv.
/// Sind keine hinterlegt, gilt weiter die Konfiguration (appsettings / .env).
/// </summary>
public sealed class StravaCredentialStore(ISecureTokenStore store, [FromKeyedServices(ProviderKind.Strava)] Auth.OAuthSession session)
{
    internal const string Key = "strava.app";

    /// <summary>Gespeicherte Zugangsdaten (null = keine eigenen, Konfiguration gilt).</summary>
    public async Task<StravaAppCredentials?> GetAsync()
    {
        var json = await store.GetAsync(Key).ConfigureAwait(false);
        if (json is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<StravaAppCredentials>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Beim Start: gespeicherte Zugangsdaten in die Anmeldung übernehmen.</summary>
    public async Task ApplyAsync()
    {
        if (await GetAsync().ConfigureAwait(false) is { } credentials)
        {
            session.UseCredentials(credentials.ClientId, credentials.ClientSecret);
        }
    }

    /// <summary>Prüft und speichert die Zugangsdaten. Die Client-ID ist bei Strava eine Zahl, das Secret 40 Hex-Zeichen.</summary>
    public async Task<Result> SaveAsync(string? clientId, string? clientSecret)
    {
        var id = (clientId ?? string.Empty).Trim();
        var secret = (clientSecret ?? string.Empty).Trim();
        if (id.Length is 0 or > 12 || !id.All(char.IsAsciiDigit))
        {
            return Result.Failure(new Error("strava.client_id", "Die Client-ID ist eine Zahl (strava.com → Einstellungen → Meine API-Anwendung)."));
        }

        if (secret.Length != 40 || !secret.All(char.IsAsciiHexDigit))
        {
            return Result.Failure(new Error("strava.client_secret", "Das Client-Secret hat 40 Zeichen (0–9, a–f). Auf der Strava-Seite mit „Anzeigen“ aufdecken und ganz kopieren."));
        }

        await store.SetAsync(Key, JsonSerializer.Serialize(new StravaAppCredentials(id, secret.ToLowerInvariant()))).ConfigureAwait(false);
        session.UseCredentials(id, secret.ToLowerInvariant());
        return Result.Success();
    }
}
