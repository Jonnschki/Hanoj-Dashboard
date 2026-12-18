namespace LifeDashboard.Core.Todos;

/// <summary>Wichtigkeit einer Aufgabe. Wird als Text gespeichert, Namen also nicht ändern.</summary>
public enum TodoPriority
{
    /// <summary>Standard.</summary>
    Normal,

    /// <summary>Wichtig: steht oben und ist markiert.</summary>
    High,

    /// <summary>Unwichtig: steht unten.</summary>
    Low,
}

public static class TodoPriorityExtensions
{
    /// <summary>Reihenfolge zum Sortieren: wichtig zuerst.</summary>
    public static int Rank(this TodoPriority priority) => priority switch
    {
        TodoPriority.High => 0,
        TodoPriority.Low => 2,
        _ => 1,
    };
}
