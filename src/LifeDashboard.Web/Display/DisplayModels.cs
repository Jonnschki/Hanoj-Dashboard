using System.Globalization;
using LifeDashboard.Web.Services;
using LifeDashboard.Core.Domain;
using LifeDashboard.Core.Sync;

namespace LifeDashboard.Web.Display;

// Anzeigemodelle der Web-App (ursprünglich aus der archivierten Windows-App übernommen).
// Zeiten werden in der Zeitzone des Servers angezeigt (Container: TZ=Europe/Vienna).

/// <summary>Anzeigemodell für einen Termin.</summary>
public sealed record EventItem(string Title, string When, string CalendarName, bool IsReadOnly, bool IsMirror)
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-AT");

    public string Badge => IsReadOnly ? "read-only" : IsMirror ? "gespiegelt" : string.Empty;

    public static EventItem From(CalendarInfo calendar, CalendarEvent e, bool includeDate)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        ArgumentNullException.ThrowIfNull(e);
        string when = e.Schedule switch
        {
            AllDaySchedule a => includeDate ? $"{a.StartDate.ToString("ddd dd.MM.", De)} · ganztägig" : "ganztägig",
            TimedSchedule t => Format(t, includeDate),
            _ => string.Empty,
        };
        return new EventItem(e.Title, when, calendar.Name, !calendar.IsWritable, e.IsAppGenerated);
    }

    private static string Format(TimedSchedule t, bool includeDate)
    {
        var start = t.StartUtc.ToLocalTime();
        var end = t.EndUtc.ToLocalTime();
        var time = $"{start:HH\\:mm}–{end:HH\\:mm}";
        return includeDate ? $"{start.ToString("ddd dd.MM.", De)} · {time}" : time;
    }
}

/// <summary>Anzeigemodell für einen Kurs.</summary>
public sealed record QuoteItem(string Symbol, string Price, string Change, bool IsUp)
{
    public static QuoteItem From(MarketQuote q)
    {
        ArgumentNullException.ThrowIfNull(q);
        return new(
            q.Name ?? q.Symbol,
            q.Price.ToString("N2", CultureInfo.GetCultureInfo("de-AT")),
            $"{q.ChangePercent:+0.00;-0.00}%",
            q.ChangePercent >= 0);
    }
}

/// <summary>Anzeigemodell für eine Sportaktivität.</summary>
public sealed record ActivityItem(string Title, string Details, string When)
{
    public static ActivityItem From(SportActivity a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return new(
            $"{a.SportType}: {a.Name}",
            $"{a.DistanceMeters / 1000d:0.0} km · {a.MovingTime:h\\:mm} h",
            a.StartUtc.ToLocalTime().ToString("ddd dd.MM. HH:mm", CultureInfo.GetCultureInfo("de-AT")));
    }
}

/// <summary>Auswahlmöglichkeit (z. B. Sport-Zielkalender).</summary>
public sealed record CalendarOption(string Id, string Name);

/// <summary>Abonnierter ICS-Kalender (ohne URL – die bleibt im sicheren Speicher).</summary>
public sealed record IcsItem(string Id, string Name, string Details)
{
    public static IcsItem From(IcsSubscription s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new(s.Id, s.Name, $"ICS-Abo · read-only · {(s.Category == CalendarCategory.Work ? "Arbeit" : "Privat")}");
    }
}

/// <summary>Eintrag der Sync-Historie.</summary>
public sealed record SyncRunItem(string When, string Kind, string Summary, string Status)
{
    public static SyncRunItem From(SyncRunRecord r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(
            r.StartedUtc.ToLocalTime().ToString("ddd dd.MM. HH:mm", CultureInfo.GetCultureInfo("de-AT")),
            r.DryRun ? "Dry-Run" : "Sync",
            $"{r.Created} neu · {r.Updated} aktualisiert · {r.Deleted} gelöscht · {r.Conflicts} Konflikte · {r.Errors} Fehler",
            r.Status switch
            {
                SyncRunStatus.Succeeded => "OK",
                SyncRunStatus.CompletedWithErrors => "mit Fehlern",
                SyncRunStatus.Failed => "fehlgeschlagen",
                SyncRunStatus.Cancelled => "abgebrochen",
                _ => r.Status.ToString(),
            });
    }
}

