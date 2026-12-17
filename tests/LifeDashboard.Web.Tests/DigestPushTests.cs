using System.Net;
using System.Text.Json;
using LifeDashboard.Web.Services;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Domain;
using LifeDashboard.Web.Mail;
using LifeDashboard.Web.Push;
using LifeDashboard.Web.Users;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace LifeDashboard.Web.Tests;

public sealed class DigestPushTests : IDisposable
{
    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;

        public TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class FakeNews(IReadOnlyList<NewsItem> items) : INewsProvider
    {
        public IReadOnlyList<NewsFeed> Feeds => [];

        public Task<NewsSnapshot> GetLatestAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new NewsSnapshot(items, [], DateTimeOffset.UtcNow));
    }

    private sealed class PushRecorder : HttpMessageHandler
    {
        public List<byte[]> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(await request.Content!.ReadAsByteArrayAsync(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.Created);
        }
    }

    // Ein Zeitpunkt weit weg von der echten Uhrzeit, damit der laufende Hintergrunddienst (echte Uhr) nicht dazwischenfunkt.
    private static readonly DateTimeOffset Now = new(DateTimeOffset.UtcNow.Date.AddDays(1).AddHours(DateTimeOffset.UtcNow.Hour + 12 > 23 ? DateTimeOffset.UtcNow.Hour - 12 : DateTimeOffset.UtcNow.Hour + 12), TimeSpan.Zero);

    private static readonly TimeOnly Slot = TimeOnly.FromDateTime(Now.UtcDateTime);

    private readonly PushRecorder pushes = new();
    private readonly RecordingMailTransport mails = new();
    private readonly DashboardFactory factory;

    public DigestPushTests()
    {
        var items = new List<NewsItem>
        {
            Item("Fed senkt Zinsen", "Bloomberg", NewsCategory.Economy, minutesAgo: 5),
            Item("Ölpreis steigt", "Bloomberg", NewsCategory.Economy, minutesAgo: 10),
            Item("Regierung stellt Budget vor", "ORF", NewsCategory.Politics, minutesAgo: 1),
        };
        factory = new DashboardFactory
        {
            TestServices = services =>
            {
                services.RemoveAll<INewsProvider>();
                services.AddSingleton<INewsProvider>(new FakeNews(items));
                services.AddHttpClient<WebPushSender>().ConfigurePrimaryHttpMessageHandler(() => pushes);
                services.Replace(ServiceDescriptor.Singleton<IMailTransport>(mails));
                MailTests.UseBotMailbox(services);
            },
        };
    }

    public void Dispose()
    {
        factory.Dispose();
        pushes.Dispose();
    }

    private static NewsItem Item(string title, string source, NewsCategory category, int minutesAgo) => new(
        title, null, new Uri($"https://news.example/{Uri.EscapeDataString(title)}"), source, NewsRegion.International, category, DateTimeOffset.UtcNow.AddMinutes(-minutesAgo));

    private async Task<(DigestPushService Service, FixedClock Clock, FakeBrowser Phone)> ArrangeAsync(Func<UserSettings, UserSettings> configure)
    {
        _ = factory.Services; // Server starten
        var sync = factory.UserServices().GetRequiredService<SyncCoordinator>();
        await sync.SaveUserSettingsAsync(configure(await sync.GetUserSettingsAsync()));
        var phone = new FakeBrowser();
        await factory.UserServices().GetRequiredService<PushSubscriptionStore>().AddAsync(phone.Subscription("https://web.push.apple.com/phone"));
        var clock = new FixedClock(Now.AddMinutes(1));
        return (new DigestPushService(factory.Services.GetRequiredService<UserDirectory>(), clock, NullLogger<DigestPushService>.Instance), clock, phone);
    }

    private static JsonElement Payload(FakeBrowser phone, byte[] body) => JsonDocument.Parse(phone.Decrypt(body)).RootElement;

    [Fact]
    public async Task Sends_selected_headlines_once_per_slot()
    {
        var (service, _, phone) = await ArrangeAsync(s => s with { DigestTimes = [Slot], DigestSources = ["Bloomberg"], DigestHeadlineCount = 1 });
        using var _ = phone;

        (await service.RunOnceAsync(CancellationToken.None)).Should().Be(Slot);
        (await service.RunOnceAsync(CancellationToken.None)).Should().BeNull("derselbe Zeitpunkt kommt nur einmal");

        var push = Payload(phone, pushes.Bodies.Should().ContainSingle().Subject);
        push.GetProperty("title").GetString().Should().Be($"Digest · {Slot:HH:mm}");
        push.GetProperty("url").GetString().Should().Be("/digest");
        var body = push.GetProperty("body").GetString();
        body.Should().Contain("Fed senkt Zinsen (Bloomberg)").And.NotContain("Ölpreis", "nur eine Schlagzeile gewünscht").And.NotContain("ORF");
        body.Should().Contain("Sport: ", "Demo-Aktivitäten ergeben eine Sportzeile");
    }

    [Fact]
    public async Task Later_digest_brings_only_new_headlines()
    {
        var later = Slot.AddMinutes(30);
        var (service, clock, phone) = await ArrangeAsync(s => s with { DigestTimes = [Slot, later], DigestSources = ["Bloomberg"], DigestHeadlineCount = 1 });
        using var _ = phone;

        await service.RunOnceAsync(CancellationToken.None);
        clock.UtcNow = Now.AddMinutes(31);
        (await service.RunOnceAsync(CancellationToken.None)).Should().Be(later);

        pushes.Bodies.Should().HaveCount(2);
        Payload(phone, pushes.Bodies[1]).GetProperty("body").GetString().Should().Contain("Ölpreis steigt").And.NotContain("Fed senkt Zinsen");
    }

    [Fact]
    public async Task Digest_goes_by_mail_to_the_account_address()
    {
        var (service, _, phone) = await ArrangeAsync(s => s with { DigestTimes = [Slot], DigestPushEnabled = false, DigestMailEnabled = true, DigestSources = ["Bloomberg"], DigestHeadlineCount = 1 });
        using var _ = phone;

        (await service.RunOnceAsync(CancellationToken.None)).Should().Be(Slot);

        pushes.Bodies.Should().BeEmpty("Push ist aus");
        var mail = mails.Sent.Should().ContainSingle().Subject;
        mail.To.Should().Be(DashboardFactory.AdminEmail);
        mail.Subject.Should().Be($"Digest · {Slot:HH:mm}");
        mail.TextBody.Should().Contain("Fed senkt Zinsen (Bloomberg)");
        mail.HtmlBody.Should().Contain("Fed senkt Zinsen");
    }

    [Fact]
    public async Task Nothing_is_sent_when_push_is_off_or_slot_is_long_past()
    {
        var (service, clock, phone) = await ArrangeAsync(s => s with { DigestTimes = [Slot], DigestPushEnabled = false });
        using var _ = phone;
        (await service.RunOnceAsync(CancellationToken.None)).Should().BeNull();

        var sync = factory.UserServices().GetRequiredService<SyncCoordinator>();
        await sync.SaveUserSettingsAsync((await sync.GetUserSettingsAsync()) with { DigestPushEnabled = true });
        clock.UtcNow = Now.AddHours(2);
        (await service.RunOnceAsync(CancellationToken.None)).Should().BeNull("verpasste Zeitpunkte werden nicht Stunden später nachgeholt");

        pushes.Bodies.Should().BeEmpty();
    }

    [Fact]
    public async Task Due_todo_reminds_once_by_push_and_shows_in_the_digest()
    {
        var (service, clock, phone) = await ArrangeAsync(s => s with { DigestTimes = [Slot], DigestMailEnabled = true, DigestSources = ["Bloomberg"], DigestHeadlineCount = 1 });
        using var _ = phone;
        var store = factory.UserServices().GetRequiredService<LifeDashboard.Infrastructure.Persistence.SqliteTodoStore>();
        var realToday = DateOnly.FromDateTime(DateTime.Now); // Digest nutzt die echte Uhr des Benutzer-Containers
        var call = LifeDashboard.Core.Todos.TodoItem.Create("Steuerberater anrufen", DateOnly.FromDateTime(Now.UtcDateTime), Slot, Now.AddDays(-1)).Value;
        var old = LifeDashboard.Core.Todos.TodoItem.Create("Reifen wechseln", realToday.AddDays(-2), null, Now.AddDays(-3)).Value;
        var dentist = LifeDashboard.Core.Todos.TodoItem.Create("Zahnarzt", realToday, null, Now.AddDays(-1)).Value;
        var later = LifeDashboard.Core.Todos.TodoItem.Create("Urlaub buchen", realToday.AddDays(5), null, Now.AddDays(-1)).Value;
        foreach (var todo in new[] { call, old, dentist, later })
        {
            await store.SaveAsync(todo);
        }

        var reminders = new TodoReminderService(factory.Services.GetRequiredService<UserDirectory>(), clock, NullLogger<TodoReminderService>.Instance);
        (await reminders.RunOnceAsync(CancellationToken.None)).Should().Be(1);
        (await reminders.RunOnceAsync(CancellationToken.None)).Should().Be(0, "jede Aufgabe erinnert nur einmal");
        var reminder = Payload(phone, pushes.Bodies.Should().ContainSingle().Subject);
        reminder.GetProperty("title").GetString().Should().Be("Aufgabe fällig");
        reminder.GetProperty("body").GetString().Should().Be("Steuerberater anrufen");
        reminder.GetProperty("url").GetString().Should().Be("/aufgaben");

        (await service.RunOnceAsync(CancellationToken.None)).Should().Be(Slot);
        Payload(phone, pushes.Bodies[1]).GetProperty("body").GetString()
            .Should().Contain("Aufgaben: 2 fällig (1 überfällig) · Reifen wechseln, Zahnarzt").And.NotContain("Urlaub")
            .And.Contain("Gewohnheiten: ", "die Demo-Gewohnheit „Lesen“ ist heute noch offen");
        var mail = mails.Sent.Should().ContainSingle().Subject;
        mail.TextBody.Should().Contain("GEWOHNHEITEN (HEUTE OFFEN)").And.Contain("( ) 📚 Lesen");
        mail.TextBody.Should().Contain("AUFGABEN").And.Contain("[ ] Reifen wechseln (seit 2 Tagen)").And.Contain("[ ] Zahnarzt (Heute)").And.NotContain("Urlaub").And.NotContain("Steuerberater", "erst morgen fällig");

        await store.SetDoneAsync(old.Id, true, Now);
        (await factory.UserServices().GetRequiredService<DigestService>().BuildAsync()).Todos.Select(t => t.Title).Should().Equal("Zahnarzt");
    }

    [Fact]
    public async Task Weather_works_without_a_chosen_place_and_can_be_hidden()
    {
        var (service, clock, phone) = await ArrangeAsync(s => s with { DigestTimes = [Slot], DigestSources = ["Bloomberg"], DigestHeadlineCount = 1 });
        using var _ = phone;

        (await service.RunOnceAsync(CancellationToken.None)).Should().Be(Slot);
        Payload(phone, pushes.Bodies.Should().ContainSingle().Subject).GetProperty("body").GetString().Should().Contain("Wetter Wien", "ohne eigene Wahl gilt Wien");

        var sync = factory.UserServices().GetRequiredService<SyncCoordinator>();
        await sync.SaveUserSettingsAsync((await sync.GetUserSettingsAsync()) with { WeatherHidden = true, DigestTimes = [Slot, Slot.AddMinutes(30)] });
        clock.UtcNow = Now.AddMinutes(30);
        (await service.RunOnceAsync(CancellationToken.None)).Should().Be(Slot.AddMinutes(30));
        Payload(phone, pushes.Bodies[^1]).GetProperty("body").GetString().Should().NotContain("Wetter");
    }

    [Fact]
    public async Task No_automatic_digest_when_no_time_is_chosen()
    {
        var (service, _, phone) = await ArrangeAsync(s => s with { DigestTimes = [Slot], DigestOff = true });
        using var _ = phone;

        (await service.RunOnceAsync(CancellationToken.None)).Should().BeNull();
        pushes.Bodies.Should().BeEmpty();
    }

    [Fact]
    public async Task Digest_brings_the_weather_for_the_chosen_place()
    {
        var (service, _, phone) = await ArrangeAsync(s => s with { DigestTimes = [Slot], DigestSources = ["Bloomberg"], DigestHeadlineCount = 1, WeatherPlace = new LifeDashboard.Core.Weather.WeatherPlace("Wien", 48.21, 16.37) });
        using var _ = phone;

        (await service.RunOnceAsync(CancellationToken.None)).Should().Be(Slot);

        Payload(phone, pushes.Bodies.Should().ContainSingle().Subject).GetProperty("body").GetString().Should().Contain("Wetter Wien: ☁️ 4°");
        var html = Html(await (await factory.SignedInClientAsync()).GetStringAsync("/einstellungen"));
        html.Should().Contain("Wetter").And.Contain("Wien");
    }

    private static string Html(string body) => WebUtility.HtmlDecode(body);

    [Theory]
    [InlineData(2026, 12, 13, "2026-12-07")] // Sonntag → laufende Woche
    [InlineData(2026, 12, 11, "2026-12-07")] // Freitag → laufende Woche
    [InlineData(2026, 12, 14, "2026-12-07")] // Montag → vergangene Woche
    [InlineData(2026, 12, 17, "2026-12-07")] // Donnerstag → vergangene Woche
    public void Weekly_review_covers_the_running_week_from_friday(int year, int month, int day, string expected)
        => WeeklyReviewService.ReviewWeek(new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc)
            .Should().Be(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void Weekly_review_is_due_on_its_day_for_two_hours()
    {
        var sunday18 = new DateTimeOffset(2026, 12, 13, 18, 0, 0, TimeSpan.Zero);
        WeeklyReviewScheduler.IsDue(sunday18, DayOfWeek.Sunday, new TimeOnly(18, 0)).Should().BeTrue();
        WeeklyReviewScheduler.IsDue(sunday18.AddMinutes(-1), DayOfWeek.Sunday, new TimeOnly(18, 0)).Should().BeFalse();
        WeeklyReviewScheduler.IsDue(sunday18.AddHours(2), DayOfWeek.Sunday, new TimeOnly(18, 0)).Should().BeFalse();
        WeeklyReviewScheduler.IsDue(sunday18.AddDays(1), DayOfWeek.Sunday, new TimeOnly(18, 0)).Should().BeFalse();
    }

    [Fact]
    public async Task Weekly_review_goes_out_once_per_week_by_mail_and_push()
    {
        var (_, clock, phone) = await ArrangeAsync(s => s with { WeeklyReviewEnabled = true, WeeklyReviewDay = Now.DayOfWeek, WeeklyReviewTime = Slot.AddMinutes(-1) });
        using var _ = phone;

        // Benutzer-Container nutzt die echte Uhr: Aufgabe in der echten Rückblick-Woche erledigen.
        var store = factory.UserServices().GetRequiredService<LifeDashboard.Infrastructure.Persistence.SqliteTodoStore>();
        var week = WeeklyReviewService.ReviewWeek(DateTimeOffset.UtcNow, TimeZoneInfo.Local);
        var doneAt = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(week.ToDateTime(new TimeOnly(10, 0)), TimeZoneInfo.Local), TimeSpan.Zero);
        var todo = LifeDashboard.Core.Todos.TodoItem.Create("Steuer erledigen", week, null, doneAt.AddDays(-1)).Value with { DoneUtc = doneAt };
        await store.SaveAsync(todo);
        var nextWeekTodo = LifeDashboard.Core.Todos.TodoItem.Create("Reifen wechseln", week.AddDays(9), null, doneAt).Value;
        await store.SaveAsync(nextWeekTodo);

        var scheduler = new WeeklyReviewScheduler(factory.Services.GetRequiredService<UserDirectory>(), clock, NullLogger<WeeklyReviewScheduler>.Instance);
        (await scheduler.RunOnceAsync(CancellationToken.None)).Should().Be(1);
        (await scheduler.RunOnceAsync(CancellationToken.None)).Should().Be(0, "einmal pro Woche");

        var mail = mails.Sent.Should().ContainSingle().Subject;
        mail.To.Should().Be(DashboardFactory.AdminEmail);
        mail.Subject.Should().StartWith("Wochenrückblick KW ");
        mail.TextBody.Should().Contain("SPORT").And.Contain("AUFGABEN").And.Contain("1 erledigt").And.Contain("☐ Reifen wechseln").And.Contain("GEWOHNHEITEN").And.Contain("NÄCHSTE WOCHE");
        var push = Payload(phone, pushes.Bodies.Should().ContainSingle().Subject);
        push.GetProperty("url").GetString().Should().Be("/rueckblick");
        push.GetProperty("body").GetString().Should().Contain("1 Aufgaben erledigt");

        var off = new WeeklyReviewScheduler(factory.Services.GetRequiredService<UserDirectory>(), new FixedClock(Now.AddDays(1)), NullLogger<WeeklyReviewScheduler>.Instance);
        (await off.RunOnceAsync(CancellationToken.None)).Should().Be(0, "anderer Tag");
    }
}
