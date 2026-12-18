namespace LifeDashboard.Core.Todos;

/// <summary>Ergebnis der Schnelleingabe: Titel ohne Kürzel, dazu Liste und Wichtigkeit.</summary>
public sealed record TodoQuickInput(string Title, string? ListName, TodoPriority? Priority);

/// <summary>
/// Schnelleingabe im Titelfeld: <c>#Arbeit</c> legt die Liste fest, ein einzelnes <c>!</c> (oder <c>!!</c>) macht die Aufgabe wichtig.
/// Beispiel: „Steuer abgeben #Finanzen !“.
/// </summary>
public static class TodoQuickAdd
{
    public static TodoQuickInput Parse(string? input)
    {
        string? list = null;
        TodoPriority? priority = null;
        var words = new List<string>();
        foreach (var word in (input ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (list is null && word.Length > 1 && word[0] == '#' && word.Skip(1).All(c => char.IsLetterOrDigit(c) || c is '-' or '_'))
            {
                list = word[1..]; // nur das erste #Wort, weitere bleiben im Titel
            }
            else if (word is "!" or "!!" or "!!!")
            {
                priority = TodoPriority.High;
            }
            else
            {
                words.Add(word);
            }
        }

        return new TodoQuickInput(string.Join(' ', words), list, priority);
    }
}
