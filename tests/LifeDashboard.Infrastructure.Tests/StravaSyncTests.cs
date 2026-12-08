using System.Net;
using LifeDashboard.Core.Domain;
using LifeDashboard.Core.InMemory;
using LifeDashboard.Infrastructure.Auth;
using LifeDashboard.Infrastructure.Persistence;
using LifeDashboard.Infrastructure.Strava;
using Microsoft.Extensions.Logging.Abstractions;

namespace LifeDashboard.Infrastructure.Tests;

public sealed class StravaSyncTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private readonly TempDatabase temp = new();
    private SqliteDatabase db = null!;
    private SqliteActivityStore store = null!;
    private readonly FixedClock clock = new(Now);

    public Task InitializeAsync()
    {
        db = temp.Open();
        store = new SqliteActivityStore(db);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await db.DisposeAsync();
        await temp.DisposeAsync();
    }

    private static string Summary(long id, string type, DateTimeOffset start, string name = "Einheit")
        => $$"""{"id":{{id}},"name":"{{name}}","sport_type":"{{type}}","start_date":"{{start:yyyy-MM-ddTHH:mm:ssZ}}","timezone":"(GMT+01:00) Europe/Vienna","elapsed_time":3600,"moving_time":3500,"distance":{{(type == "Run" ? 10000 : 0)}}}""";

    private static string Detail(long id, string description)
        => $$"""{"id":{{id}},"name":"Push Day","sport_type":"WeightTraining","start_date":"2026-12-08T12:00:00Z","timezone":"(GMT+01:00) Europe/Vienna","elapsed_time":3600,"moving_time":3500,"distance":0,"description":{{System.Text.Json.JsonSerializer.Serialize(description)}},"average_heartrate":120.5}""";

    private StravaActivitySync Sync(RoutingHandler handler, bool connected = true) => new(
        new StravaActivityProvider(new HttpClient(handler) { BaseAddress = new Uri("https://www.strava.com/api/v3/") }, new FakeTokens(kind: ProviderKind.Strava)),
        () => Task.FromResult(connected),
        store,
        clock,
        NullLogger<StravaActivitySync>.Instance);

    [Fact]
    public async Task First_sync_stores_a_year_and_loads_hevy_details_for_strength_only()
    {
        var handler = new RoutingHandler()
            .On("athlete/activities", HttpStatusCode.OK, $"[{Summary(1, "Run", Now.AddDays(-2))},{Summary(2, "WeightTraining", Now.AddDays(-1), "Push Day")}]")
            .On("activities/2", HttpStatusCode.OK, Detail(2, "Bench Press\nSet 1: 80 kg x 8"));

        var result = await Sync(handler).SyncAsync();

        result.Value.Should().Be(new StravaSyncResult(Activities: 2, DetailsLoaded: 1, DetailsPending: 0));
        handler.Requests[0].RequestUri!.Query.Should().Contain($"after={(Now - StravaActivitySync.InitialHistory).ToUnixTimeSeconds()}");
        handler.Requests.Should().NotContain(r => r.RequestUri!.AbsolutePath.EndsWith("activities/1", StringComparison.Ordinal), "Läufe brauchen keine Details");

        var stored = await store.GetSinceAsync(DateTimeOffset.UnixEpoch);
        stored.Should().HaveCount(2);
        stored.Single(a => a.Id == "2").Description.Should().Contain("Bench Press");
        stored.Single(a => a.Id == "2").AverageHeartRate.Should().Be(120.5);
        (await store.GetLastSyncAsync()).Should().Be(Now);
    }

    [Fact]
    public async Task Later_sync_keeps_descriptions_and_removes_activities_deleted_in_strava()
    {
        var first = new RoutingHandler()
            .On("athlete/activities", HttpStatusCode.OK, $"[{Summary(1, "Run", Now.AddDays(-2))},{Summary(2, "WeightTraining", Now.AddDays(-1), "Push Day")}]")
            .On("activities/2", HttpStatusCode.OK, Detail(2, "Bench Press\nSet 1: 80 kg x 8"));
        await Sync(first).SyncAsync();

        // Lauf 1 in Strava gelöscht, Krafttraining unverändert, neuer Lauf 3.
        var second = new RoutingHandler()
            .On("athlete/activities", HttpStatusCode.OK, $"[{Summary(2, "WeightTraining", Now.AddDays(-1), "Push Day")},{Summary(3, "Run", Now.AddHours(-1))}]");
        var result = await Sync(second).SyncAsync();

        result.Value.DetailsLoaded.Should().Be(0, "die Beschreibung ist schon da");
        second.Requests[0].RequestUri!.Query.Should().Contain($"after={(Now.AddDays(-1) - StravaActivitySync.Overlap).ToUnixTimeSeconds()}");
        var stored = await store.GetSinceAsync(DateTimeOffset.UnixEpoch);
        stored.Select(a => a.Id).Should().BeEquivalentTo(["2", "3"]);
        stored.Single(a => a.Id == "2").Description.Should().Contain("Bench Press");
    }

    [Fact]
    public async Task Details_stop_at_an_error_and_continue_next_time()
    {
        var handler = new RoutingHandler()
            .On("athlete/activities", HttpStatusCode.OK, $"[{Summary(2, "WeightTraining", Now.AddDays(-1))}]")
            .On("activities/2", HttpStatusCode.TooManyRequests, "{}");

        var result = await Sync(handler).SyncAsync();

        result.Value.Should().Be(new StravaSyncResult(1, 0, 1));
    }

    [Fact]
    public async Task Not_connected_touches_nothing()
    {
        var handler = new RoutingHandler();

        (await Sync(handler, connected: false).SyncAsync()).Value.Should().Be(new StravaSyncResult(0, 0, 0));

        handler.Requests.Should().BeEmpty();
        (await store.GetLastSyncAsync()).Should().BeNull();
    }

    [Fact]
    public async Task Cached_provider_syncs_only_when_stale()
    {
        var handler = new RoutingHandler().On("athlete/activities", HttpStatusCode.OK, $"[{Summary(1, "Run", Now.AddDays(-2))}]");
        var cached = new CachedActivityProvider(Sync(handler), store, clock, NullLogger<CachedActivityProvider>.Instance);

        (await cached.GetActivitiesAsync(Now.AddDays(-30))).Value.Should().ContainSingle();
        (await cached.GetActivitiesAsync(Now.AddDays(-30))).Value.Should().ContainSingle();
        handler.Requests.Should().HaveCount(1, "innerhalb von 30 Minuten kommt alles aus dem Speicher");

        clock.UtcNow = Now.AddMinutes(31);
        await cached.GetActivitiesAsync(Now.AddDays(-30));
        handler.Requests.Should().HaveCount(2);
        (await cached.GetActivitiesAsync(Now.AddDays(-1))).Value.Should().BeEmpty("nur Aktivitäten ab dem gewünschten Zeitpunkt");
    }

    [Fact]
    public async Task Clear_removes_everything()
    {
        await Sync(new RoutingHandler().On("athlete/activities", HttpStatusCode.OK, $"[{Summary(1, "Run", Now.AddDays(-2))}]")).SyncAsync();

        await store.ClearAsync();

        (await store.CountAsync()).Should().Be(0);
        (await store.GetLastSyncAsync()).Should().BeNull();
    }
}