/// <summary>Kalender in den Einstellungen (Auswahl für den Sync).</summary>
public sealed class CalendarChoice(CalendarInfo calendar, bool isSelected)
{
    public CalendarInfo Calendar { get; } = calendar;

    public string Name => Calendar.Name;

    public string Role => Calendar.IsWritable
        ? $"Eigener Kalender · {(Calendar.Category == CalendarCategory.Work ? "Arbeit" : "Privat")} · {Calendar.Provider}"
        : $"Fremd (read-only) · {Calendar.Provider}";

    public bool CanSelect => Calendar.IsWritable;

    public bool IsSelected { get; set; } = isSelected;
}

/// <summary>Eine Geschichte in der Liste.</summary>
public sealed record StoryItem(string Title, string Meta, string? Summary, Uri Link, string OtherSources)
{
    public bool HasOtherSources => OtherSources.Length > 0;

    public bool HasSummary => !string.IsNullOrWhiteSpace(Summary);

    public static StoryItem From(NewsStory story, NewsCoordinator news)
    {
        ArgumentNullException.ThrowIfNull(story);
        ArgumentNullException.ThrowIfNull(news);
        var others = story.Coverage.Select(c => c.Source).Distinct(StringComparer.Ordinal).Where(s => s != story.Headline.Source).ToList();
        return new StoryItem(
            story.Headline.Title,
            $"{story.Headline.Source} · {news.Ago(story.Headline.PublishedUtc)}",
            story.Headline.Summary,
            story.Headline.Link,
            others.Count == 0 ? string.Empty : $"Auch bei: {string.Join(", ", others)}");
    }
}

/// <summary>Zeile in der Ergebnisliste eines Syncs.</summary>
/// <summary>
/// Eine Zeile im Sync-Report. <paramref name="Confirmation"/> ist nur bei vorgemerkten Löschungen gesetzt
/// (dann kann sie auf der Sync-Seite einzeln bestätigt werden).
/// </summary>
public sealed record SyncActionItem(string Kind, string Title, string Target, string When, string Reason, DeleteConfirmation? Confirmation)
{
    public bool IsPendingDelete => Confirmation is not null;

    public static SyncActionItem From(SyncAction a)
    {
        ArgumentNullException.ThrowIfNull(a);
        var kind = a.Kind switch
        {
            SyncActionKind.Create => "Neu",
            SyncActionKind.Update => "Aktualisieren",
            SyncActionKind.Delete => "Löschen",
            SyncActionKind.Conflict => "Konflikt",
            SyncActionKind.PendingDeleteConfirmation => "Löschung offen",
            SyncActionKind.Skipped => "Übersprungen",
            SyncActionKind.Unchanged => "Unverändert",
            _ => a.Kind.ToString(),
        };
        if (a.Outcome == SyncActionOutcome.Failed)
        {
            kind += " (Fehler)";
        }

        var when = a.OriginStartUtc == default
            ? string.Empty
            : a.OriginStartUtc.ToLocalTime().ToString("ddd dd.MM.yyyy", CultureInfo.GetCultureInfo("de-AT"));
        var confirmation = a.Kind == SyncActionKind.PendingDeleteConfirmation ? DeleteConfirmation.For(a) : null;
        return new(kind, a.Title, a.Target.Name, when, a.Error ?? a.Reason ?? string.Empty, confirmation);
    }
}

/// <summary>Filter-Auswahl (Anzeige-Text + Wert, null = alle).</summary>
public sealed record FilterOption<T>(string Label, T? Value)
    where T : struct;

/// <summary>Begrüßung wie auf der App-Startseite.</summary>
public static class Greeting
{
    public static string For(DateTimeOffset local) => $"{Salutation(local)} · {Date(local)}";

    /// <summary>Nur die Anrede („Guten Morgen“), für den kompakten Seitenkopf.</summary>
    public static string Salutation(DateTimeOffset local)
        => local.Hour < 11 ? "Guten Morgen" : local.Hour < 18 ? "Hallo" : "Guten Abend";

    /// <summary>Datum als Unterzeile, z. B. „Freitag, 18. Dezember“.</summary>
    public static string Date(DateTimeOffset local) => local.ToString("dddd, d. MMMM", CultureInfo.GetCultureInfo("de-AT"));
}
