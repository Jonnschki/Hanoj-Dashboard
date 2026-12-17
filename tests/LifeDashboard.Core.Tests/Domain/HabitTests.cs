using LifeDashboard.Core.Habits;

namespace LifeDashboard.Core.Tests.Domain;

public sealed class HabitTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);

    // Donnerstag; die Woche beginnt am Montag, 14.12.
    private static readonly DateOnly Today = new(2026, 12, 17);

    private static Habit Daily(string name = "Lesen", int order = 0) => Habit.Create(name, "📚", HabitFrequency.Daily, 7, order, Now).Value;

    private static Habit Weekly(int times, string name = "Laufen", int order = 0) => Habit.Create(name, null, HabitFrequency.Weekly, times, order, Now).Value;

    private static DateOnly[] Days(params int[] offsetsFromToday) => [.. offsetsFromToday.Select(o => Today.AddDays(o))];

    [Fact]
    public void Create_checks_name_emoji_and_weekly_target()
    {
        Habit.Create(" ", null, HabitFrequency.Daily, 7, 0, Now).Error.Code.Should().Be("habit.name");
        Habit.Create(new string('x', Habit.MaxNameLength + 1), null, HabitFrequency.Daily, 7, 0, Now).IsFailure.Should().BeTrue();
        Habit.Create("Lesen", new string('x', 20), HabitFrequency.Daily, 7, 0, Now).Error.Code.Should().Be("habit.emoji");
        Habit.Create("Laufen", null, HabitFrequency.Weekly, 0, 0, Now).Error.Code.Should().Be("habit.target");
        Habit.Create("Laufen", null, HabitFrequency.Weekly, 8, 0, Now).Error.Code.Should().Be("habit.target");

        var habit = Habit.Create("  Lesen ", "  ", HabitFrequency.Daily, 3, 0, Now).Value;
        habit.Name.Should().Be("Lesen");
        habit.Emoji.Should().BeNull();
        habit.WeeklyGoal.Should().Be(7, "täglich heißt sieben Tage pro Woche");
        habit.TargetText.Should().Be("täglich");
        Weekly(3).TargetText.Should().Be("3× pro Woche");
    }

    [Fact]
    public void Editing_keeps_id_and_creation_time()
    {
        var habit = Daily();
        var edited = habit.Edit("Lesen 20 min", "📖", HabitFrequency.Weekly, 5).Value;

        edited.Id.Should().Be(habit.Id);
        edited.CreatedUtc.Should().Be(habit.CreatedUtc);
        edited.WeeklyGoal.Should().Be(5);
        habit.Edit("", null, HabitFrequency.Daily, 7).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Week_starts_on_monday()
    {
        HabitTracker.WeekStart(new DateOnly(2026, 12, 14)).Should().Be(new DateOnly(2026, 12, 14));
        HabitTracker.WeekStart(new DateOnly(2026, 12, 17)).Should().Be(new DateOnly(2026, 12, 14));
        HabitTracker.WeekStart(new DateOnly(2026, 12, 20)).Should().Be(new DateOnly(2026, 12, 14), "Sonntag gehört noch zur Woche");
    }

    [Fact]
    public void Today_is_the_local_day_of_the_user()
    {
        var vienna = TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna");
        HabitTracker.Today(new DateTimeOffset(2026, 12, 16, 23, 30, 0, TimeSpan.Zero), vienna).Should().Be(new DateOnly(2026, 12, 17), "in Wien ist es schon 0:30");
    }

    [Fact]
    public void Daily_streak_counts_consecutive_days_including_today()
    {
        var status = HabitTracker.Evaluate(Daily(), Days(0, -1, -2, -4), Today);

        status.DoneToday.Should().BeTrue();
        status.Streak.Should().Be(3);
        status.StreakText.Should().Be("3 Tage");
    }

    [Fact]
    public void Daily_streak_is_not_broken_while_today_is_still_open()
    {
        var status = HabitTracker.Evaluate(Daily(), Days(-1, -2), Today);

        status.DoneToday.Should().BeFalse();
        status.DoneYesterday.Should().BeTrue();
        status.Streak.Should().Be(2);
        status.IsOpenToday.Should().BeTrue();
    }

    [Fact]
    public void Daily_streak_is_zero_after_a_missed_day()
        => HabitTracker.Evaluate(Daily(), Days(-2, -3), Today).Streak.Should().Be(0);

    [Fact]
    public void Checks_after_today_are_ignored()
        => HabitTracker.Evaluate(Daily(), Days(1), Today).ThisWeek.Count.Should().Be(0);

    [Fact]
    public void Weekly_progress_counts_days_since_monday()
    {
        // Montag, Mittwoch, Donnerstag dieser Woche; Sonntag davor gehört zur Vorwoche.
        var status = HabitTracker.Evaluate(Weekly(4), Days(-3, -1, 0, -4), Today);

        status.ThisWeek.Should().Be(new HabitWeek(new DateOnly(2026, 12, 14), 3, 4));
        status.ThisWeek.GoalMet.Should().BeFalse();
    }

    [Fact]
    public void Weekly_streak_counts_consecutive_weeks_reaching_the_goal()
    {
        // Ziel 2: diese Woche erreicht, Vorwoche erreicht, die Woche davor nur 1×, davor wieder erreicht.
        var checks = Days(0, -1, -7, -8, -14, -21, -22);
        var status = HabitTracker.Evaluate(Weekly(2), checks, Today);

        status.Streak.Should().Be(2);
        status.StreakText.Should().Be("2 Wochen");
        status.LastWeeks.Select(w => w.Count).Should().Equal(2, 1, 2, 2);
    }

    [Fact]
    public void Weekly_streak_is_not_broken_while_this_week_is_still_running()
    {
        // Ziel 3: diese Woche erst 1×, die zwei Wochen davor erreicht.
        var checks = Days(0, -7, -8, -9, -14, -15, -16);
        var status = HabitTracker.Evaluate(Weekly(3), checks, Today);

        status.Streak.Should().Be(2);
        status.IsOpenToday.Should().BeFalse("heute schon abgehakt");
    }

    [Fact]
    public void Weekly_habit_is_not_open_once_the_goal_is_reached()
    {
        var status = HabitTracker.Evaluate(Weekly(2), Days(-3, -2), Today);

        status.DoneToday.Should().BeFalse();
        status.IsOpenToday.Should().BeFalse();
    }

    [Fact]
    public void Dot_row_shows_the_last_seven_days_oldest_first()
    {
        var status = HabitTracker.Evaluate(Daily(), Days(0, -6, -7), Today);

        status.LastDays.Should().HaveCount(7);
        status.LastDays[0].Should().Be(new HabitDay(Today.AddDays(-6), true));
        status.LastDays[^1].Should().Be(new HabitDay(Today, true));
        status.LastDays.Count(d => d.Done).Should().Be(2);
    }

    [Fact]
    public void Only_today_and_yesterday_can_be_toggled()
    {
        HabitTracker.CanToggle(Today, Today).IsSuccess.Should().BeTrue();
        HabitTracker.CanToggle(Today.AddDays(-1), Today).IsSuccess.Should().BeTrue();
        HabitTracker.CanToggle(Today.AddDays(-2), Today).IsFailure.Should().BeTrue();
        HabitTracker.CanToggle(Today.AddDays(1), Today).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Evaluate_skips_archived_habits_and_keeps_the_order()
    {
        var reading = Daily("Lesen", order: 1);
        var running = Weekly(3, order: 0);
        var archived = Daily("Alt", order: 2) with { ArchivedUtc = Now };
        var checks = new[] { new HabitCheck(reading.Id, Today), new HabitCheck(archived.Id, Today) };

        var statuses = HabitTracker.Evaluate([reading, running, archived], checks, Today);

        statuses.Select(s => s.Habit.Name).Should().Equal("Laufen", "Lesen");
        statuses[1].DoneToday.Should().BeTrue();
    }

    [Fact]
    public void Digest_line_lists_habits_still_open_today()
    {
        var reading = Daily("Lesen", order: 0);
        var running = Weekly(3, order: 1);
        var water = Daily("Wasser", order: 2);
        var checks = new[] { new HabitCheck(water.Id, Today) };

        HabitTracker.DigestLine(HabitTracker.Evaluate([reading, running, water], checks, Today))
            .Should().Be("Gewohnheiten: 2 offen · Lesen, Laufen");
        HabitTracker.DigestLine(HabitTracker.Evaluate([water], checks, Today)).Should().BeNull();
        HabitTracker.DigestLine([]).Should().BeNull();
    }

    [Fact]
    public void Week_result_counts_each_habit_against_its_goal()
    {
        var reading = Daily("Lesen", order: 0);
        var running = Weekly(2, order: 1);
        var monday = new DateOnly(2026, 12, 7);
        var checks = Enumerable.Range(0, 7).Select(i => new HabitCheck(reading.Id, monday.AddDays(i)))
            .Append(new HabitCheck(running.Id, monday))
            .Append(new HabitCheck(running.Id, monday.AddDays(7))); // nächste Woche, zählt nicht

        var results = HabitTracker.Week([reading, running], checks, monday);

        results.Should().Equal(new HabitWeekResult(reading, 7, 7), new HabitWeekResult(running, 1, 2));
        HabitTracker.WeekLine(results).Should().Be("1 von 2 erreicht");
        HabitTracker.WeekLine([]).Should().BeNull();
    }

    [Fact]
    public void Moving_a_habit_renumbers_only_what_changed()
    {
        var a = Daily("A", order: 0);
        var b = Daily("B", order: 1);
        var c = Daily("C", order: 2);

        var changed = HabitTracker.Move([a, b, c], c.Id, -1);

        changed.Select(h => (h.Name, h.SortOrder)).Should().Equal(("C", 1), ("B", 2));
        HabitTracker.Move([a, b, c], a.Id, -1).Should().BeEmpty("schon ganz oben");
        HabitTracker.Move([a, b, c], "fehlt", 1).Should().BeEmpty();
        HabitTracker.NextSortOrder([a, b, c]).Should().Be(3);
        HabitTracker.NextSortOrder([]).Should().Be(0);
    }
}
