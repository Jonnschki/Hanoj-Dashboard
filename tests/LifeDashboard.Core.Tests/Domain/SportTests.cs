using LifeDashboard.Core.Domain;
using LifeDashboard.Core.Sport;

namespace LifeDashboard.Core.Tests.Domain;

public sealed class HevyDescriptionParserTests
{
    [Fact]
    public void Reads_exercises_sets_warmups_and_footer()
    {
        const string text = """
            Push Day – gute Einheit

            Bench Press (Barbell)
            Set 1: 40 kg x 12 [Warm-up]
            W: 50 kg x 8
            Set 2: 80 kg x 8
            Set 3: 82,5 kg x 6 [Failure]

            Dips
            Set 1: 12 reps
            Set 2: 10 reps

            Plank
            Set 1: 1min 30s
            Set 2: 0:45

            Logged with Hevy https://hevy.com/workout/abc
            """;

        var workout = HevyDescriptionParser.Parse(text)!;

        workout.Exercises.Select(e => e.Name).Should().Equal("Bench Press (Barbell)", "Dips", "Plank");
        var bench = workout.Exercises[0];
        bench.Sets.Should().HaveCount(4);
        bench.Sets.Take(2).Should().OnlyContain(s => s.IsWarmup);
        bench.WorkingSets.Should().Be(2);
        bench.VolumeKg.Should().Be((80 * 8) + (82.5 * 6));
        bench.BestSet!.WeightKg.Should().Be(80, "80 kg × 8 ergibt ein höheres geschätztes 1RM als 82,5 kg × 6");
        workout.Exercises[1].Sets.Select(s => s.Reps).Should().Equal(12, 10);
        workout.Exercises[1].Sets.Should().OnlyContain(s => s.WeightKg == null);
        workout.Exercises[2].Sets.Select(s => s.Duration).Should().Equal(TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(45));
        workout.WorkingSets.Should().Be(2 + 2 + 2);
        workout.Reps.Should().Be(8 + 6 + 12 + 10);
    }

    [Fact]
    public void Understands_german_lines_and_pounds()
    {
        var workout = HevyDescriptionParser.Parse("Kniebeuge\nSatz 1: 100 kg × 5 Wdh.\n\nCurl\n1. 25 lbs x 10")!;

        workout.Exercises[0].Sets.Single().Should().Be(new SetLog(100, 5, null, false));
        workout.Exercises[1].Sets.Single().WeightKg.Should().Be(11.3);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Lockerer Lauf am Morgen, Beine schwer.")]
    [InlineData("Logged with Hevy")]
    public void Text_without_sets_gives_null(string? text) => HevyDescriptionParser.Parse(text).Should().BeNull();

    [Theory]
    [InlineData(100, 1, 100)]
    [InlineData(100, 10, 133.33)]
    public void Estimated_one_rep_max_uses_epley(double kg, int reps, double expected)
        => new SetLog(kg, reps, null, false).EstimatedOneRepMax.Should().BeApproximately(expected, 0.01);

    [Fact]
    public void No_one_rep_max_for_warmups_or_high_reps()
    {
        new SetLog(100, 5, null, true).EstimatedOneRepMax.Should().BeNull();
        new SetLog(40, 20, null, false).EstimatedOneRepMax.Should().BeNull();
    }
}

public sealed class SportAnalysisTests
{
    private static readonly TimeZoneInfo Vienna = TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna");

    // Mittwoch, 9.12.2026, 12:00 Wien
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 11, 0, 0, TimeSpan.Zero);

    private static SportActivity Act(string id, string type, DateTimeOffset start, double meters = 0, int minutes = 60, string? description = null) => new(
        id, ProviderKind.Strava, id, type, start, "Europe/Vienna", TimeSpan.FromMinutes(minutes), TimeSpan.FromMinutes(minutes), meters, null)
    {
        Description = description,
    };

