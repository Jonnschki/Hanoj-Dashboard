using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Common;
using LifeDashboard.Core.Domain;
using LifeDashboard.Core.Sync;

namespace LifeDashboard.Core.CalendarEditing;

/// <summary>
/// Legt eigene Termine an, ändert und löscht sie. Prüft zuerst die Regeln (<see cref="EventEditor"/>),
/// geschrieben wird ausschließlich über <see cref="CalendarWriteGate.Open"/> – fremde Kalender bleiben so read-only.
/// </summary>
public static class OwnEventWriter
{
    /// <summary>Legt einen neuen Termin (Original ohne Herkunftsmarker) im gewählten eigenen Kalender an.</summary>
    public static async Task<Result<CalendarEvent>> CreateAsync(
        ICalendarProvider provider, CalendarInfo calendar, EventDraft draft, IClock clock, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(clock);
        EnsureSameAccount(provider, calendar);
        var built = EventEditor.Build(draft, calendar, clock.LocalTimeZone, clock.UtcNow);
        if (built.IsFailure)
        {
            return built;
        }

        var receipt = await CalendarWriteGate.Open(provider, calendar).CreateAsync(built.Value, cancellationToken).ConfigureAwait(false);
        return receipt.IsSuccess
            ? Result.Success(built.Value with { Id = receipt.Value.EventId, LastModifiedUtc = receipt.Value.LastModifiedUtc })
            : Result.Failure<CalendarEvent>(receipt.Error);
    }

    /// <summary>Ändert ein eigenes Original. Spiegelungen und Termine fremder Kalender werden abgelehnt.</summary>
    public static async Task<Result<CalendarEvent>> UpdateAsync(
        ICalendarProvider provider, CalendarInfo calendar, CalendarEvent existing, EventDraft draft, IClock clock, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(existing);
        EnsureSameAccount(provider, calendar);
        var built = EventEditor.Build(draft, calendar, clock.LocalTimeZone, clock.UtcNow, existing);
        if (built.IsFailure)
        {
            return built;
        }

        var receipt = await CalendarWriteGate.Open(provider, calendar).UpdateAsync(existing.Id, built.Value, cancellationToken).ConfigureAwait(false);
        return receipt.IsSuccess
            ? Result.Success(built.Value with { Id = receipt.Value.EventId, LastModifiedUtc = receipt.Value.LastModifiedUtc })
            : Result.Failure<CalendarEvent>(receipt.Error);
    }

    /// <summary>Löscht ein eigenes Original. Spiegelungen und Termine fremder Kalender werden abgelehnt.</summary>
    public static async Task<Result> DeleteAsync(
        ICalendarProvider provider, CalendarInfo calendar, CalendarEvent existing, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(existing);
        EnsureSameAccount(provider, calendar);
        var editability = EventEditor.Editability(calendar, existing);
        if (editability != EventEditability.Editable)
        {
            return Result.Failure(new Error("event.readonly", EventEditor.ReadOnlyHint(editability)!));
        }

        if (existing.CalendarId != calendar.Id)
        {
            return Result.Failure(new Error("event.calendar", "Termin und Kalender passen nicht zusammen."));
        }

        return await CalendarWriteGate.Open(provider, calendar).DeleteAsync(existing.Id, cancellationToken).ConfigureAwait(false);
    }

    private static void EnsureSameAccount(ICalendarProvider provider, CalendarInfo calendar)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(calendar);
        if (provider.Kind != calendar.Provider || provider.Account.Id != calendar.AccountId)
        {
            throw new ArgumentException($"Calendar '{calendar.Id}' does not belong to provider account '{provider.Account.Id}'.", nameof(calendar));
        }
    }
}
