using System.Net;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Domain;
using LifeDashboard.Core.InMemory;
using LifeDashboard.Infrastructure.Auth;
using LifeDashboard.Infrastructure.Configuration;
using LifeDashboard.Infrastructure.MicrosoftGraph;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace LifeDashboard.Infrastructure.Tests;

/// <summary>Login in zwei Schritten (Web-App: Weiterleitung zum Anbieter, später Rückleitung an die Web-Adresse).</summary>
public sealed class WebSignInTests
{
    private static readonly Uri Callback = new("https://dashboard.example:8443/konten/google/callback");

    private sealed class NoBrowser : IUrlLauncher
    {
        public Task OpenAsync(Uri url, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Kein Browser im Web-Ablauf.");
    }

    private static OAuthSettings Settings(bool pkce = true) => new(
        ProviderKind.Google, new Uri("https://auth.example/authorize"), new Uri("https://auth.example/token"), "client-1", "secret-1", "calendar", pkce, new Dictionary<string, string>());

    private static OAuthSession Session(HttpMessageHandler handler, ISecureTokenStore store, OAuthSettings? settings = null) => new(
        settings ?? Settings(), new HttpClient(handler), new LoopbackBrowser(new NoBrowser()), store, new FixedClock(DateTimeOffset.UnixEpoch), NullLogger<OAuthSession>.Instance);

    [Fact]
    public void Authorization_request_uses_the_web_callback_and_pkce()
    {
        var session = Session(new RoutingHandler(), new InMemorySecureTokenStore());

        var request = session.TryCreateAuthorizationRequest(Callback).Value;

        request.RedirectUri.Should().Be(Callback);
        request.CodeVerifier.Should().NotBeNullOrEmpty();
        request.AuthorizeUrl.Query.Should().Contain("redirect_uri=https%3A%2F%2Fdashboard.example%3A8443%2Fkonten%2Fgoogle%2Fcallback")
            .And.Contain($"state={request.State}")
            .And.Contain("code_challenge_method=S256");
    }

    [Fact]
    public void Without_pkce_there_is_no_verifier()
        => Session(new RoutingHandler(), new InMemorySecureTokenStore(), Settings(pkce: false)).TryCreateAuthorizationRequest(Callback).Value.CodeVerifier.Should().BeNull();

    [Fact]
    public void Missing_client_id_is_a_config_error()
        => Session(new RoutingHandler(), new InMemorySecureTokenStore(), Settings() with { ClientId = " " })
            .TryCreateAuthorizationRequest(Callback).Error.Code.Should().Be("auth.config");

