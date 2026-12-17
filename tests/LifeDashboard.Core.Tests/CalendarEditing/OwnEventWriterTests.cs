using LifeDashboard.Core.CalendarEditing;
using LifeDashboard.Core.Common;
using LifeDashboard.Core.Domain;
using LifeDashboard.Core.Tests.TestDoubles;

namespace LifeDashboard.Core.Tests.CalendarEditing;

public sealed class OwnEventWriterTests
{
    private static EventDraft Draft(SyncTestBed bed, CalendarInfo calendar, string title = "Friseur")
    {
        var draft = EventEditor.NewDraft(bed.Clock.UtcNow, bed.Clock.LocalTimeZone, calendar.Id);
        draft.Title = title;
        draft.Location = "Wien";
        return draft;
    }

    [Fact]
    public async Task Created_event_lands_in_own_calendar_as_original()
    {
        var bed = new SyncTestBed();

        var result = await OwnEventWriter.CreateAsync(bed.Google, bed.PrivateA, Draft(bed, bed.PrivateA), bed.Clock);

        result.IsSuccess.Should().BeTrue();
        var stored = bed.Google.EventsOf(bed.PrivateA).Should().ContainSingle().Subject;
        stored.Id.Should().Be(result.Value.Id).And.NotBeEmpty();
        stored.Title.Should().Be("Friseur");
        stored.Origin.Should().BeNull();
        ((TimedSchedule)stored.Schedule).StartUtc.Should().Be(SyncTestBed.Start.AddHours(1));
    }

    [Fact]
    public async Task Created_event_is_mirrored_by_the_next_sync()
    {
        var bed = new SyncTestBed();
        await OwnEventWriter.CreateAsync(bed.Google, bed.PrivateA, Draft(bed, bed.PrivateA), bed.Clock);

        var report = await bed.Engine.RunAsync(bed.Request());

        report.Created.Should().Be(2, "PrivateB und Work bekommen eine Spiegelung");
        bed.Google.EventsOf(bed.PrivateB).Should().ContainSingle().Which.Origin.Should().NotBeNull();
    }

    [Fact]
    public async Task Writing_to_a_shared_calendar_is_refused_before_the_provider_is_asked()
    {
        var bed = new SyncTestBed();

        var result = await OwnEventWriter.CreateAsync(bed.Microsoft, bed.Boss, Draft(bed, bed.Boss), bed.Clock);

        result.IsFailure.Should().BeTrue();
        bed.Microsoft.WriterRequests.Should().Be(0);
        bed.Microsoft.EventsOf(bed.Boss).Should().BeEmpty();
    }

    [Fact]
    public async Task Own_original_can_be_updated_and_deleted()
    {
        var bed = new SyncTestBed();
        var original = bed.Google.Seed(bed.PrivateA, SyncTestBed.NewEvent("Training"));
        var draft = EventEditor.DraftFrom(original, bed.Clock.LocalTimeZone);
        draft.Title = "Training (verschoben)";
        draft.ChangeStartTime(new TimeOnly(18, 0));

        var updated = await OwnEventWriter.UpdateAsync(bed.Google, bed.PrivateA, original, draft, bed.Clock);

        updated.IsSuccess.Should().BeTrue();
        var stored = bed.Google.EventsOf(bed.PrivateA).Should().ContainSingle().Subject;
        stored.Id.Should().Be(original.Id);
        stored.Title.Should().Be("Training (verschoben)");
        ((TimedSchedule)stored.Schedule).Duration.Should().Be(TimeSpan.FromHours(1));

        (await OwnEventWriter.DeleteAsync(bed.Google, bed.PrivateA, stored)).IsSuccess.Should().BeTrue();
        bed.Google.EventsOf(bed.PrivateA).Should().BeEmpty();
    }

    [Fact]
    public async Task Edited_original_updates_its_mirrors_on_next_sync()
    {
        var bed = new SyncTestBed();
        var original = bed.Google.Seed(bed.PrivateA, SyncTestBed.NewEvent("Konzert"));
        await bed.Engine.RunAsync(bed.Request());
        bed.Clock.Advance(TimeSpan.FromMinutes(5));

        var draft = EventEditor.DraftFrom(original, bed.Clock.LocalTimeZone);
        draft.Title = "Konzert (Halle 2)";
        await OwnEventWriter.UpdateAsync(bed.Google, bed.PrivateA, original, draft, bed.Clock);
        var report = await bed.Engine.RunAsync(bed.Request());

        report.Updated.Should().BeGreaterThan(0);
        bed.Google.EventsOf(bed.PrivateB).Should().ContainSingle().Which.Title.Should().Be("Konzert (Halle 2)");
    }

    [Fact]
    public async Task Mirrors_and_foreign_events_are_neither_updated_nor_deleted()
    {
        var bed = new SyncTestBed();
        bed.Google.Seed(bed.PrivateA, SyncTestBed.NewEvent("Original"));
        await bed.Engine.RunAsync(bed.Request());
        var mirror = bed.Google.EventsOf(bed.PrivateB).Single();
        var foreign = bed.Microsoft.Seed(bed.Boss, SyncTestBed.NewEvent("Chef-Termin"));
        var writes = bed.Google.WriteCount + bed.Microsoft.WriteCount;

        var update = await OwnEventWriter.UpdateAsync(bed.Google, bed.PrivateB, mirror, EventEditor.DraftFrom(mirror, bed.Clock.LocalTimeZone), bed.Clock);
        var deleteMirror = await OwnEventWriter.DeleteAsync(bed.Google, bed.PrivateB, mirror);
        var deleteForeign = await OwnEventWriter.DeleteAsync(bed.Microsoft, bed.Boss, foreign);

        update.Error.Code.Should().Be("event.readonly");
        deleteMirror.Error.Code.Should().Be("event.readonly");
        deleteForeign.Error.Code.Should().Be("event.readonly");
        (bed.Google.WriteCount + bed.Microsoft.WriteCount).Should().Be(writes);
        bed.Microsoft.EventsOf(bed.Boss).Should().ContainSingle();
    }

    [Fact]
    public async Task Calendar_of_another_account_is_a_programming_error()
    {
        var bed = new SyncTestBed();

        var act = () => OwnEventWriter.CreateAsync(bed.Google, bed.Work, Draft(bed, bed.Work), bed.Clock);

        await act.Should().ThrowAsync<ArgumentException>();
        bed.Microsoft.EventsOf(bed.Work).Should().BeEmpty();
    }

    [Fact]
    public async Task Provider_failure_is_returned_as_result()
    {
        var bed = new SyncTestBed();
        var gone = SyncTestBed.NewEvent("Weg") with { Id = "unbekannt", CalendarId = bed.PrivateA.Id };

        var result = await OwnEventWriter.DeleteAsync(bed.Google, bed.PrivateA, gone);

        result.Error.Code.Should().Be(Errors.NotFound("x").Code);
    }
}