public sealed class StravaCredentialStoreTests
{
    private static OAuthSession Session() => new(
        StravaOAuth.Create(string.Empty, null), new HttpClient(new RoutingHandler()), new LoopbackBrowser(NSubstitute.Substitute.For<LifeDashboard.Core.Abstractions.IUrlLauncher>()),
        new InMemorySecureTokenStore(), new FixedClock(DateTimeOffset.UnixEpoch), NullLogger<OAuthSession>.Instance);

    [Fact]
    public async Task Saved_credentials_are_encrypted_store_only_and_used_for_sign_in()
    {
        var tokens = new InMemorySecureTokenStore();
        var session = Session();
        var credentials = new StravaCredentialStore(tokens, session);
        session.IsConfigured.Should().BeFalse();

        (await credentials.SaveAsync(" 12345 ", new string('A', 40))).IsSuccess.Should().BeTrue();

        session.IsConfigured.Should().BeTrue();
        var request = session.TryCreateAuthorizationRequest(new Uri("https://dashboard.example/konten/strava/callback"));
        request.Value.AuthorizeUrl.Query.Should().Contain("client_id=12345");
        (await tokens.GetAsync(StravaCredentialStore.Key)).Should().Contain(new string('a', 40));
        (await credentials.GetAsync())!.ClientId.Should().Be("12345");
    }

    [Fact]
    public async Task Stored_credentials_are_applied_after_restart()
    {
        var tokens = new InMemorySecureTokenStore();
        await new StravaCredentialStore(tokens, Session()).SaveAsync("777", new string('b', 40));

        var restarted = Session();
        await new StravaCredentialStore(tokens, restarted).ApplyAsync();

        restarted.IsConfigured.Should().BeTrue();
    }

    [Theory]
    [InlineData("", "0123456789abcdef0123456789abcdef01234567")]
    [InlineData("abc", "0123456789abcdef0123456789abcdef01234567")]
    [InlineData("12345", "zu-kurz")]
    [InlineData("12345", "xyz3456789abcdef0123456789abcdef01234567")]
    public async Task Invalid_credentials_are_rejected(string id, string secret)
    {
        var tokens = new InMemorySecureTokenStore();

        (await new StravaCredentialStore(tokens, Session()).SaveAsync(id, secret)).IsFailure.Should().BeTrue();
        (await tokens.GetAsync(StravaCredentialStore.Key)).Should().BeNull();
    }
}
