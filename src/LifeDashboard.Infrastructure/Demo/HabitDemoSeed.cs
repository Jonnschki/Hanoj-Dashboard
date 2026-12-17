using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Habits;

namespace LifeDashboard.Infrastructure.Demo;

/// <summary>Beispiel-Gewohnheiten für den Demo-Modus: drei Gewohnheiten mit ein paar Wochen Verlauf.</summary>
public sealed class HabitDemoSeed(IClock clock)
{
    public (IReadOnlyList<Habit> Habits, IReadOnlyList<HabitCheck> Checks) Create()
    {
        var now = clock.UtcNow;
        var today = HabitTracker.Today(now, clock.LocalTimeZone);
        var created = now.AddDays(-35);
        var reading = Habit.Create("Lesen", "📚", HabitFrequency.Daily, 7, 0, created).Value;
        var running = Habit.Create("Laufen", "🏃", HabitFrequency.Weekly, 3, 1, created).Value;
        var water = Habit.Create("2 Liter Wasser", "💧", HabitFrequency.Daily, 7, 2, created).Value;

        var checks = new List<HabitCheck>();

        // Lesen: seit 9 Tagen jeden Tag (heute noch offen), davor lückenhaft.
        checks.AddRange(Enumerable.Range(1, 9).Select(i => new HabitCheck(reading.Id, today.AddDays(-i))));
        checks.AddRange(new[] { 11, 12, 14, 17, 18, 20 }.Select(i => new HabitCheck(reading.Id, today.AddDays(-i))));

        // Laufen: in den letzten Wochen je dreimal (Mo, Mi, Sa), diese Woche erst am Montag.
        var thisWeek = HabitTracker.WeekStart(today);
        for (var week = 1; week <= 4; week++)
        {
            var monday = thisWeek.AddDays(-7 * week);
            checks.AddRange(new[] { 0, 2, 5 }.Select(d => new HabitCheck(running.Id, monday.AddDays(d))));
        }

        if (thisWeek < today)
        {
            checks.Add(new HabitCheck(running.Id, thisWeek));
        }

        // Wasser: heute schon erledigt, gestern vergessen.
        checks.Add(new HabitCheck(water.Id, today));
        checks.AddRange(Enumerable.Range(2, 4).Select(i => new HabitCheck(water.Id, today.AddDays(-i))));

        return ([reading, running, water], checks);
    }
}