    [Fact]
    public void Week_starts_monday_in_local_time()
    {
        SportAnalysis.WeekStart(Now, Vienna).Should().Be(new DateOnly(2026, 12, 7));
        // Sonntag 23:30 Wien ist UTC noch Sonntag 22:30 → gleiche Woche; Montag 00:30 Wien (UTC Sonntag 23:30) → neue Woche
        SportAnalysis.WeekStart(new DateTimeOffset(2026, 12, 6, 23, 30, 0, TimeSpan.Zero), Vienna).Should().Be(new DateOnly(2026, 12, 7));
    }

    [Fact]
    public void Streak_counts_consecutive_weeks_with_goal()
    {
        var list = new List<SportActivity>();
        // 3 abgeschlossene Wochen mit je 2 Einheiten, davor eine Woche mit 1, diese Woche 1
        for (var w = 1; w <= 3; w++)
        {
            list.Add(Act($"a{w}", "Run", Now.AddDays(-7 * w), 5000));
            list.Add(Act($"b{w}", "WeightTraining", Now.AddDays((-7 * w) + 1)));
        }

        list.Add(Act("old", "Run", Now.AddDays(-28), 5000));
        list.Add(Act("now", "Run", Now.AddHours(-2), 5000));

        var week = SportAnalysis.Week(list, Now, Vienna, goal: 2);

        week.Sessions.Should().Be(1);
        week.GoalMet.Should().BeFalse();
        week.StreakWeeks.Should().Be(3, "die laufende Woche zählt erst, wenn das Ziel erreicht ist");

        list.Add(Act("now2", "Ride", Now.AddHours(-1), 20000));
        SportAnalysis.Week(list, Now, Vienna, goal: 2).StreakWeeks.Should().Be(4);
    }

    [Fact]
    public void Endurance_sums_per_sport_with_pace_and_speed()
    {
        var list = new[]
        {
            Act("r1", "Run", Now.AddDays(-1), 10000, 50),
            Act("r2", "Run", Now.AddDays(-3), 5000, 25),
            Act("b1", "Ride", Now.AddDays(-2), 40000, 80),
            Act("k1", "WeightTraining", Now.AddDays(-2)),
            Act("old", "Run", Now.AddDays(-40), 10000, 50),
        };

        var summary = SportAnalysis.Endurance(list, Now.AddDays(-28));

        summary.Select(s => s.Label).Should().Equal("Laufen", "Rad");
        summary[0].DistanceKm.Should().Be(15);
        summary[0].Pace.Should().Be(TimeSpan.FromMinutes(5));
        summary[1].SpeedKmh.Should().Be(30);
        summary[1].Pace.Should().BeNull();
    }

    [Fact]
    public void Strength_volume_and_personal_records_come_from_hevy_sets()
    {
        var list = new[]
        {
            Act("k1", "WeightTraining", Now.AddDays(-14), description: "Bench Press\nSet 1: 80 kg x 8\nSet 2: 80 kg x 8"),
            Act("k2", "WeightTraining", Now.AddDays(-1), description: "Bench Press\nSet 1: 85 kg x 6\n\nSquat\nSet 1: 100 kg x 5"),
            Act("k3", "WeightTraining", Now.AddDays(-2), description: "Ohne Sätze"),
        };

        var volume = SportAnalysis.StrengthVolume(list, Now, Vienna, weeks: 3);
        volume.Select(v => v.Sessions).Should().Equal(1, 0, 2);
        volume[0].VolumeKg.Should().Be(1280);
        volume[2].VolumeKg.Should().Be((85 * 6) + 500);

        var records = SportAnalysis.PersonalRecords(list);
        records.Select(r => r.Exercise).Should().BeEquivalentTo(["Bench Press", "Squat"]);
        records.Single(r => r.Exercise == "Bench Press").Should().Match<PersonalRecord>(r => r.WeightKg == 85 && r.Reps == 6 && r.ActivityId == "k2");
    }

