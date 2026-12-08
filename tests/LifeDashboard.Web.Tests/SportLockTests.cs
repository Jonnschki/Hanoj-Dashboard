using System.Net;
using FluentAssertions;
using LifeDashboard.Core.Domain;
using LifeDashboard.Infrastructure.Auth;
using LifeDashboard.Infrastructure.Strava;
using LifeDashboard.Web.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace LifeDashboard.Web.Tests;

/// <summary>Sport ist gesperrt, solange Strava nicht eingerichtet und verbunden ist (Demo-Modus: immer frei).</summary>
public sealed class SportLockTests
{
    [Theory]
    [InlineData(SportStatus.Demo, true)]
    [InlineData(SportStatus.Connected, true)]
    [InlineData(SportStatus.NotConfigured, false)]
    [InlineData(SportStatus.NotConnected, false)]
    public void Only_demo_and_connected_unlock_sport(SportStatus status, bool unlocked)
    {
        SportAccess.IsUnlocked(status).Should().Be(unlocked);
        if (unlocked)
        {
            SportAccess.LockedMessage(status).Should().BeEmpty();
        }
        else
        {
            SportAccess.LockedMessage(status).Should().StartWith("Sport ist gesperrt");
        }
    }

    [Fact]
    public async Task Strava_session_is_not_configured_until_credentials_are_saved()
    {
        using var factory = new DashboardFactory();
        var session = factory.UserServices().GetRequiredKeyedService<OAuthSession>(ProviderKind.Strava);

        (await SportAccess.EvaluateAsync(session)).Should().Be(SportStatus.NotConfigured);

        await factory.UserServices().GetRequiredService<StravaCredentialStore>().SaveAsync("424242", new string('c', 40));

        (await SportAccess.EvaluateAsync(session)).Should().Be(SportStatus.NotConnected);
    }

    [Fact]
    public async Task Demo_mode_shows_sport_everywhere()
    {
        using var factory = new DashboardFactory();
        var client = await factory.SignedInClientAsync();

        var dashboard = await client.GetStringAsync("/");
        var sport = await client.GetStringAsync("/sport");

        dashboard.Should().Contain("<a class=\"tile-link\" href=\"sport\">").And.Contain("<a href=\"sport\" class=\"side-link\">");
        sport.Should().NotContain("Sport ist gesperrt");
    }

    [Theory]
    [InlineData(SportStatus.NotConfigured)]
    [InlineData(SportStatus.NotConnected)]
    public async Task Locked_sport_is_hidden_and_explains_what_is_missing(SportStatus status)
    {
        using var factory = Locked(status);
        var client = await factory.SignedInClientAsync();

        var dashboard = await client.GetStringAsync("/");
        var sport = await client.GetStringAsync("/sport");
        var export = await client.GetAsync("/export/sport.xlsx");

        dashboard.Should().NotContain("href=\"sport\""); // weder Kachel noch Menüpunkt
        sport.Should().Contain("Sport ist gesperrt").And.Contain("Zu den Einstellungen");
        export.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Uri.UnescapeDataString(export.Headers.Location!.ToString()).Should().Contain("Sport ist gesperrt");
    }

    private static DashboardFactory Locked(SportStatus status) => new()
    {
        TestServices = services => services.Replace(ServiceDescriptor.Singleton(new SportAccess(() => Task.FromResult(status)))),
    };
}
