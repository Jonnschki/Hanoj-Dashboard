using System.Net;

namespace LifeDashboard.Web.Tests;

/// <summary>Kalender-Liste und ihre Unterseiten (neuer Termin, bestehender Termin).</summary>
public sealed class KalenderPageTests(DashboardFactory factory) : IClassFixture<DashboardFactory>
{
    [Theory]
    [InlineData("/kalender")]
    [InlineData("/kalender/neu")]
    [InlineData("/kalender/termin?kalender=a&id=b")]
    public async Task Calendar_pages_require_login(string path)
    {
        var response = await factory.Client().GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().Contain("/login?ReturnUrl=");
    }

    [Theory]
    [InlineData("/kalender", "14 Tage")]
    [InlineData("/kalender/neu", "Neuer Termin")]
    [InlineData("/kalender/termin?kalender=a%2Fb&id=x%23y", "href=\"kalender\"")]
    public async Task Calendar_pages_render_for_signed_in_user(string path, string expected)
    {
        var client = await factory.SignedInClientAsync();

        var response = await client.GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain(expected);
    }

    [Fact]
    public async Task Calendar_list_shows_the_saved_notice_from_a_subpage()
    {
        var client = await factory.SignedInClientAsync();

        var html = await client.GetStringAsync("/kalender?meldung=angelegt");

        html.Should().Contain("Termin angelegt.");
    }
}
