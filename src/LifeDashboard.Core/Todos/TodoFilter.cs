namespace LifeDashboard.Core.Todos;

/// <summary>Filter der Aufgabenliste: nach Liste, nur wichtige, Suchtext (Titel und Notizen).</summary>
public sealed record TodoFilter(string? ListName = null, bool OnlyImportant = false, string? Search = null)
{
    /// <summary>Platzhalter für „Aufgaben ohne Liste“ in <see cref="ListName"/>.</summary>
    public const string NoList = "\0ohne";

    public bool IsActive => ListName is not null || OnlyImportant || !string.IsNullOrWhiteSpace(Search);

    public bool Matches(TodoItem todo)
    {
        ArgumentNullException.ThrowIfNull(todo);
        if (ListName == NoList ? todo.ListName is not null : ListName is not null && !string.Equals(todo.ListName, ListName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (OnlyImportant && todo.Priority != TodoPriority.High)
        {
            return false;
        }

        var search = Search?.Trim();
        return string.IsNullOrEmpty(search)
            || todo.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || todo.Notes?.Contains(search, StringComparison.CurrentCultureIgnoreCase) == true
            || todo.ListName?.Contains(search, StringComparison.CurrentCultureIgnoreCase) == true;
    }

    public IEnumerable<TodoItem> Apply(IEnumerable<TodoItem> items) => items.Where(Matches);

    /// <summary>Alle Listen mit Anzahl offener Aufgaben, alphabetisch (Groß-/Kleinschreibung zusammengefasst).</summary>
    public static IReadOnlyList<(string Name, int Open)> Lists(IEnumerable<TodoItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return [.. items
            .Where(t => t.ListName is not null)
            .GroupBy(t => t.ListName!, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.First().ListName!, g.Count(t => !t.IsDone)))
            .OrderBy(x => x.Item1, StringComparer.CurrentCultureIgnoreCase)];
    }
}
