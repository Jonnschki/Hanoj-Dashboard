using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Common;
using LifeDashboard.Core.Domain;
using LifeDashboard.Core.Todos;
using LifeDashboard.Infrastructure.Persistence;

namespace LifeDashboard.Web.Services;

/// <summary>
/// Verbindet Aufgaben mit dem Kalender: einplanen (Termin im eigenen Kalender anlegen), verschieben, wieder austragen.
/// Nur Orchestrierung: Zeiten und Entwürfe kommen aus <see cref="TodoScheduling"/>, geschrieben wird über den
/// <see cref="SyncCoordinator"/> (und damit nur in eigene Kalender, über das Schreib-Tor).
/// </summary>
public sealed class TodoCalendarService(SyncCoordinator sync, SqliteTodoStore store, IClock clock)
{
    public Task<IReadOnlyList<CalendarInfo>> GetWritableCalendarsAsync(CancellationToken ct = default) => sync.GetWritableCalendarsAsync(ct);

    /// <summary>Vorausgewählter Kalender: der zuletzt für Termine benutzte.</summary>
    public async Task<string?> DefaultCalendarIdAsync(CancellationToken ct = default) => (await sync.NewEventDraftAsync(ct)).CalendarId;

    /// <summary>Die nächsten freien Zeiten der kommenden drei Tage für eine Aufgabe dieser Dauer.</summary>
    public async Task<IReadOnlyList<DateTimeOffset>> SuggestAsync(int minutes, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var events = await sync.GetEventsAsync(new DateRange(now.AddHours(-12), now.AddDays(4)), ct);
        return TodoScheduling.FreeSlots(events.Select(x => x.Event), now, clock.LocalTimeZone, minutes);
    }

    /// <summary>Plant die Aufgabe ein bzw. verschiebt den vorhandenen Termin (bei anderem Kalender: alter Termin wird gelöscht).</summary>
    public async Task<Result<TodoItem>> PlanAsync(TodoItem todo, string? calendarId, DateOnly date, TimeOnly start, int minutes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(todo);
        if (string.IsNullOrEmpty(calendarId))
        {
            return Result.Failure<TodoItem>(new Error("todo.plan", "Bitte einen eigenen Kalender wählen."));
        }

        var draft = TodoScheduling.DraftFor(todo, calendarId, date, start, minutes);
        var existing = todo.Plan is { } plan ? await FindEventAsync(plan, ct) : null;
        Result<CalendarEvent> written;
        if (existing is not null && existing.CalendarId == calendarId)
        {
            written = await sync.UpdateEventAsync(existing, draft, ct);
        }
        else
        {
            written = await sync.CreateEventAsync(draft, ct);
            if (written.IsSuccess && existing is not null)
            {
                await sync.DeleteEventAsync(existing, ct); // umgezogen in einen anderen Kalender
            }
        }

        if (written.IsFailure)
        {
            return Result.Failure<TodoItem>(written.Error);
        }

        var startUtc = written.Value.Schedule is TimedSchedule timed ? timed.StartUtc : written.Value.Schedule.SortKeyUtc;
        var planned = todo.PlannedAs(new TodoPlan(calendarId, written.Value.Id, startUtc, minutes), clock.LocalTimeZone);
        await store.SaveAsync(planned);
        return Result.Success(planned);
    }

    /// <summary>Trägt die Aufgabe aus dem Kalender aus (Termin löschen, Verweis entfernen).</summary>
    public async Task<Result<TodoItem>> UnplanAsync(TodoItem todo, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(todo);
        var removed = await RemoveEventAsync(todo, ct);
        if (removed.IsFailure)
        {
            return Result.Failure<TodoItem>(removed.Error);
        }

        var unplanned = todo.Unplanned();
        await store.SaveAsync(unplanned);
        return Result.Success(unplanned);
    }

    /// <summary>Abhaken. Liegt der eingeplante Termin noch in der Zukunft, wird er gelöscht (die Zeit ist wieder frei).</summary>
    public async Task CompleteAsync(TodoItem todo, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(todo);
        var completion = todo.Complete(clock.UtcNow, clock.LocalTimeZone);
        if (todo.Plan is { } plan && plan.StartUtc > clock.UtcNow && (await RemoveEventAsync(todo, ct)).IsSuccess)
        {
            completion = completion with { Done = completion.Done.Unplanned() };
        }

        await store.SaveAsync(completion);
    }

    /// <summary>Löscht die Aufgabe. Ein noch bevorstehender Termin dazu wird mit gelöscht.</summary>
    public async Task DeleteAsync(TodoItem todo, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(todo);
        if (!todo.IsDone && todo.Plan is { } plan && plan.EndUtc > clock.UtcNow)
        {
            await RemoveEventAsync(todo, ct);
        }

        await store.DeleteAsync(todo.Id);
    }

    private async Task<Result> RemoveEventAsync(TodoItem todo, CancellationToken ct)
    {
        if (todo.Plan is not { } plan || await FindEventAsync(plan, ct) is not { } existing)
        {
            return Result.Success(); // nichts eingeplant oder im Kalender schon gelöscht
        }

        return await sync.DeleteEventAsync(existing, ct);
    }

    private async Task<CalendarEvent?> FindEventAsync(TodoPlan plan, CancellationToken ct)
    {
        var events = await sync.GetEventsAsync(new DateRange(plan.StartUtc.AddDays(-2), plan.EndUtc.AddDays(2)), ct);
        return events.Select(x => x.Event).FirstOrDefault(e => e.Id == plan.EventId && e.CalendarId == plan.CalendarId);
    }
}
