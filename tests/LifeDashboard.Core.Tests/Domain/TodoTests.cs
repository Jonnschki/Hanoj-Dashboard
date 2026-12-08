using LifeDashboard.Core.Todos;

namespace LifeDashboard.Core.Tests.Domain;

public sealed class TodoTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 8);
    private static readonly TimeZoneInfo Vienna = TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna");

    private static TodoItem Todo(string title, DateOnly? date = null, TimeOnly? time = null) => TodoItem.Create(title, date, time, Now.AddDays(-1)).Value;

    [Fact]
    public void Create_checks_title_and_time_without_date()
    {
        TodoItem.Create("  ", Today, null, Now).IsFailure.Should().BeTrue();
        TodoItem.Create(new string('x', TodoItem.MaxTitleLength + 1), null, null, Now).IsFailure.Should().BeTrue();
        TodoItem.Create("Anrufen", null, new TimeOnly(9, 0), Now).Error.Code.Should().Be("todo.due");
        TodoItem.Create("  Anrufen ", Today, null, Now).Value.Title.Should().Be("Anrufen");
    }

    [Fact]
    public void Agenda_groups_by_due_date_and_keeps_done_for_a_week()
    {
        var items = new[]
        {
            Todo("Später", Today.AddDays(3)),
            Todo("Heute 15", Today, new TimeOnly(15, 0)),
            Todo("Heute ohne Zeit", Today),
            Todo("Überfällig", Today.AddDays(-1)),
            Todo("Irgendwann"),
            Todo("Erledigt gestern", Today) with { DoneUtc = Now.AddDays(-1) },
            Todo("Erledigt lange her", Today) with { DoneUtc = Now.AddDays(-8) },
        };

        var agenda = TodoAgenda.From(items, Today, Now);

        agenda.Overdue.Select(t => t.Title).Should().Equal("Überfällig");
        agenda.Today.Select(t => t.Title).Should().Equal("Heute 15", "Heute ohne Zeit");
        agenda.Upcoming.Select(t => t.Title).Should().Equal("Später");
        agenda.Someday.Select(t => t.Title).Should().Equal("Irgendwann");
        agenda.RecentlyDone.Select(t => t.Title).Should().Equal("Erledigt gestern");
        agenda.OpenCount.Should().Be(5);
        agenda.DigestLine().Should().Be("Aufgaben: 3 fällig (1 überfällig) · Überfällig, Heute 15, Heute ohne Zeit");
        TodoAgenda.From([Todo("Später", Today.AddDays(1))], Today, Now).DigestLine().Should().BeNull();
    }

    [Fact]
    public void Reminder_is_due_at_local_time_and_only_shortly_after()
    {
        var todo = Todo("Zahnarzt", Today, new TimeOnly(10, 30)); // 10:30 Wien = 09:30 UTC (Winterzeit)
        todo.DueUtc(Vienna).Should().Be(new DateTimeOffset(2026, 12, 8, 9, 30, 0, TimeSpan.Zero));

        TodoAgenda.RemindersDue([todo], new DateTimeOffset(2026, 12, 8, 9, 29, 0, TimeSpan.Zero), Vienna).Should().BeEmpty();
        TodoAgenda.RemindersDue([todo], new DateTimeOffset(2026, 12, 8, 9, 31, 0, TimeSpan.Zero), Vienna).Should().ContainSingle();
        TodoAgenda.RemindersDue([todo with { ReminderSent = true }], new DateTimeOffset(2026, 12, 8, 9, 31, 0, TimeSpan.Zero), Vienna).Should().BeEmpty();
        TodoAgenda.RemindersDue([todo], new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero), Vienna).Should().BeEmpty("mehr als 2 Stunden vorbei");
        TodoAgenda.RemindersDue([todo with { DoneUtc = Now }], new DateTimeOffset(2026, 12, 8, 9, 31, 0, TimeSpan.Zero), Vienna).Should().BeEmpty();
    }

    [Fact]
    public void Changing_the_due_time_reminds_again()
    {
        var reminded = Todo("Zahnarzt", Today, new TimeOnly(10, 30)) with { ReminderSent = true };

        reminded.Edit("Zahnarzt (verschoben)", Today, new TimeOnly(10, 30)).Value.ReminderSent.Should().BeTrue();
        reminded.Edit("Zahnarzt", Today.AddDays(1), new TimeOnly(10, 30)).Value.ReminderSent.Should().BeFalse();
    }

    [Fact]
    public void Time_in_the_spring_gap_moves_to_the_next_valid_time()
    {
        var todo = Todo("Uhr umstellen", new DateOnly(2026, 3, 29), new TimeOnly(2, 30));

        todo.DueUtc(Vienna).Should().Be(new DateTimeOffset(2026, 3, 29, 1, 0, 0, TimeSpan.Zero)); // 03:00 Sommerzeit
    }
}
