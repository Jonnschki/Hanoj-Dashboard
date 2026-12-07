using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using LifeDashboard.Core.Domain;
using LifeDashboard.Infrastructure.Auth;
using LifeDashboard.Infrastructure.Configuration;

namespace LifeDashboard.Infrastructure.MicrosoftGraph;

/// <summary>
/// Microsoft-Anmeldung für die Web-App (Authorization Code + PKCE über <see cref="OAuthSession"/>).
/// Die Desktop-App nutzt weiterhin MSAL (<see cref="MicrosoftSession"/>). Auf dem Server gibt es keinen
/// System-Browser, die Rückleitung geht an eine feste HTTPS-Adresse der Web-App (App-Registrierung: Plattform "Web").
/// </summary>
public static class MicrosoftOAuth
{
    /// <summary>Graph-Berechtigungen plus offline_access (Refresh-Token) und openid/profile (Kontoname).</summary>
    public const string Scope = "openid profile offline_access User.Read Calendars.ReadWrite Calendars.Read.Shared";

    public static OAuthSettings Create(MicrosoftOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var tenant = string.IsNullOrWhiteSpace(options.TenantId) ? "common" : Uri.EscapeDataString(options.TenantId.Trim());
        return new OAuthSettings(
            ProviderKind.Microsoft,
            new Uri($"https://login.microsoftonline.com/{tenant}/oauth2/v2.0/authorize"),
            new Uri($"https://login.microsoftonline.com/{tenant}/oauth2/v2.0/token"),
            options.ClientId,
            options.ClientSecret,
            Scope,
            UsePkce: true,
            new Dictionary<string, string> { ["prompt"] = "select_account" });
    }

    /// <summary>Ermittelt nach dem Login den Kontonamen (UPN bzw. E-Mail) über Graph /me.</summary>
    public static async Task<string?> ResolveUserNameAsync(HttpClient http, string accessToken, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(http);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://graph.microsoft.com/v1.0/me?$select=userPrincipalName,mail");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        try
        {
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var me = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            return me?["mail"]?.GetValue<string?>() ?? me?["userPrincipalName"]?.GetValue<string?>();
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }
}
