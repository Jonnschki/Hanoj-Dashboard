using LifeDashboard.Core.Domain;
using LifeDashboard.Core.Todos;

namespace LifeDashboard.Core.Tests.Domain;

public sealed class TodoManagementTests
{
    // 8.12.2026 (Di), 09:00 UTC = 10:00 Wien
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 8);
    private static readonly TimeZoneInfo Vienna = TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna");

    private static TodoItem Todo(string title, DateOnly? date = null, TimeOnly? time = null) => TodoItem.Create(title, date, time, Now.AddDays(-1)).Value;

    private static DateTimeOffset Local(int day, int hour, int minute = 0) => new DateTimeOffset(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(1)).ToUniversalTime();

    private static CalendarEvent Busy(DateTimeOffset start, DateTimeOffset end, ShowAs showAs = ShowAs.Busy)
        => new("e" + start.Ticks, "cal", "Termin", null, null, new TimedSchedule(start, end, "Europe/Vienna"), EventVisibility.Normal, showAs, Now);

    [Fact]
    public void Quick_add_takes_list_and_importance_out_of_the_title()
    {
        TodoQuickAdd.Parse("Steuer abgeben #Finanzen !").Should().Be(new TodoQuickInput("Steuer abgeben", "Finanzen", TodoPriority.High));
        TodoQuickAdd.Parse("#Einkauf Milch #Zweite").Should().Be(new TodoQuickInput("Milch #Zweite", "Einkauf", null));
        TodoQuickAdd.Parse("Was tun? Achtung!").Should().Be(new TodoQuickInput("Was tun? Achtung!", null, null), "nur ein alleinstehendes ! zählt");
        TodoQuickAdd.Parse("Nur # und #!").Title.Should().Be("Nur # und #!");
        TodoQuickAdd.Parse(null).Title.Should().BeEmpty();
    }

    [Fact]
    public void Details_are_trimmed_and_checked()
    {
        var todo = Todo("Bericht").WithDetails(" #Arbeit ", TodoPriority.High, "  ").Value;
        todo.ListName.Should().Be("Arbeit");
        todo.Priority.Should().Be(TodoPriority.High);
        todo.Notes.Should().BeNull();

        Todo("Bericht").WithDetails("  ", TodoPriority.Normal, null).Value.ListName.Should().BeNull();
        Todo("Bericht").WithDetails(new string('x', TodoItem.MaxListLength + 1), TodoPriority.Normal, null).Error.Code.Should().Be("todo.list");
        Todo("Bericht").WithDetails(null, TodoPriority.Normal, new string('x', TodoItem.MaxNotesLength + 1)).Error.Code.Should().Be("todo.notes");
        Todo("Bericht").WithDetails(null, (TodoPriority)42, null).Error.Code.Should().Be("todo.priority");
    }

    [Fact]
    public void Important_tasks_come_first_within_a_day()
    {
        var items = new[]
        {
            Todo("Normal früh", Today, new TimeOnly(8, 0)),
            Todo("Wichtig spät", Today, new TimeOnly(18, 0)) with { Priority = TodoPriority.High },
            Todo("Unwichtig", Today) with { Priority = TodoPriority.Low },
            Todo("Morgen wichtig", Today.AddDays(1)) with { Priority = TodoPriority.High },
            Todo("Irgendwann"),
            Todo("Irgendwann wichtig") with { Priority = TodoPriority.High },
        };

        var agenda = TodoAgenda.From(items, Today, Now);

        agenda.Today.Select(t => t.Title).Should().Equal("Wichtig spät", "Normal früh", "Unwichtig");
        agenda.Upcoming.Select(t => t.Title).Should().Equal("Morgen wichtig");
        agenda.Someday.Select(t => t.Title).Should().Equal("Irgendwann wichtig", "Irgendwann");
    }

    [Fact]
    public void Filter_by_list_importance_and_search()
    {
        var work = Todo("Bericht schreiben") with { ListName = "Arbeit", Notes = "für Chef" };
        var workDone = Todo("Mails") with { ListName = "arbeit", DoneUtc = Now };
        var shop = Todo("Milch") with { ListName = "Einkauf", Priority = TodoPriority.High };
        var loose = Todo("Keller");
        TodoItem[] all = [work, workDone, shop, loose];

        new TodoFilter("Arbeit").Apply(all).Should().Equal(work, workDone);
        new TodoFilter(TodoFilter.NoList).Apply(all).Should().Equal(loose);
        new TodoFilter(OnlyImportant: true).Apply(all).Should().Equal(shop);
        new TodoFilter(Search: "chef").Apply(all).Should().Equal([work], "Notizen werden mit durchsucht");
        new TodoFilter(Search: "einkauf").Apply(all).Should().Equal(shop);
        new TodoFilter().IsActive.Should().BeFalse();
        new TodoFilter(Search: "  ").Apply(all).Should().HaveCount(4);

        TodoFilter.Lists(all).Should().Equal(("Arbeit", 1), ("Einkauf", 1));
    }

    [Fact]
    public void Planning_moves_the_due_day_and_a_series_does_not_carry_the_block_over()
    {
        var plan = new TodoPlan("cal", "ev1", Local(10, 14), 60);

        var planned = Todo("Steuer", Today, new TimeOnly(9, 0)).PlannedAs(plan, Vienna);
        planned.DueDate.Should().Be(new DateOnly(2026, 12, 10));
        planned.DueTime.Should().BeNull("die Erinnerung galt für den alten Tag");
        planned.Plan.Should().Be(plan);

        var sameDay = Todo("Steuer", new DateOnly(2026, 12, 10), new TimeOnly(9, 0)).PlannedAs(plan, Vienna);
        sameDay.DueTime.Should().Be(new TimeOnly(9, 0));
        sameDay.Unplanned().Plan.Should().BeNull();

        var series = TodoItem.Create("Wochenplanung", Today, null, Now, TodoRepeat.Weekly).Value.PlannedAs(new TodoPlan("cal", "ev2", Local(8, 15), 30), Vienna);
        var completion = series.Complete(Now, Vienna);
        completion.Done.Plan.Should().NotBeNull("der erledigte Termin behält seinen Block");
        completion.Next!.Plan.Should().BeNull();
        completion.Next.DueDate.Should().Be(Today.AddDays(7));
    }

    [Fact]
    public void Free_slots_start_now_skip_busy_times_and_ignore_free_and_all_day_events()
    {
        var events = new[]
        {
            Busy(Local(8, 10, 30), Local(8, 12, 0)),
            Busy(Local(8, 12, 0), Local(8, 13, 0), ShowAs.Free),
            new CalendarEvent("ganz", "cal", "Urlaub", null, null, new AllDaySchedule(Today, Today.AddDays(1)), EventVisibility.Normal, ShowAs.Busy, Now),
        };

        // 10:00 Wien, 30 Minuten frei bis 10:30
        var slots = TodoScheduling.FreeSlots(events, Now, Vienna, 30);
        slots.Should().Equal(Local(8, 10, 0), Local(8, 12, 0), Local(9, 8, 0));

        // 60 Minuten passen nicht vor 10:30: erst nach dem Termin
        TodoScheduling.FreeSlots(events, Now, Vienna, 60, max: 1).Should().Equal(Local(8, 12, 0));

        // Jetzt um 10:07 → auf 10:15 aufgerundet
        TodoScheduling.FreeSlots([], Now.AddMinutes(7), Vienna, 15, max: 1).Should().Equal(Local(8, 10, 15));

        // Nach 20 Uhr gibt es heute nichts mehr
        TodoScheduling.FreeSlots([], Local(8, 19, 45), Vienna, 30, max: 1).Should().Equal(Local(9, 8, 0));
    }

    [Fact]
    public void Draft_for_a_task_carries_title_notes_and_duration()
    {
        var todo = Todo("Steuer") with { Notes = "Belege im Ordner" };

        var draft = TodoScheduling.DraftFor(todo, "cal", new DateOnly(2026, 12, 10), new TimeOnly(23, 30), 60);

        draft.Title.Should().Be("Steuer");
        draft.Notes.Should().Be("Belege im Ordner\n\n" + TodoScheduling.NoteFooter);
        draft.CalendarId.Should().Be("cal");
        draft.EndDate.Should().Be(new DateOnly(2026, 12, 11));
        draft.EndTime.Should().Be(new TimeOnly(0, 30));
        TodoScheduling.DraftFor(Todo("Kurz"), "cal", Today, new TimeOnly(9, 0), 15).Notes.Should().Be(TodoScheduling.NoteFooter);
    }

    [Fact]
    public void Calendar_view_lists_open_tasks_of_a_day_without_a_block()
    {
        var plain = Todo("Anrufen", Today, new TimeOnly(16, 0));
        var important = Todo("Wichtig", Today) with { Priority = TodoPriority.High };
        var planned = Todo("Geblockt", Today) with { Plan = new TodoPlan("cal", "ev", Local(8, 14), 30) };
        var done = Todo("Fertig", Today) with { DoneUtc = Now };

        TodoScheduling.DueWithoutPlan([plain, important, planned, done, Todo("Morgen", Today.AddDays(1))], Today)
            .Should().Equal(important, plain);
    }
}
