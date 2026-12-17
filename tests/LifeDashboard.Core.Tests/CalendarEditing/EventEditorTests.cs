using LifeDashboard.Core.CalendarEditing;
using LifeDashboard.Core.Domain;
using LifeDashboard.Core.Tests.TestDoubles;

namespace LifeDashboard.Core.Tests.CalendarEditing;

public sealed class EventEditorTests
{
    private static readonly TimeZoneInfo Vienna = TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna");

    // 17.12.2026 13:20 UTC = 14:20 in Wien (Winterzeit, UTC+1)
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 13, 20, 0, TimeSpan.Zero);

    private static readonly CalendarInfo Own = new("Google:g1:a", "g1", ProviderKind.Google, "Privat", CalendarOwnership.Own, CalendarCategory.Private);
    private static readonly CalendarInfo Shared = new("Microsoft:m1:boss", "m1", ProviderKind.Microsoft, "Chef", CalendarOwnership.SharedReadOnly, CalendarCategory.Work);
    private static readonly CalendarInfo Ics = new("Ics:ics:x", "ics", ProviderKind.Ics, "Schulferien", CalendarOwnership.SharedReadOnly, CalendarCategory.Private);

    private static EventDraft Draft(string title = "Zahnarzt") => new()
    {
        Title = title,
        CalendarId = Own.Id,
        StartDate = new DateOnly(2026, 12, 18),
        StartTime = new TimeOnly(9, 30),
        EndDate = new DateOnly(2026, 12, 18),
        EndTime = new TimeOnly(10, 15),
    };

    [Fact]
    public void Only_own_calendars_are_offered_as_target()
    {
        EventEditor.WritableCalendars([Own, Shared, Ics]).Should().Equal(Own);
    }

    [Fact]
    public void Default_calendar_is_last_used_otherwise_first_own_that_is_not_avoided()
    {
        var sport = Own with { Id = "Google:g1:sport", Name = "Sport" };
        var work = Own with { Id = "Microsoft:m1:w", Provider = ProviderKind.Microsoft };

        EventEditor.DefaultCalendarId([sport, Own, work], work.Id, sport.Id).Should().Be(work.Id);
        EventEditor.DefaultCalendarId([sport, Own, work], "verschwunden", sport.Id).Should().Be(Own.Id);
        EventEditor.DefaultCalendarId([sport], null, sport.Id).Should().Be(sport.Id);
        EventEditor.DefaultCalendarId([], null).Should().BeNull();
    }

    [Fact]
    public void New_draft_starts_at_next_full_hour_local_and_lasts_one_hour()
    {
        var draft = EventEditor.NewDraft(Now, Vienna, Own.Id);

        draft.StartDate.Should().Be(new DateOnly(2026, 12, 17));
        draft.StartTime.Should().Be(new TimeOnly(15, 0));
        draft.EndTime.Should().Be(new TimeOnly(16, 0));
        draft.CalendarId.Should().Be(Own.Id);
        draft.IsAllDay.Should().BeFalse();
    }

    [Fact]
    public void New_draft_late_in_the_evening_rolls_over_to_the_next_day()
    {
        var draft = EventEditor.NewDraft(new DateTimeOffset(2026, 12, 17, 22, 30, 0, TimeSpan.Zero), Vienna, null); // 23:30 Wien

        draft.StartDate.Should().Be(new DateOnly(2026, 12, 18));
        draft.StartTime.Should().Be(new TimeOnly(0, 0));
        draft.EndDate.Should().Be(new DateOnly(2026, 12, 18));
    }

    [Fact]
    public void Moving_the_start_keeps_the_duration()
    {
        var draft = Draft();
        draft.ChangeStartTime(new TimeOnly(23, 30));

        draft.EndDate.Should().Be(new DateOnly(2026, 12, 19));
        draft.EndTime.Should().Be(new TimeOnly(0, 15));

        draft.ChangeStartDate(new DateOnly(2026, 12, 24));
        draft.StartDate.Should().Be(new DateOnly(2026, 12, 24));
        draft.EndDate.Should().Be(new DateOnly(2026, 12, 25));
    }

    [Fact]
    public void Local_times_are_converted_to_utc_with_zone_kept_separately()
    {
        var built = EventEditor.Build(Draft("  Zahnarzt  "), Own, Vienna, Now).Value;

        var schedule = built.Schedule.Should().BeOfType<TimedSchedule>().Subject;
        schedule.StartUtc.Should().Be(new DateTimeOffset(2026, 12, 18, 8, 30, 0, TimeSpan.Zero));
        schedule.EndUtc.Should().Be(new DateTimeOffset(2026, 12, 18, 9, 15, 0, TimeSpan.Zero));
        schedule.StartUtc.Offset.Should().Be(TimeSpan.Zero);
        schedule.TimeZoneId.Should().Be("Europe/Vienna");
        built.Title.Should().Be("Zahnarzt");
        built.CalendarId.Should().Be(Own.Id);
        built.Origin.Should().BeNull("selbst angelegte Termine sind Originale und werden normal gespiegelt");
        built.LastModifiedUtc.Offset.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public void Summer_time_uses_the_summer_offset()
    {
        var draft = Draft();
        draft.ChangeStartDate(new DateOnly(2027, 7, 1));

        var schedule = (TimedSchedule)EventEditor.Build(draft, Own, Vienna, Now).Value.Schedule;

        schedule.StartUtc.Should().Be(new DateTimeOffset(2027, 7, 1, 7, 30, 0, TimeSpan.Zero));
    }

    [Fact]
    public void All_day_uses_dates_with_exclusive_end()
    {
        var draft = Draft();
        draft.IsAllDay = true;
        draft.EndDate = new DateOnly(2026, 12, 20);

        var schedule = EventEditor.Build(draft, Own, Vienna, Now).Value.Schedule;

        schedule.Should().Be(new AllDaySchedule(new DateOnly(2026, 12, 18), new DateOnly(2026, 12, 21)));
    }

    [Fact]
    public void Invalid_input_is_reported_not_thrown()
    {
        EventEditor.Build(Draft("   "), Own, Vienna, Now).Error.Code.Should().Be("event.title");
        EventEditor.Build(Draft(new string('x', EventDraft.MaxTitleLength + 1)), Own, Vienna, Now).Error.Code.Should().Be("event.title");

        var endBeforeStart = Draft();
        endBeforeStart.EndTime = new TimeOnly(9, 30);
        EventEditor.Build(endBeforeStart, Own, Vienna, Now).Error.Code.Should().Be("event.time");

        var allDayBackwards = Draft();
        allDayBackwards.IsAllDay = true;
        allDayBackwards.EndDate = new DateOnly(2026, 12, 17);
        EventEditor.Build(allDayBackwards, Own, Vienna, Now).Error.Code.Should().Be("event.time");

        // 28.03.2027: In Wien springt die Uhr von 02:00 auf 03:00 – 02:30 gibt es nicht.
        var gap = Draft();
        gap.StartDate = gap.EndDate = new DateOnly(2027, 3, 28);
        gap.StartTime = new TimeOnly(2, 30);
        gap.EndTime = new TimeOnly(4, 0);
        EventEditor.Build(gap, Own, Vienna, Now).Error.Code.Should().Be("event.time");
    }

    [Fact]
    public void Foreign_calendars_are_rejected()
    {
        EventEditor.Build(Draft(), Shared, Vienna, Now).Error.Code.Should().Be("event.calendar");
        EventEditor.Build(Draft(), Ics, Vienna, Now).Error.Code.Should().Be("event.calendar");
    }

    [Fact]
    public void Editability_distinguishes_own_originals_mirrors_and_foreign_events()
    {
        var original = SyncTestBed.NewEvent("Original") with { CalendarId = Own.Id };
        var mirror = original with { Origin = new OriginMarker(ProviderKind.Microsoft, "evt|x|1", "h") };

        EventEditor.Editability(Own, original).Should().Be(EventEditability.Editable);
        EventEditor.Editability(Own, mirror).Should().Be(EventEditability.Mirror);
        EventEditor.Editability(Shared, original with { CalendarId = Shared.Id }).Should().Be(EventEditability.ReadOnlyCalendar);
        EventEditor.Editability(Ics, original with { CalendarId = Ics.Id }).Should().Be(EventEditability.ReadOnlyCalendar);
        EventEditor.ReadOnlyHint(EventEditability.Mirror).Should().Contain("Sync");
        EventEditor.ReadOnlyHint(EventEditability.Editable).Should().BeNull();
    }

    [Fact]
    public void Editing_keeps_visibility_and_drops_web_link()
    {
        var existing = SyncTestBed.NewEvent("Alt") with
        {
            Id = "e1",
            CalendarId = Own.Id,
            Visibility = EventVisibility.Private,
            ShowAs = ShowAs.Free,
            Url = "https://calendar.google.com/event?eid=1",
        };
        var draft = EventEditor.DraftFrom(existing, Vienna);
        draft.Title = "Neu";
        draft.Notes = "  ";

        var built = EventEditor.Build(draft, Own, Vienna, Now, existing).Value;

        built.Id.Should().Be("e1");
        built.Title.Should().Be("Neu");
        built.Description.Should().BeNull();
        built.Visibility.Should().Be(EventVisibility.Private);
        built.ShowAs.Should().Be(ShowAs.Free);
        built.Url.Should().BeNull("der Web-Link darf nicht als Beschreibung zurückgeschrieben werden");
        built.Schedule.Should().Be(existing.Schedule, "Hin- und Rückweg über die Ortszeit ändert nichts");
    }

    [Fact]
    public void Draft_from_all_day_event_shows_inclusive_end_date()
    {
        var existing = SyncTestBed.NewEvent("Urlaub") with { Schedule = new AllDaySchedule(new DateOnly(2027, 1, 4), new DateOnly(2027, 1, 9)) };

        var draft = EventEditor.DraftFrom(existing, Vienna);

        draft.IsAllDay.Should().BeTrue();
        draft.StartDate.Should().Be(new DateOnly(2027, 1, 4));
        draft.EndDate.Should().Be(new DateOnly(2027, 1, 8));
    }

    [Fact]
    public void Mirrors_and_moved_calendars_cannot_be_edited()
    {
        var mirror = SyncTestBed.NewEvent("Spiegel") with
        {
            Id = "m1",
            CalendarId = Own.Id,
            Origin = new OriginMarker(ProviderKind.Microsoft, "evt|x|1", "h"),
        };
        EventEditor.Build(EventEditor.DraftFrom(mirror, Vienna), Own, Vienna, Now, mirror).Error.Code.Should().Be("event.readonly");

        var original = mirror with { Origin = null };
        var other = Own with { Id = "Google:g1:b" };
        EventEditor.Build(EventEditor.DraftFrom(original, Vienna), other, Vienna, Now, original).Error.Code.Should().Be("event.calendar");
    }

    [Fact]
    public void Time_zone_id_is_iana()
    {
        EventEditor.TimeZoneId(Vienna).Should().Be("Europe/Vienna");
        EventEditor.TimeZoneId(TimeZoneInfo.Utc).Should().NotBeNullOrWhiteSpace();
    }
}
