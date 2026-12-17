using System.Globalization;
using System.Text;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Domain;
using LifeDashboard.Core.Habits;
using LifeDashboard.Core.Sport;
using LifeDashboard.Core.Todos;
using LifeDashboard.Core.Weather;
using LifeDashboard.Infrastructure.Persistence;
using LifeDashboard.Web.Display;

namespace LifeDashboard.Web.Services;

/// <summary>Ein Tag der kommenden Woche mit seinen Terminen.</summary>
public sealed record ReviewDay(DateOnly Date, IReadOnlyList<EventItem> Events);

/// <summary>Inhalt des Wochenrückblicks.</summary>
public sealed record WeeklyReview(DateOnly WeekStart)
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-AT");

    public DateOnly WeekEnd => WeekStart.AddDays(6);

    /// <summary>"KW 50 · 7.–13. Dezember".</summary>
    public string Title => $"KW {ISOWeek.GetWeekOfYear(WeekStart.ToDateTime(TimeOnly.MinValue))} · {WeekStart.Day}.–{WeekEnd.ToString("d. MMMM", De)}";

    public WeekProgress? Sport { get; init; }

    public WeekTargets? Targets { get; init; }

    public int BestStreakWeeks { get; init; }

    /// <summary>Kilometer der Woche davor (für den Vergleich).</summary>
    public double PreviousKm { get; init; }

    public WeeklyVolume? Strength { get; init; }

    public WeeklyVolume? PreviousStrength { get; init; }

    /// <summary>In dieser Woche erreichte Bestwerte.</summary>
    public IReadOnlyList<PersonalRecord> NewRecords { get; init; } = [];

    public int TodosDone { get; init; }

    public int TodosOverdue { get; init; }

    public int TodosOpen { get; init; }

    /// <summary>Gewohnheiten der Rückblick-Woche mit Anzahl und Ziel (leer ohne Gewohnheiten).</summary>
    public IReadOnlyList<HabitWeekResult> Habits { get; init; } = [];

    /// <summary>"2 von 3 erreicht", null ohne Gewohnheiten.</summary>
    public string? HabitText => HabitTracker.WeekLine(Habits);

    /// <summary>Aufgaben mit Fälligkeit in der kommenden Woche.</summary>
    public IReadOnlyList<TodoItem> TodosNextWeek { get; init; } = [];

    /// <summary>Termine der kommenden Woche je Tag (nur Tage mit Terminen).</summary>
    public IReadOnlyList<ReviewDay> NextWeek { get; init; } = [];

    /// <summary>Wetter am Montag der kommenden Woche (falls in der Vorhersage).</summary>
    public string? WeatherLine { get; init; }

    public IReadOnlyList<MarketQuote> Quotes { get; init; } = [];

    public string MarketSource { get; init; } = string.Empty;

    /// <summary>Kurztext für den Push.</summary>
    public string PushText
    {
        get
        {
            var parts = new List<string>();
            if (Sport is not null)
            {
                var km = Targets is { DistanceKm: > 0 } t ? $", {t.DistanceKm.ToString("0", De)} km" : string.Empty;
                parts.Add($"Sport {Sport.Sessions}/{Sport.Goal}{km}");
            }

            parts.Add($"{TodosDone} Aufgaben erledigt" + (TodosOverdue > 0 ? $", {TodosOverdue} überfällig" : string.Empty));
            if (Habits.Count > 0)
            {
                parts.Add($"Gewohnheiten {Habits.Count(h => h.GoalMet)}/{Habits.Count}");
            }

            var events = NextWeek.Sum(d => d.Events.Count);
            parts.Add($"nächste Woche {events} {(events == 1 ? "Termin" : "Termine")}");
            if (NewRecords.Count > 0)
            {
                parts.Add($"{NewRecords.Count} neue Bestwerte");
            }

            return string.Join(" · ", parts);
        }
    }

    /// <summary>Text für die Sportzeile: "4/3 Einheiten ✓ · 35 km (+12) · Serie 5 Wo.".</summary>
    public string? SportText
    {
        get
        {
            if (Sport is null)
            {
                return null;
            }

            var sb = new StringBuilder($"{Sport.Sessions}/{Sport.Goal} Einheiten{(Sport.GoalMet ? " ✓" : string.Empty)}");
            if (Targets is { } t && (t.DistanceKm > 0 || t.HasKmGoal))
            {
                var diff = t.DistanceKm - PreviousKm;
                sb.Append(CultureInfo.InvariantCulture, $" · {t.DistanceKm.ToString("0.0", De)} km");
                if (t.HasKmGoal)
                {
                    sb.Append(CultureInfo.InvariantCulture, $" von {t.KmGoal}");
                }

                if (Math.Abs(diff) >= 0.1)
                {
                    sb.Append(CultureInfo.InvariantCulture, $" ({(diff > 0 ? "+" : "−")}{Math.Abs(diff).ToString("0.0", De)} zur Vorwoche)");
                }
            }

            if (Targets is { HasMinutesGoal: true } m)
            {
                sb.Append(CultureInfo.InvariantCulture, $" · {(int)m.MovingTime.TotalMinutes} von {m.MinutesGoal} min");
            }

            if (Sport.StreakWeeks > 0)
            {
                sb.Append(CultureInfo.InvariantCulture, $" · Serie {Sport.StreakWeeks} Wo.");
                if (BestStreakWeeks > Sport.StreakWeeks)
                {
                    sb.Append(CultureInfo.InvariantCulture, $" (beste {BestStreakWeeks})");
                }
            }

            return sb.ToString();
        }
    }

    /// <summary>"3 Krafttrainings · 12.400 kg (+8 %)" oder null ohne Krafttraining.</summary>
    public string? StrengthText
    {
        get
        {
            if (Strength is not { Sessions: > 0 } s)
            {
                return null;
            }

            var text = $"{s.Sessions} Krafttraining{(s.Sessions == 1 ? string.Empty : "s")} · {s.WorkingSets} Sätze · {s.VolumeKg.ToString("#,0", De)} kg";
            if (PreviousStrength is { VolumeKg: > 0 } p)
            {
                var change = (s.VolumeKg - p.VolumeKg) / p.VolumeKg * 100;
                text += $" ({(change >= 0 ? "+" : "−")}{Math.Abs(change).ToString("0", De)} % zur Vorwoche)";
            }

            return text;
        }
    }
}

