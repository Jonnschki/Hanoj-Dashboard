using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Habits;
using LifeDashboard.Infrastructure.Demo;
using LifeDashboard.Infrastructure.Persistence;
using NSubstitute;

namespace LifeDashboard.Infrastructure.Tests;

public sealed class HabitStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 17);

    [Fact]
    public async Task Saves_orders_archives_and_deletes_habits()
    {
        await using var temp = new TempDatabase();
        await using var db = temp.Open();
        var store = new SqliteHabitStore(db);
        var reading = Habit.Create("Lesen", "📚", HabitFrequency.Daily, 7, 1, Now).Value;
        var running = Habit.Create("Laufen", null, HabitFrequency.Weekly, 3, 0, Now).Value;

        await store.SaveAsync(reading);
        await store.SaveAsync(running);
        (await store.GetHabitsAsync()).Should().Equal(running, reading);
        (await store.FindAsync(reading.Id)).Should().Be(reading, "Emoji, Ziel und Zeitpunkt bleiben erhalten");

        var archived = reading with { ArchivedUtc = Now };
        await store.SaveAsync(archived);
        (await store.FindAsync(reading.Id)).Should().Be(archived);

        await store.SetCheckedAsync(running.Id, Today, true);
        (await store.DeleteAsync(running.Id)).Should().BeTrue();
        (await store.DeleteAsync(running.Id)).Should().BeFalse();
        (await store.GetChecksAsync(Today.AddDays(-30))).Should().BeEmpty("der Verlauf geht mit");
        (await store.GetHabitsAsync()).Should().Equal(archived);
    }

    [Fact]
    public async Task Checking_twice_keeps_one_check_and_unchecking_removes_it()
    {
        await using var temp = new TempDatabase();
        await using var db = temp.Open();
        var store = new SqliteHabitStore(db);

        await store.SetCheckedAsync("h1", Today, true);
        await store.SetCheckedAsync("h1", Today, true);
        await store.SetCheckedAsync("h1", Today.AddDays(-1), true);
        await store.SetCheckedAsync("h2", Today.AddDays(-10), true);

        (await store.GetChecksAsync(Today.AddDays(-5))).Should().BeEquivalentTo([new HabitCheck("h1", Today), new HabitCheck("h1", Today.AddDays(-1))]);

        await store.SetCheckedAsync("h1", Today, false);
        (await store.GetChecksAsync(Today.AddDays(-5))).Should().Equal(new HabitCheck("h1", Today.AddDays(-1)));
    }

    [Fact]
    public async Task Demo_mode_seeds_examples_only_into_an_empty_table()
    {
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(Now);
        clock.LocalTimeZone.Returns(TimeZoneInfo.Utc);
        await using var temp = new TempDatabase();
        await using var db = temp.Open();

        var habits = await new SqliteHabitStore(db, new HabitDemoSeed(clock)).GetHabitsAsync();

        habits.Should().HaveCount(3);
        var statuses = HabitTracker.Evaluate(habits, await new SqliteHabitStore(db).GetChecksAsync(Today.AddDays(-60)), Today);
        statuses.Should().Contain(s => s.Streak > 0);

        // Neuer Store (z. B. nach Neustart) legt nichts doppelt an.
        (await new SqliteHabitStore(db, new HabitDemoSeed(clock)).GetHabitsAsync()).Should().HaveCount(3);
    }
}
