using LifeDashboard.Core.Todos;

namespace LifeDashboard.Core.Tests.Domain;

public sealed class TodoRecurrenceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero); // Di 8.12., 10:00 in Wien
    private static readonly DateOnly Today = new(2026, 12, 8);
    private static readonly TimeZoneInfo Vienna = TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna");

    private static TodoItem Series(TodoRepeat repeat, DateOnly due, TimeOnly? time = null)
        => TodoItem.Create("Serie", due, time, Now.AddDays(-30), repeat).Value;

    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    [Fact]
    public void Daily_moves_to_the_next_day()
        => TodoRecurrence.Next(TodoRepeat.Daily, Today, Today).Should().Be(D(2026, 12, 9));

    [Fact]
    public void Weekdays_skip_the_weekend()
    {
        TodoRecurrence.Next(TodoRepeat.Weekdays, Today, D(2026, 12, 8)).Should().Be(D(2026, 12, 9));
        TodoRecurrence.Next(TodoRepeat.Weekdays, Today, D(2026, 12, 11)).Should().Be(D(2026, 12, 14), "Freitag → Montag");
        TodoRecurrence.Next(TodoRepeat.Weekdays, Today, D(2026, 12, 12)).Should().Be(D(2026, 12, 14), "Samstag → Montag");
    }

    [Fact]
    public void Weekly_keeps_the_weekday_of_the_anchor()
    {
        TodoRecurrence.Next(TodoRepeat.Weekly, Today, Today).Should().Be(D(2026, 12, 15));
        TodoRecurrence.Next(TodoRepeat.Weekly, Today, D(2026, 12, 9)).Should().Be(D(2026, 12, 15), "verschobener Termin, Serie bleibt am Dienstag");
    }

    [Fact]
    public void Monthly_uses_the_last_day_of_shorter_months_and_returns_to_the_anchor_day()
    {
        var anchor = D(2027, 1, 31);

        TodoRecurrence.Next(TodoRepeat.Monthly, anchor, D(2027, 1, 31)).Should().Be(D(2027, 2, 28));
        TodoRecurrence.Next(TodoRepeat.Monthly, anchor, D(2027, 2, 28)).Should().Be(D(2027, 3, 31));
        TodoRecurrence.Next(TodoRepeat.Monthly, anchor, D(2027, 3, 31)).Should().Be(D(2027, 4, 30));
        TodoRecurrence.Next(TodoRepeat.Monthly, D(2028, 1, 30), D(2028, 1, 30)).Should().Be(D(2028, 2, 29), "Schaltjahr");
        TodoRecurrence.Next(TodoRepeat.Monthly, D(2026, 12, 15), D(2026, 12, 15)).Should().Be(D(2027, 1, 15), "über den Jahreswechsel");
    }

    [Fact]
    public void Completing_a_one_off_task_just_marks_it_done()
    {
        var todo = TodoItem.Create("Einmal", Today, null, Now).Value;

        var completion = todo.Complete(Now, Vienna);

        completion.Done.Should().Be(todo with { DoneUtc = Now });
        completion.Next.Should().BeNull();
    }

    [Fact]
    public void Completing_a_recurring_task_keeps_a_done_copy_and_moves_the_series()
    {
        var todo = Series(TodoRepeat.Daily, Today, new TimeOnly(9, 30)) with { ReminderSent = true };

        var completion = todo.Complete(Now, Vienna);

        completion.Done.Id.Should().NotBe(todo.Id);
        completion.Done.DoneUtc.Should().Be(Now);
        completion.Done.DueDate.Should().Be(Today);
        completion.Done.Repeat.Should().Be(TodoRepeat.None, "die erledigte Kopie ist keine Serie mehr");
        completion.Next.Should().Be(todo with { DueDate = D(2026, 12, 9), ReminderSent = false }, "gleiche Id, neue Erinnerung");
    }

    [Fact]
    public void Next_date_is_based_on_the_due_date_not_on_the_completion_date()
    {
        var mondayTask = Series(TodoRepeat.Weekly, D(2026, 12, 7)); // gestern (Mo) fällig, heute (Di) erledigt

        mondayTask.Complete(Now, Vienna).Next!.DueDate.Should().Be(D(2026, 12, 14));
    }

    [Fact]
    public void Long_overdue_series_jumps_to_the_next_date_not_in_the_past_without_catch_up_copies()
    {
        Series(TodoRepeat.Daily, D(2026, 11, 1)).Complete(Now, Vienna).Next!.DueDate.Should().Be(Today);
        Series(TodoRepeat.Weekly, D(2026, 11, 3)).Complete(Now, Vienna).Next!.DueDate.Should().Be(Today, "heute ist wieder Dienstag");
        Series(TodoRepeat.Weekdays, D(2026, 11, 6)).Complete(Now, Vienna).Next!.DueDate.Should().Be(Today);
        Series(TodoRepeat.Monthly, D(2026, 10, 31)).Complete(Now, Vienna).Next!.DueDate.Should().Be(D(2026, 12, 31));
    }

    [Fact]
    public void A_time_that_already_passed_today_moves_the_series_to_tomorrow()
    {
        var yesterday = Today.AddDays(-1);

        Series(TodoRepeat.Daily, yesterday, new TimeOnly(8, 0)).Complete(Now, Vienna).Next!.DueDate.Should().Be(Today.AddDays(1), "heute 8:00 ist schon vorbei");
        Series(TodoRepeat.Daily, yesterday, new TimeOnly(20, 0)).Complete(Now, Vienna).Next!.DueDate.Should().Be(Today);
    }

    [Fact]
    public void Daily_reminder_keeps_the_local_time_across_the_daylight_saving_change()
    {
        var saturday = D(2026, 3, 28);
        var todo = Series(TodoRepeat.Daily, saturday, new TimeOnly(7, 0));
        var doneAt = new DateTimeOffset(2026, 3, 28, 6, 30, 0, TimeSpan.Zero); // 07:30 Winterzeit
        todo.DueUtc(Vienna).Should().Be(new DateTimeOffset(2026, 3, 28, 6, 0, 0, TimeSpan.Zero));

        var next = todo.Complete(doneAt, Vienna).Next!;

        next.DueDate.Should().Be(D(2026, 3, 29));
        next.DueUtc(Vienna).Should().Be(new DateTimeOffset(2026, 3, 29, 5, 0, 0, TimeSpan.Zero), "07:00 Sommerzeit");
        TodoAgenda.RemindersDue([next], new DateTimeOffset(2026, 3, 29, 5, 1, 0, TimeSpan.Zero), Vienna).Should().ContainSingle();
    }

    [Fact]
    public void A_repeat_needs_a_due_date()
    {
        TodoItem.Create("Serie", null, null, Now, TodoRepeat.Daily).Error.Code.Should().Be("todo.repeat");
        Series(TodoRepeat.Daily, Today).Edit("Serie", null, null).Error.Code.Should().Be("todo.repeat");
        TodoItem.Create("Serie", Today, null, Now, (TodoRepeat)42).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Editing_to_never_stops_the_series()
    {
        var stopped = Series(TodoRepeat.Weekly, Today).Edit("Serie", Today, null, TodoRepeat.None).Value;

        stopped.Repeat.Should().Be(TodoRepeat.None);
        stopped.RepeatAnchor.Should().BeNull();
        stopped.IsRecurring.Should().BeFalse();
        stopped.Complete(Now, Vienna).Next.Should().BeNull();
    }

    [Fact]
    public void Editing_without_a_repeat_keeps_it_and_a_new_date_becomes_the_new_anchor()
    {
        var todo = Series(TodoRepeat.Weekly, Today);

        todo.Edit("Neu", Today, null).Value.Should().Be(todo with { Title = "Neu" });
        todo.Edit("Serie", D(2026, 12, 10), null).Value.RepeatAnchor.Should().Be(D(2026, 12, 10), "Serie jetzt donnerstags");
        todo.Edit("Serie", Today, null, TodoRepeat.Monthly).Value.Should().Be(todo with { Repeat = TodoRepeat.Monthly });
    }

    [Fact]
    public void Postponing_one_occurrence_keeps_the_rhythm_of_the_series()
    {
        var tuesdayTask = Series(TodoRepeat.Weekly, Today);

        var postponed = tuesdayTask.MoveTo(Today.AddDays(1));
        var next = postponed.Complete(Now.AddDays(1), Vienna).Next!;

        postponed.RepeatAnchor.Should().Be(Today);
        next.DueDate.Should().Be(D(2026, 12, 15), "weiter dienstags");
    }

    [Fact]
    public void Skipping_moves_to_the_next_date_without_a_done_copy()
    {
        Series(TodoRepeat.Daily, Today).Skip(Now, Vienna)!.DueDate.Should().Be(Today.AddDays(1));
        TodoItem.Create("Einmal", Today, null, Now).Value.Skip(Now, Vienna).Should().BeNull();
    }
}
