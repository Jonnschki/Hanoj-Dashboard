namespace LifeDashboard.Web.Mail;

/// <summary>Bestätigungslink aus der Mail. Wie alles andere nur nach Login (Fallback-Policy): Fremde können nichts bestätigen.</summary>
public static class MailEndpoints
{
    public static void MapMail(this WebApplication app)
    {
        app.MapGet("/email/bestaetigen", async (string? token, MailService mail) =>
        {
            var result = await mail.ConfirmAsync(token);
            var message = result.IsSuccess
                ? "E-Mail-Adresse bestätigt. Der Bot darf dir jetzt schreiben."
                : result.Error.Message;
            return Results.Redirect($"/einstellungen?meldung={Uri.EscapeDataString(message)}");
        });
    }
}
