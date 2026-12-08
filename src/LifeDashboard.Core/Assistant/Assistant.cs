using LifeDashboard.Core.Common;

namespace LifeDashboard.Core.Assistant;

/// <summary>Eine Nachricht im Gespräch ("system", "user" oder "assistant").</summary>
public sealed record ChatMessage(string Role, string Content)
{
    public static ChatMessage System(string content) => new("system", content);

    public static ChatMessage User(string content) => new("user", content);

    public static ChatMessage Assistant(string content) => new("assistant", content);
}

/// <summary>
/// Sprachmodell für „Frag das Dashboard“ (vorbereitet, noch nirgends eingebunden). Solange es ausgeschaltet ist,
/// verlässt keine Anfrage den Server.
/// </summary>
public interface IAssistantClient
{
    /// <summary>Eingeschaltet und vollständig konfiguriert (Schlüssel und Modell gesetzt).</summary>
    bool IsAvailable { get; }

    /// <summary>Schickt das Gespräch an das Modell und liefert die Antwort.</summary>
    Task<Result<string>> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default);

    /// <summary>Prüft Schlüssel und Modell, ohne Inhalte zu senden.</summary>
    Task<Result<string>> CheckConnectionAsync(CancellationToken cancellationToken = default);
}