    [Fact]
    public async Task Callback_exchanges_code_with_same_redirect_and_stores_tokens()
    {
        string? form = null;
        var handler = new RoutingHandler().On("auth.example/token", req =>
        {
            form = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"AT1","refresh_token":"RT1","expires_in":3600}""") };
        });
        var store = new InMemorySecureTokenStore();
        var session = Session(handler, store);
        var request = session.TryCreateAuthorizationRequest(Callback).Value;

        var result = await session.CompleteSignInAsync(request, new Dictionary<string, string> { ["code"] = "CODE", ["state"] = request.State });

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        form.Should().Contain("code=CODE")
            .And.Contain($"code_verifier={request.CodeVerifier}")
            .And.Contain("redirect_uri=https%3A%2F%2Fdashboard.example%3A8443%2Fkonten%2Fgoogle%2Fcallback");
        (await store.GetAsync("oauth:Google")).Should().Contain("AT1");
    }

    [Fact]
    public async Task Callback_with_wrong_state_is_rejected_without_token_request()
    {
        var handler = new RoutingHandler();
        var session = Session(handler, new InMemorySecureTokenStore());
        var request = session.TryCreateAuthorizationRequest(Callback).Value;

        var result = await session.CompleteSignInAsync(request, new Dictionary<string, string> { ["code"] = "EVIL", ["state"] = "forged" });

        result.Error.Code.Should().Be("auth.state");
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Callback_with_provider_error_is_reported()
    {
        var session = Session(new RoutingHandler(), new InMemorySecureTokenStore());
        var request = session.TryCreateAuthorizationRequest(Callback).Value;

        var result = await session.CompleteSignInAsync(request, new Dictionary<string, string> { ["error"] = "access_denied", ["state"] = request.State });

        result.Error.Code.Should().Be("auth.denied");
    }

    [Fact]
    public async Task Cancelled_login_says_nothing_was_connected()
    {
        var session = Session(new RoutingHandler(), new InMemorySecureTokenStore());
        var request = session.TryCreateAuthorizationRequest(Callback).Value;

        var result = await session.CompleteSignInAsync(request, new Dictionary<string, string> { ["error"] = "access_denied", ["state"] = request.State });

        result.Error.Message.Should().Contain("abgebrochen");
    }

    [Fact]
    public async Task Provider_error_description_is_shown_for_setup_problems()
    {
        var session = Session(new RoutingHandler(), new InMemorySecureTokenStore());
        var request = session.TryCreateAuthorizationRequest(Callback).Value;

        var result = await session.CompleteSignInAsync(request, new Dictionary<string, string>
        {
            ["error"] = "unauthorized_client",
            ["error_description"] = "AADSTS700016: Application not found",
            ["state"] = request.State,
        });

        result.Error.Message.Should().Contain("unauthorized_client").And.Contain("AADSTS700016");
    }

    [Fact]
    public async Task Failed_code_exchange_names_the_error_code_and_stores_nothing()
    {
        var handler = new RoutingHandler().On("auth.example/token", HttpStatusCode.Unauthorized, """{"error":"invalid_client","error_description":"Unauthorized"}""");
        var store = new InMemorySecureTokenStore();
        var session = Session(handler, store);
        var request = session.TryCreateAuthorizationRequest(Callback).Value;

        var result = await session.CompleteSignInAsync(request, new Dictionary<string, string> { ["code"] = "CODE", ["state"] = request.State });

        result.Error.Code.Should().Be("auth.failed");
        result.Error.Message.Should().Contain("invalid_client").And.Contain("Client-Secret");
        (await store.GetAsync("oauth:Google")).Should().BeNull();
    }

    [Fact]
    public async Task Google_login_without_calendar_permission_is_rejected()
    {
        var handler = new RoutingHandler().On("oauth2.googleapis.com/token", HttpStatusCode.OK,
            """{"access_token":"AT1","refresh_token":"RT1","expires_in":3599,"scope":"openid https://www.googleapis.com/auth/userinfo.email"}""");
        var store = new InMemorySecureTokenStore();
        var session = Session(handler, store, GoogleCalendar.GoogleOAuth.Create("client-1", "secret-1"));
        var request = session.TryCreateAuthorizationRequest(Callback).Value;

        var result = await session.CompleteSignInAsync(request, new Dictionary<string, string> { ["code"] = "CODE", ["state"] = request.State });

        result.Error.Code.Should().Be("auth.scope");
        result.Error.Message.Should().Contain("Kalender");
        (await store.GetAsync("oauth:Google")).Should().BeNull();
    }

    [Fact]
    public async Task Google_login_with_calendar_permission_is_stored()
    {
        var handler = new RoutingHandler().On("oauth2.googleapis.com/token", HttpStatusCode.OK,
            """{"access_token":"AT1","refresh_token":"RT1","expires_in":3599,"scope":"https://www.googleapis.com/auth/calendar openid https://www.googleapis.com/auth/userinfo.email"}""");
        var store = new InMemorySecureTokenStore();
        var session = Session(handler, store, GoogleCalendar.GoogleOAuth.Create("client-1", "secret-1"));
        var request = session.TryCreateAuthorizationRequest(Callback).Value;

        var result = await session.CompleteSignInAsync(request, new Dictionary<string, string> { ["code"] = "CODE", ["state"] = request.State });

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        (await store.GetAsync("oauth:Google")).Should().Contain("RT1");
    }

    [Theory]
    [InlineData("read", false)]
    [InlineData("read,activity:read", true)]
    [InlineData("read,activity:read_all", true)]
    public async Task Strava_checks_granted_scope_from_the_callback(string scope, bool connected)
    {
        var handler = new RoutingHandler().On("strava.com/oauth/token", HttpStatusCode.OK,
            """{"access_token":"AT1","refresh_token":"RT1","expires_at":1893456000,"athlete":{"firstname":"Max","lastname":"Muster"}}""");
        var session = Session(handler, new InMemorySecureTokenStore(), Strava.StravaOAuth.Create("1234", "secret"));
        var request = session.TryCreateAuthorizationRequest(Callback).Value;

        var result = await session.CompleteSignInAsync(request, new Dictionary<string, string> { ["code"] = "CODE", ["state"] = request.State, ["scope"] = scope });

        result.IsSuccess.Should().Be(connected);
    }

    [Fact]
    public void Google_requests_offline_access_with_consent_and_calendar_scope()
    {
        var settings = GoogleCalendar.GoogleOAuth.Create("id", "secret");

        settings.AuthorizeEndpoint.Should().Be(new Uri("https://accounts.google.com/o/oauth2/v2/auth"));
        settings.TokenEndpoint.Should().Be(new Uri("https://oauth2.googleapis.com/token"));
        settings.Scope.Split(' ').Should().Contain("https://www.googleapis.com/auth/calendar");
        settings.ExtraAuthorizeParameters.Should().Contain("access_type", "offline").And.Contain("prompt", "consent");
    }

    [Fact]
    public void Microsoft_web_settings_use_tenant_and_offline_access()
    {
        var settings = MicrosoftOAuth.Create(new MicrosoftOptions { ClientId = "id", ClientSecret = "secret", TenantId = "contoso" });

        settings.Kind.Should().Be(ProviderKind.Microsoft);
        settings.AuthorizeEndpoint.Should().Be(new Uri("https://login.microsoftonline.com/contoso/oauth2/v2.0/authorize"));
        settings.TokenEndpoint.Should().Be(new Uri("https://login.microsoftonline.com/contoso/oauth2/v2.0/token"));
        settings.Scope.Should().Contain("offline_access").And.Contain("Calendars.ReadWrite");
        settings.UsePkce.Should().BeTrue();
        settings.ClientSecret.Should().Be("secret");
    }

    [Theory]
    [InlineData(SignInMode.Desktop, typeof(MicrosoftSession))]
    [InlineData(SignInMode.Web, typeof(OAuthSession))]
    public async Task Microsoft_token_source_depends_on_sign_in_mode(SignInMode mode, Type expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["App:UseDemoData"] = "false",
            ["Microsoft:ClientId"] = "id",
        }).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddLifeDashboard(configuration, Path.Combine(Path.GetTempPath(), $"ld-{Guid.NewGuid():N}.db3"), mode);
        services.AddSingleton<ISecureTokenStore, InMemorySecureTokenStore>();
        services.AddSingleton<IUrlLauncher, NoBrowser>();
        await using var provider = services.BuildServiceProvider();

        provider.GetRequiredKeyedService<IAccessTokenSource>(ProviderKind.Microsoft).Should().BeOfType(expected);
        provider.GetServices<IAccountConnector>().Select(c => c.Kind).Should().Equal(ProviderKind.Microsoft, ProviderKind.Google, ProviderKind.Strava);
        provider.GetServices<ICalendarProvider>().Should().NotBeEmpty();
    }
}
