using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace LifeDashboard.Web.Users;

/// <summary>Anmelden/Abmelden und der Bestätigungslink aus der Registrierungsmail.</summary>
public static class AccountEndpoints
{
    public static void MapAccounts(this WebApplication app)
    {
        app.MapGet("/konto/bestaetigen", (string? id, string? token, AccountService service) =>
        {
            var result = service.Confirm(id, token);
            var message = result.IsSuccess ? "Konto bestätigt. Du kannst dich jetzt anmelden." : result.Error.Message;
            return Results.Redirect($"/login?meldung={Uri.EscapeDataString(message)}");
        }).AllowAnonymous();

        app.MapPost("/abmelden", async (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Redirect("/login");
        });
    }

    /// <summary>Login-Cookie mit Konto-ID und Sitzungsversion (wird bei jeder Anfrage gegen das Konto geprüft).</summary>
    public static Task SignInAsync(HttpContext context, Account account)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(account);
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, account.Id),
                new Claim(ClaimTypes.Name, account.Email),
                new Claim(ClaimTypes.Role, account.Role.ToString()),
                new Claim(CurrentUser.SessionVersionClaim, account.SessionVersion.ToString(CultureInfo.InvariantCulture)),
            ],
            CookieAuthenticationDefaults.AuthenticationScheme);
        return context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = true });
    }

    /// <summary>Cookies von gelöschten/gesperrten Konten oder aus der Zeit vor einem Passwortwechsel gelten nicht mehr.</summary>
    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var accounts = context.HttpContext.RequestServices.GetRequiredService<AccountStore>();
        if (context.Principal is null || CurrentUser.FromPrincipal(context.Principal, accounts) is null)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    }
}
