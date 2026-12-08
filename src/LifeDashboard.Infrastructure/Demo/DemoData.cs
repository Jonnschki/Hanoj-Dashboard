using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Common;
using LifeDashboard.Core.Domain;
using LifeDashboard.Core.InMemory;

namespace LifeDashboard.Infrastructure.Demo;

/// <summary>
/// Beispieldaten für den Demo-Modus (App:UseDemoData = true): zwei Konten, vier Kalender, ein Chef-Kalender (read-only).
/// Damit lässt sich die SyncEngine in der App ohne echte Konten ausprobieren.
/// </summary>
public static class DemoData
{
    /// <summary>Anzahl der Provider aus <see cref="CreateCalendarProviders"/>.</summary>
    public const int ProviderCount = 2;

    public static IReadOnlyList<ICalendarProvider> CreateCalendarProviders(IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var work = new InMemoryCalendarProvider(new CalendarAccount("demo-ms", ProviderKind.Microsoft, "Arbeit (Demo)", "jonah@firma.example"), clock);
        var personal = new InMemoryCalendarProvider(new CalendarAccount("demo-g", ProviderKind.Google, "Privat (Demo)", "jonah@gmail.example"), clock);

        var workCal = work.AddCalendar("calendar", "Outlook – Arbeit", CalendarOwnership.Own, CalendarCategory.Work);
        var bossCal = work.AddCalendar("boss", "Chef (geteilt)", CalendarOwnership.SharedReadOnly, CalendarCategory.Work);
        var privateCal = personal.AddCalendar("primary", "Google – Privat", CalendarOwnership.Own, CalendarCategory.Private);
        personal.AddCalendar("sport", "Google – Sport", CalendarOwnership.Own, CalendarCategory.Private);

        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        work.Seed(workCal, Timed("Team-Standup", today, 8, 0, 15));
        work.Seed(workCal, Timed("Projekt-Review", today.AddDays(1), 13, 0, 60));
        work.Seed(bossCal, Timed("Vorstandsrunde", today, 10, 0, 90));
        personal.Seed(privateCal, Timed("Zahnarzt", today.AddDays(2), 16, 30, 45));
        personal.Seed(privateCal, new CalendarEvent(string.Empty, string.Empty, "Urlaub", null, "Kärnten", new AllDaySchedule(today.AddDays(10), today.AddDays(14)), EventVisibility.Normal, ShowAs.OutOfOffice, clock.UtcNow));

        return [work, personal];
    }

    private static CalendarEvent Timed(string title, DateOnly day, int hour, int minute, int durationMinutes)
    {
        var start = new DateTimeOffset(day.ToDateTime(new TimeOnly(hour, minute)), TimeSpan.Zero);
        return new CalendarEvent(string.Empty, string.Empty, title, "Demo-Termin", null, new TimedSchedule(start, start.AddMinutes(durationMinutes), "Europe/Vienna"), EventVisibility.Normal, ShowAs.Busy, start);
    }
}

/// <summary>Hält die Demo-Provider als Singleton zusammen (gleiche Instanzen für alle Abfragen).</summary>
public sealed record DemoCalendarSet(IReadOnlyList<ICalendarProvider> Providers);

/// <summary>Demo-Aktivitäten statt Strava.</summary>
public sealed class DemoActivityProvider(IClock clock) : IActivityProvider
{
    public ProviderKind Kind => ProviderKind.Strava;

    public Task<Result<IReadOnlyList<SportActivity>>> GetActivitiesAsync(DateTimeOffset afterUtc, CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var list = new List<SportActivity>
        {
            new("1001", ProviderKind.Strava, "Morgenlauf", "Run", now.AddDays(-1).AddHours(-3), "Europe/Vienna", TimeSpan.FromMinutes(46), TimeSpan.FromMinutes(44), 8400, "https://www.strava.com/activities/1001")
            {
                AverageHeartRate = 152,
                ElevationGainMeters = 64,
            },
            new("1002", ProviderKind.Strava, "Feierabendrunde", "Ride", now.AddDays(-3), "Europe/Vienna", TimeSpan.FromMinutes(95), TimeSpan.FromMinutes(88), 41200, "https://www.strava.com/activities/1002")
            {
                ElevationGainMeters = 380,
            },
        };

        // Fünf Wochen Krafttraining aus Hevy (Push/Pull im Wechsel, Gewichte steigen leicht) plus ein Lauf pro Woche.
        for (var week = 0; week < 5; week++)
        {
            var push = week % 2 == 0;
            var kg = 70 + ((4 - week) * 2.5);
            var start = now.AddDays(-2 - (7 * week)).AddHours(-1);
            list.Add(new SportActivity($"20{week}", ProviderKind.Strava, push ? "Push Day" : "Pull Day", "WeightTraining", start, "Europe/Vienna",
                TimeSpan.FromMinutes(62), TimeSpan.FromMinutes(58), 0, $"https://www.strava.com/activities/20{week}")
            {
                Description = push
                    ? $"Bench Press (Barbell)\nSet 1: 40 kg x 12 [Warm-up]\nW: 50 kg x 8\nSet 2: {kg:0.#} kg x 8\nSet 3: {kg:0.#} kg x 7\n\nOverhead Press (Barbell)\nSet 1: 40 kg x 8\nSet 2: 40 kg x 8\n\nDips\nSet 1: 12 reps\nSet 2: 10 reps\n\nLogged with Hevy"
                    : $"Deadlift (Barbell)\nSet 1: {kg + 40:0.#} kg x 5\nSet 2: {kg + 40:0.#} kg x 5\n\nPull Up\nSet 1: 10 reps\nSet 2: 8 reps\n\nPlank\nSet 1: 1min 30s\n\nLogged with Hevy",
                AverageHeartRate = 118,
            });
            if (week > 0)
            {
                list.Add(new SportActivity($"30{week}", ProviderKind.Strava, "Lauf", "Run", now.AddDays(-4 - (7 * week)), "Europe/Vienna",
                    TimeSpan.FromMinutes(52), TimeSpan.FromMinutes(50), 9200 + (week * 300), $"https://www.strava.com/activities/30{week}"));
            }
        }

        return Task.FromResult(Result.Success<IReadOnlyList<SportActivity>>(list.Where(a => a.StartUtc >= afterUtc).OrderByDescending(a => a.StartUtc).ToList()));
    }
}
