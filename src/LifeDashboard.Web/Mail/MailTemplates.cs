using System.Globalization;
using System.Net;
using System.Text;
using LifeDashboard.Web.Display;
using LifeDashboard.Web.Services;

namespace LifeDashboard.Web.Mail;

/// <summary>Fertige Mail: Betreff, HTML und Text (für Programme ohne HTML).</summary>
public sealed record MailContent(string Subject, string Html, string Text);

/// <summary>
/// Vorlagen des E-Mail-Bots im Stil der App (runde Karte, Systemschrift). Mailprogramme können kein modernes CSS,
/// deshalb Tabellen und Inline-Styles. Alle Werte werden HTML-kodiert.
/// </summary>
public static class MailTemplates
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-AT");

    private const string Font = "-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif";

    /// <summary>Neues Konto: Adresse bestätigen.</summary>
    public static MailContent AccountConfirmation(Uri link)
    {
        ArgumentNullException.ThrowIfNull(link);
        var body = new StringBuilder()
            .Append(Paragraph("Willkommen! Mit dieser Adresse wurde ein Konto beim Life Dashboard angelegt."))
            .Append(Paragraph("Bitte bestätige sie mit einem Klick, danach kannst du dich anmelden. Der Link gilt 24 Stunden."))
            .Append(Button("Konto bestätigen", link))
            .Append(Small("Warst du das nicht? Dann ignoriere diese Mail einfach, das Konto bleibt gesperrt."))
            .ToString();
        var text = $"Mit dieser Adresse wurde ein Konto beim Life Dashboard angelegt.\n\nBestätigen (24 Stunden gültig):\n{link.AbsoluteUri}\n\nWarst du das nicht? Dann ignoriere diese Mail.";
        return new("Bitte bestätige dein Konto", Layout("Konto bestätigen", body), text);
    }

    /// <summary>Jemand wollte mit einer Adresse ein Konto anlegen, die schon eines hat.</summary>
    public static MailContent AlreadyRegistered(Uri login, Uri reset)
    {
        ArgumentNullException.ThrowIfNull(login);
        ArgumentNullException.ThrowIfNull(reset);
        var body = new StringBuilder()
            .Append(Paragraph("Mit deiner Adresse wurde gerade versucht, ein neues Konto anzulegen. Du hast aber schon eines."))
            .Append(Button("Anmelden", login))
            .Append(Paragraph("Passwort vergessen? Dann kannst du hier ein neues setzen:"))
            .Append(Button("Passwort zurücksetzen", reset))
            .Append(Small("Warst du das nicht? Dann ignoriere diese Mail, an deinem Konto hat sich nichts geändert."))
            .ToString();
        var text = $"Mit deiner Adresse wurde versucht, ein neues Konto anzulegen. Du hast schon eines.\n\nAnmelden: {login.AbsoluteUri}\nPasswort vergessen: {reset.AbsoluteUri}\n\nWarst du das nicht? Dann ignoriere diese Mail.";
        return new("Du hast schon ein Konto", Layout("Schon registriert", body), text);
    }

    /// <summary>Neues Passwort setzen.</summary>
    public static MailContent PasswordReset(Uri link)
    {
        ArgumentNullException.ThrowIfNull(link);
        var body = new StringBuilder()
            .Append(Paragraph("Für dein Konto wurde ein neues Passwort angefordert."))
            .Append(Paragraph("Der Link gilt eine Stunde und funktioniert nur einmal."))
            .Append(Button("Neues Passwort setzen", link))
            .Append(Small("Warst du das nicht? Dann ignoriere diese Mail, dein Passwort bleibt unverändert."))
            .ToString();
        var text = $"Für dein Konto wurde ein neues Passwort angefordert.\n\nNeues Passwort setzen (1 Stunde gültig):\n{link.AbsoluteUri}\n\nWarst du das nicht? Dann ignoriere diese Mail.";
        return new("Neues Passwort für dein Life Dashboard", Layout("Passwort zurücksetzen", body), text);
    }

    /// <summary>Testnachricht aus den Einstellungen.</summary>
    public static MailContent Test(DateTimeOffset localNow)
    {
        var when = localNow.ToString("dddd, d. MMMM, HH:mm", De);
        var body = Paragraph($"Der E-Mail-Bot funktioniert. Gesendet am {when}.");
        return new("Testnachricht vom Life Dashboard", Layout("Alles bereit ✓", body), $"Der E-Mail-Bot funktioniert. Gesendet am {when}.");
    }

    /// <summary>Wochenrückblick: Sport, Aufgaben, Gewohnheiten, kommende Woche, Wetter, Märkte.</summary>
    public static MailContent WeeklyReview(WeeklyReview review, Uri? dashboard)
    {
        ArgumentNullException.ThrowIfNull(review);
        var html = new StringBuilder();
        var text = new StringBuilder();

        void Line(string value)
        {
            html.Append(Paragraph(value));
            text.Append(value).Append('\n');
        }

        void Section(string title)
        {
            html.Append(Heading(title));
            text.Append(CultureInfo.InvariantCulture, $"\n{title.ToUpper(De)}\n");
        }

        Section("Sport");
        if (review.SportText is null)
        {
            Line("Keine Aktivitäten.");
        }
        else
        {
            Line(review.SportText);
            if (review.StrengthText is { } strength)
            {
                Line(strength);
            }

            foreach (var record in review.NewRecords.Take(5))
            {
                Line($"🏆 {record.Exercise}: {record.WeightKg.ToString("0.#", De)} kg × {record.Reps} (≈ {record.EstimatedOneRepMax.ToString("0.#", De)} kg 1RM)");
            }
        }

        Section("Aufgaben");
        Line($"{review.TodosDone} erledigt · {review.TodosOpen} offen" + (review.TodosOverdue > 0 ? $" · {review.TodosOverdue} überfällig" : string.Empty));
        foreach (var todo in review.TodosNextWeek.Take(8))
        {
            Line($"☐ {todo.Title} – {todo.DueDate!.Value.ToString("ddd d.M.", De)}");
        }

        if (review.HabitText is { } habitText)
        {
            Section("Gewohnheiten");
            Line(habitText);
            foreach (var h in review.Habits)
            {
                Line($"{(h.GoalMet ? "✓" : "○")} {HabitDisplay.Name(h.Habit)} – {h.Count}/{h.Goal}");
            }
        }

        Section("Nächste Woche");
        if (review.NextWeek.Count == 0)
        {
            Line("Keine Termine.");
        }

        foreach (var day in review.NextWeek)
        {
            var label = day.Date.ToString("dddd, d. MMMM", De);
            html.Append(CultureInfo.InvariantCulture, $"<p style=\"margin:10px 0 4px;font-weight:600\">{Encode(label)}</p>");
            text.Append(CultureInfo.InvariantCulture, $"{label}\n");
            foreach (var e in day.Events.Take(6))
            {
                html.Append(CultureInfo.InvariantCulture, $"<p style=\"margin:0 0 4px\"><span style=\"color:#8E8E93;font-size:13px\">{Encode(e.When)}</span> {Encode(e.Title)}</p>");
                text.Append(CultureInfo.InvariantCulture, $"  {e.When}  {e.Title}\n");
            }

            if (day.Events.Count > 6)
            {
                html.Append(Small($"+{day.Events.Count - 6} weitere"));
                text.Append(CultureInfo.InvariantCulture, $"  +{day.Events.Count - 6} weitere\n");
            }
        }

        if (review.WeatherLine is { } weather)
        {
            Section("Wetter");
            Line(weather);
        }

        if (review.Quotes.Count > 0)
        {
            Section("Märkte");
            html.Append("<table role=\"presentation\" width=\"100%\" style=\"border-collapse:collapse;font-size:14px\">");
            foreach (var q in review.Quotes.Select(QuoteItem.From))
            {
                var color = q.IsUp ? "#248A3D" : "#D70015";
                html.Append(CultureInfo.InvariantCulture, $"<tr><td style=\"padding:5px 0;border-top:1px solid #E5E5EA\">{Encode(q.Symbol)}</td><td align=\"right\" style=\"padding:5px 0;border-top:1px solid #E5E5EA\">{Encode(q.Price)}</td><td align=\"right\" style=\"padding:5px 0 5px 10px;border-top:1px solid #E5E5EA;color:{color};font-weight:600\">{Encode(q.Change)}</td></tr>");
                text.Append(CultureInfo.InvariantCulture, $"{q.Symbol}  {q.Price}  {q.Change}\n");
            }

            html.Append("</table>").Append(Small($"{review.MarketSource} · Veränderung zum Vortag"));
        }

        if (dashboard is not null)
        {
            var link = new Uri(dashboard, "rueckblick");
            html.Append(Button("Im Dashboard öffnen", link));
            text.Append(CultureInfo.InvariantCulture, $"\nIm Dashboard: {link.AbsoluteUri}\n");
        }

        return new($"Wochenrückblick {review.Title}", Layout("Wochenrückblick", html.ToString()), text.ToString());
    }

    /// <summary>Daily Digest: Schlagzeilen, Termine heute, Kurse, Sport.</summary>
    public static MailContent Digest(DigestContent content, string title, Uri? dashboard)
    {
        ArgumentNullException.ThrowIfNull(content);
        var html = new StringBuilder();
        var text = new StringBuilder();

        if (content.Headlines.Count > 0)
        {
            html.Append(Heading("Schlagzeilen"));
            text.Append("SCHLAGZEILEN\n");
            foreach (var story in content.Headlines)
            {
                var h = story.Headline;
                // Nur Web-Links verlinken (Feeds sind fremde Daten).
                var linked = h.Link.Scheme is "http" or "https"
                    ? $"<a href=\"{Attr(h.Link.AbsoluteUri)}\" style=\"color:#1C1C1E;text-decoration:none;font-weight:600\">{Encode(h.Title)}</a>"
                    : $"<strong>{Encode(h.Title)}</strong>";
                html.Append(CultureInfo.InvariantCulture, $"<p style=\"margin:0 0 12px\">{linked}<br><span style=\"color:#8E8E93;font-size:13px\">{Encode(h.Source)}</span></p>");
                text.Append(CultureInfo.InvariantCulture, $"- {h.Title} ({h.Source})\n  {h.Link.AbsoluteUri}\n");
            }
        }

        html.Append(Heading("Heute"));
        text.Append("\nHEUTE\n");
        if (content.Events.Count == 0)
        {
            html.Append(Paragraph("Keine Termine."));
            text.Append("Keine Termine.\n");
        }

        foreach (var (calendar, e) in content.Events)
        {
            var item = EventItem.From(calendar, e, includeDate: false);
            html.Append(CultureInfo.InvariantCulture, $"<p style=\"margin:0 0 10px\"><span style=\"color:#8E8E93;font-size:13px\">{Encode(item.When)}</span><br><strong>{Encode(item.Title)}</strong> <span style=\"color:#8E8E93;font-size:13px\">· {Encode(item.CalendarName)}</span></p>");
            text.Append(CultureInfo.InvariantCulture, $"{item.When}  {item.Title} ({item.CalendarName})\n");
        }

        if (content.WeatherLine is not null)
        {
            html.Append(Heading("Wetter")).Append(Paragraph(content.WeatherLine));
            text.Append(CultureInfo.InvariantCulture, $"\n{content.WeatherLine}\n");
            foreach (var hint in content.WeatherHints)
            {
                html.Append(Paragraph("☂ " + hint));
                text.Append(CultureInfo.InvariantCulture, $"☂ {hint}\n");
            }
        }

        if (content.Todos.Count > 0)
        {
            html.Append(Heading("Aufgaben"));
            text.Append("\nAUFGABEN\n");
            var today = content.Digest.Date;
            foreach (var todo in content.Todos)
            {
                var when = TodoDisplay.Due(todo, today);
                html.Append(CultureInfo.InvariantCulture, $"<p style=\"margin:0 0 8px\">☐ <strong>{Encode(todo.Title)}</strong> <span style=\"color:{(todo.DueDate < today ? "#D70015" : "#8E8E93")};font-size:13px\">· {Encode(when)}</span></p>");
                text.Append(CultureInfo.InvariantCulture, $"[ ] {todo.Title} ({when})\n");
            }
        }

        if (content.OpenHabits.Count > 0)
        {
            html.Append(Heading("Gewohnheiten · heute offen"));
            text.Append("\nGEWOHNHEITEN (HEUTE OFFEN)\n");
            foreach (var habit in content.OpenHabits)
            {
                html.Append(CultureInfo.InvariantCulture, $"<p style=\"margin:0 0 8px\">○ {Encode(HabitDisplay.Name(habit.Habit))}</p>");
                text.Append(CultureInfo.InvariantCulture, $"( ) {HabitDisplay.Name(habit.Habit)}\n");
            }
        }

        if (content.Digest.Quotes.Count > 0)
        {
            html.Append(Heading("Märkte")).Append("<table role=\"presentation\" width=\"100%\" style=\"border-collapse:collapse;font-size:14px\">");
            text.Append("\nMÄRKTE\n");
            foreach (var q in content.Digest.Quotes.Select(QuoteItem.From))
            {
                var color = q.IsUp ? "#248A3D" : "#D70015";
                html.Append(CultureInfo.InvariantCulture, $"<tr><td style=\"padding:5px 0;border-top:1px solid #E5E5EA\">{Encode(q.Symbol)}</td><td align=\"right\" style=\"padding:5px 0;border-top:1px solid #E5E5EA\">{Encode(q.Price)}</td><td align=\"right\" style=\"padding:5px 0 5px 10px;border-top:1px solid #E5E5EA;color:{color};font-weight:600\">{Encode(q.Change)}</td></tr>");
                text.Append(CultureInfo.InvariantCulture, $"{q.Symbol}  {q.Price}  {q.Change}\n");
            }

            html.Append("</table>").Append(Small(content.MarketSource));
        }

        if (!string.IsNullOrEmpty(content.SportLine))
        {
            html.Append(Heading("Sport")).Append(Paragraph(content.SportLine));
            text.Append(CultureInfo.InvariantCulture, $"\n{content.SportLine}\n");
        }

        if (dashboard is not null)
        {
            var link = new Uri(dashboard, "digest");
            html.Append(Button("Im Dashboard öffnen", link));
            text.Append(CultureInfo.InvariantCulture, $"\nIm Dashboard: {link.AbsoluteUri}\n");
        }

        return new(title, Layout(title, html.ToString()), text.ToString());
    }

    private static string Layout(string heading, string body) => $"""
        <!DOCTYPE html>
        <html lang="de"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta name="color-scheme" content="light"><title>{Encode(heading)}</title></head>
        <body style="margin:0;padding:0;background:#F2F2F7;font-family:{Font};color:#1C1C1E;-webkit-font-smoothing:antialiased">
        <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#F2F2F7"><tr><td align="center" style="padding:28px 12px">
        <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:560px">
        <tr><td style="padding:0 6px 14px;font-size:13px;font-weight:600;color:#8E8E93;letter-spacing:.02em">LIFE DASHBOARD</td></tr>
        <tr><td style="background:#FFFFFF;border-radius:22px;padding:26px 24px;box-shadow:0 4px 18px rgba(0,0,0,.06)">
        <h1 style="margin:0 0 16px;font-size:26px;line-height:1.2;font-weight:700;letter-spacing:-.02em">{Encode(heading)}</h1>
        {body}
        </td></tr>
        <tr><td style="padding:14px 6px 0;font-size:12px;color:#8E8E93">Automatische Nachricht deines Life Dashboards. Einstellbar unter Einstellungen → E-Mail-Bot.</td></tr>
        </table></td></tr></table></body></html>
        """;

    private static string Heading(string text) => $"<h2 style=\"margin:22px 0 10px;font-size:13px;font-weight:600;color:#8E8E93;letter-spacing:.02em\">{Encode(text.ToUpper(De))}</h2>";

    private static string Paragraph(string text) => $"<p style=\"margin:0 0 14px;font-size:15px;line-height:1.5\">{Encode(text)}</p>";

    private static string Small(string text) => $"<p style=\"margin:6px 0 0;font-size:12px;color:#8E8E93\">{Encode(text)}</p>";

    private static string Button(string label, Uri link) =>
        $"<p style=\"margin:22px 0 18px\"><a href=\"{Attr(link.AbsoluteUri)}\" style=\"display:inline-block;background:#007AFF;color:#FFFFFF;text-decoration:none;font-weight:600;font-size:16px;padding:13px 26px;border-radius:999px\">{Encode(label)}</a></p>";

    private static string Encode(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

    private static string Attr(string url) => WebUtility.HtmlEncode(url);
}