/// <summary>Stellt den Wochenrückblick eines Kontos zusammen. Netzwerkfehler lassen den jeweiligen Teil weg.</summary>
public sealed class WeeklyReviewService(
    SyncCoordinator sync,
    IActivityProvider activities,
    SqliteTodoStore todos,
    SqliteHabitStore habits,
    IWeatherProvider weather,
    IMarketDataProvider markets,
    IClock clock,
    ILogger<WeeklyReviewService> logger)
{
    /// <summary>
    /// Welche Woche der Rückblick zeigt: ab Freitag die laufende, Montag bis Donnerstag die vergangene
    /// (wer ihn Montag früh liest, will die abgeschlossene Woche sehen).
    /// </summary>
    public static DateOnly ReviewWeek(DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        var current = SportAnalysis.WeekStart(nowUtc, zone);
        var day = TimeZoneInfo.ConvertTime(nowUtc, zone).DayOfWeek;
        return day is DayOfWeek.Friday or DayOfWeek.Saturday or DayOfWeek.Sunday ? current : current.AddDays(-7);
    }

    public async Task<WeeklyReview> BuildAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var zone = clock.LocalTimeZone;
        var week = ReviewWeek(now, zone);
        var weekEndUtc = ToUtc(week.AddDays(7), zone);
        var reference = weekEndUtc.AddSeconds(-1) < now ? weekEndUtc.AddSeconds(-1) : now; // Stand am Ende der Rückblick-Woche
        var settings = await sync.GetUserSettingsAsync(ct);
        var review = new WeeklyReview(week);

        // Sport
        try
        {
            var result = await activities.GetActivitiesAsync(now.AddDays(-365), ct);
            if (result is { IsSuccess: true, Value.Count: > 0 })
            {
                var all = result.Value.Where(a => a.StartUtc < weekEndUtc).ToList();
                var volume = SportAnalysis.StrengthVolume(all, reference, zone, weeks: 2);
                var distance = SportAnalysis.Distance(all, reference, zone, weeks: 2);
                var weekStartUtc = ToUtc(week, zone);
                var recordsBefore = SportAnalysis.PersonalRecords(all.Where(a => a.StartUtc < weekStartUtc))
                    .ToDictionary(r => r.Exercise, StringComparer.OrdinalIgnoreCase);
                review = review with
                {
                    Sport = SportAnalysis.Week(all, reference, zone, settings.SportWeeklyGoal),
                    Targets = SportAnalysis.Targets(all, reference, zone, settings.SportWeeklyKmGoal, settings.SportWeeklyMinutesGoal),
                    BestStreakWeeks = SportAnalysis.BestStreakWeeks(all, zone, settings.SportWeeklyGoal),
                    PreviousKm = distance[0].DistanceKm,
                    Strength = volume[^1],
                    PreviousStrength = volume[0],
                    NewRecords = [.. SportAnalysis.PersonalRecords(all)
                        .Where(r => r.AchievedUtc >= weekStartUtc && (!recordsBefore.TryGetValue(r.Exercise, out var old) || r.EstimatedOneRepMax > old.EstimatedOneRepMax + 0.01))],
                };
            }
        }
        catch (HttpRequestException ex)
        {
            logger.LogInformation("Wochenrückblick ohne Sport: {Error}", ex.HttpRequestError);
        }

        // Aufgaben
        var allTodos = await todos.GetAllAsync();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var nextWeek = week.AddDays(7);
        var agenda = TodoAgenda.From(allTodos, today, now);
        review = review with
        {
            TodosDone = allTodos.Count(t => t.DoneUtc is { } done && done >= ToUtc(week, zone) && done < weekEndUtc),
            TodosOverdue = agenda.Overdue.Count,
            TodosOpen = agenda.OpenCount,
            TodosNextWeek = [.. allTodos.Where(t => !t.IsDone && t.DueDate >= nextWeek && t.DueDate < nextWeek.AddDays(7)).OrderBy(t => t.DueDate).ThenBy(t => t.DueTime)],
        };

        // Gewohnheiten der Rückblick-Woche
        review = review with { Habits = HabitTracker.Week(await habits.GetHabitsAsync(), await habits.GetChecksAsync(week), week) };

        // Kommende Woche: Termine je Tag
        var events = await sync.GetEventsAsync(new DateRange(ToUtc(nextWeek, zone), ToUtc(nextWeek.AddDays(7), zone)), ct);
        review = review with
        {
            NextWeek = [.. events
                .GroupBy(e => e.Event.Schedule is AllDaySchedule a ? a.StartDate : DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(e.Event.Schedule.SortKeyUtc, zone).DateTime))
                .Where(g => g.Key >= nextWeek && g.Key < nextWeek.AddDays(7))
                .OrderBy(g => g.Key)
                .Select(g => new ReviewDay(g.Key, [.. g.Select(e => EventItem.From(e.Calendar, e.Event, includeDate: false))]))],
        };

        // Wetter am Montag
        if (settings.EffectiveWeatherPlace is { } place && (await weather.GetForecastAsync(place, ct)) is { IsSuccess: true } forecast
            && forecast.Value.Days.FirstOrDefault(d => d.Date == nextWeek) is { } monday)
        {
            var (text, symbol) = WeatherCodes.Describe(monday.Code);
            review = review with { WeatherLine = $"Montag in {place.Name}: {symbol} {text}, {WeatherAdvice.Degrees(monday.MinC)}/{WeatherAdvice.Degrees(monday.MaxC)}, Regen {monday.PrecipitationProbability} %" };
        }

        // Märkte
        var quotes = await markets.GetQuotesAsync(await sync.GetWatchlistAsync(ct), ct);
        return review with
        {
            Quotes = quotes.IsSuccess ? quotes.Value : [],
            MarketSource = quotes.IsSuccess ? markets.Name : "Kurse nicht verfügbar",
        };
    }

    private static DateTimeOffset ToUtc(DateOnly localDate, TimeZoneInfo zone)
        => new(TimeZoneInfo.ConvertTimeToUtc(localDate.ToDateTime(TimeOnly.MinValue), zone), TimeSpan.Zero);
}
