namespace LifeDashboard.Web.Components.Layout;

/// <summary>Ein Eintrag der Navigation. <see cref="OnPhone"/>: eigener Tab unten am Handy, sonst unter „Mehr“.</summary>
public sealed record NavItem(string Title, string Href, string Icon, bool OnPhone);

/// <summary>
/// Alle Seiten an einer Stelle: PC-Leiste, Handy-Tabs und die Seite „Mehr“ lesen dieselbe Liste.
/// Neue Seiten hier eintragen, dann sind sie überall gleichzeitig erreichbar.
/// </summary>
public static class Navigation
{
    /// <summary>Höchstens 4 Einträge mit OnPhone (der 5. Tab ist „Mehr“).</summary>
    public static readonly IReadOnlyList<NavItem> Items =
    [
        new("Dashboard", "", "dashboard", true),
        new("News", "news", "news", true),
        new("Kalender", "kalender", "calendar", true),
        new("Aufgaben", "aufgaben", "todo", false),
        new("Gewohnheiten", "gewohnheiten", "habit", false),
        new("Sport", "sport", "sport", false),
        new("Finanzen", "finanzen", "finance", false),
        new("Digest", "digest", "digest", true),
        new("Rückblick", "rueckblick", "review", false),
        new("Sync", "sync", "sync", false),
    ];

    /// <summary>Sichtbare Einträge (Sport erst, wenn Strava freigeschaltet ist).</summary>
    public static IEnumerable<NavItem> Visible(bool sportUnlocked) => Items.Where(i => i.Href != "sport" || sportUnlocked);
}
