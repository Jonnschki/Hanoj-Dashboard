using LifeDashboard.Core.Digest;
using LifeDashboard.Core.Domain;

namespace LifeDashboard.Core.Tests.Domain;

public sealed class DigestSelectionTests
{
    private static NewsItem Item(string source, NewsCategory category)
        => new("Titel", null, new Uri("https://news.example/a"), source, NewsRegion.International, category, DateTimeOffset.UnixEpoch);

    [Theory]
    [InlineData("06:30, 12:00, 18:00", "06:30 12:00 18:00")]
    [InlineData("18:00;6:30 12.15", "06:30 12:15 18:00")]
    [InlineData("7, 07:00, 19", "07:00 19:00")]
    public void Digest_times_are_parsed_sorted_and_unique(string input, string expected)
    {
        var result = UserSettings.ParseDigestTimes(input);

        result.IsSuccess.Should().BeTrue();
        string.Join(' ', result.Value.Select(t => t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture))).Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("06:30, mittags")]
    [InlineData("25:00")]
    [InlineData("1,2,3,4,5,6,7,8,9")]
    public void Invalid_digest_times_are_reported(string input)
        => UserSettings.ParseDigestTimes(input).IsFailure.Should().BeTrue();

    [Fact]
    public void Without_extra_times_the_single_digest_time_applies()
    {
        new UserSettings { DigestTime = new TimeOnly(7, 0) }.EffectiveDigestTimes.Should().Equal(new TimeOnly(7, 0));
        new UserSettings { DigestTimes = [new(18, 0), new(6, 30)] }.EffectiveDigestTimes.Should().Equal(new TimeOnly(6, 30), new TimeOnly(18, 0));
    }

    [Fact]
    public void Empty_selection_includes_everything()
    {
        var settings = new UserSettings();

        settings.IncludesInDigest(Item("ORF", NewsCategory.Politics)).Should().BeTrue();
        settings.IncludesInDigest(Item("Bloomberg", NewsCategory.Economy)).Should().BeTrue();
    }

    [Fact]
    public void Selection_filters_by_source_and_topic()
    {
        var settings = new UserSettings { DigestSources = ["Bloomberg", "Financial Times"], DigestCategories = [NewsCategory.Economy] };

        settings.IncludesInDigest(Item("Bloomberg", NewsCategory.Economy)).Should().BeTrue();
        settings.IncludesInDigest(Item("Bloomberg", NewsCategory.World)).Should().BeFalse();
        settings.IncludesInDigest(Item("ORF", NewsCategory.Economy)).Should().BeFalse();
    }
}

public sealed class DigestScheduleTests
{
    private static readonly DateOnly Today = new(2026, 12, 7);
    private static readonly TimeOnly[] Times = [new(6, 30), new(12, 0), new(18, 0)];

    [Fact]
    public void Nothing_is_due_before_the_first_time()
        => DigestSchedule.DueSlot(Times, new TimeOnly(6, 29), DigestDayState.Empty(Today)).Should().BeNull();

    [Fact]
    public void A_time_is_due_once()
    {
        var state = DigestDayState.Empty(Today);
        var now = new TimeOnly(12, 1);

        DigestSchedule.DueSlot(Times, now, state).Should().Be(new TimeOnly(12, 0));
        state = state.MarkSent(Times, now, ["https://news.example/a"]);
        DigestSchedule.DueSlot(Times, now, state).Should().BeNull();
        state.SentLinks.Should().Equal("https://news.example/a");
    }

    [Fact]
    public void Long_missed_times_are_skipped()
        => DigestSchedule.DueSlot(Times, new TimeOnly(13, 0), DigestDayState.Empty(Today)).Should().BeNull();

    [Fact]
    public void Several_due_times_give_one_digest()
    {
        TimeOnly[] close = [new(6, 30), new(6, 45)];
        var state = DigestDayState.Empty(Today);
        var now = new TimeOnly(6, 50);

        DigestSchedule.DueSlot(close, now, state).Should().Be(new TimeOnly(6, 45));
        DigestSchedule.DueSlot(close, now, state.MarkSent(close, now, [])).Should().BeNull();
    }

    [Fact]
    public void Yesterdays_state_does_not_count_today()
    {
        var yesterday = DigestDayState.Empty(Today.AddDays(-1)).MarkSent(Times, new TimeOnly(12, 1), ["https://news.example/a"]);

        var today = yesterday.For(Today);

        today.SentSlots.Should().BeEmpty();
        today.SentLinks.Should().BeEmpty();
        DigestSchedule.DueSlot(Times, new TimeOnly(12, 1), today).Should().Be(new TimeOnly(12, 0));
    }
}