    [Fact]
    public void Digest_line_summarises_week_and_last_session()
    {
        var list = new[]
        {
            Act("r1", "Run", Now.AddDays(-8), 8000),
            Act("r0", "Run", Now.AddDays(-9), 8000),
            Act("k1", "WeightTraining", Now.AddDays(-1), description: "Bench Press\nSet 1: 80 kg x 10"),
        };

        SportAnalysis.DigestLine(list, Now, Vienna, goal: 2).Should().Be("Sport: 1/2 diese Woche · Serie 1 Wo. · zuletzt Krafttraining (800 kg) gestern");
        SportAnalysis.DigestLine([], Now, Vienna, goal: 2).Should().BeNull();
    }

    [Fact]
    public void Km_and_time_goals_count_only_this_week()
    {
        var list = new[]
        {
            Act("r1", "Run", Now.AddDays(-1), 10000, 50),
            Act("b1", "Ride", Now.AddHours(-3), 25000, 70),
            Act("old", "Run", Now.AddDays(-7), 30000, 150),
        };

        var targets = SportAnalysis.Targets(list, Now, Vienna, kmGoal: 50, minutesGoal: 240);

        targets.DistanceKm.Should().Be(35);
        targets.KmPercent.Should().Be(70);
        targets.MovingTime.Should().Be(TimeSpan.FromMinutes(120));
        targets.MinutesPercent.Should().Be(50);
        SportAnalysis.Targets(list, Now, Vienna, 0, 0).HasKmGoal.Should().BeFalse();
        SportAnalysis.DigestLine(list, Now, Vienna, goal: 3, kmGoal: 50, minutesGoal: 240)
            .Should().StartWith("Sport: 2/3 diese Woche · 35/50 km · 120/240 min");
    }

    [Fact]
    public void Distance_per_week_and_best_streak()
    {
        var list = new List<SportActivity>
        {
            Act("w0", "Run", Now.AddHours(-1), 5000, 30),
            Act("w2", "Ride", Now.AddDays(-14), 40000, 90),
        };
        for (var w = 5; w <= 8; w++)
        {
            list.Add(Act($"s{w}", "Run", Now.AddDays(-7 * w), 8000, 45)); // 4 Wochen in Folge, länger her
        }

        var weeks = SportAnalysis.Distance(list, Now, Vienna, weeks: 4);

        weeks.Select(w => w.DistanceKm).Should().Equal(0, 40, 0, 5);
        weeks[^1].WeekStart.Should().Be(new DateOnly(2026, 12, 7));
        SportAnalysis.BestStreakWeeks(list, Vienna, goal: 1).Should().Be(4);
        SportAnalysis.Week(list, Now, Vienna, goal: 1).StreakWeeks.Should().Be(1, "aktuelle Serie ist kürzer als die beste");
    }

    [Fact]
    public void Exercise_history_tracks_the_best_set_per_session()
    {
        var list = new[]
        {
            Act("k1", "WeightTraining", Now.AddDays(-21), description: "Bench Press\nSet 1: 80 kg x 8\n\nSquat\nSet 1: 100 kg x 5"),
            Act("k2", "WeightTraining", Now.AddDays(-14), description: "bench press\nSet 1: 82,5 kg x 8"),
            Act("k3", "WeightTraining", Now.AddDays(-7), description: "Bench Press\nW: 60 kg x 10\nSet 1: 85 kg x 6"),
            Act("r1", "Run", Now.AddDays(-3), 5000),
        };

        SportAnalysis.ExerciseNames(list).Should().Equal("Bench Press", "Squat");
        var history = SportAnalysis.ExerciseHistory(list, "Bench Press");

        history.Select(p => p.WeightKg).Should().Equal(80, 82.5, 85);
        history[0].EstimatedOneRepMax.Should().Be(101.3); // Epley: 80 × (1 + 8/30)
        history[^1].Reps.Should().Be(6);
        history.Select(p => p.StartUtc).Should().BeInAscendingOrder();
    }
}
