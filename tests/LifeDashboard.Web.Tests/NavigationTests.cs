using LifeDashboard.Web.Components.Layout;

namespace LifeDashboard.Web.Tests;

public sealed class NavigationTests
{
    [Fact]
    public void Phone_has_at_most_four_tabs_plus_more()
        => Navigation.Items.Count(i => i.OnPhone).Should().BeLessThanOrEqualTo(4, "der 5. Tab ist „Mehr“");

    [Fact]
    public void Every_page_has_a_route_and_an_icon()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "LifeDashboard.Web");
        var pages = Directory.GetFiles(Path.Combine(root, "Components", "Pages"), "*.razor").Select(File.ReadAllText).ToList();
        foreach (var item in Navigation.Items)
        {
            pages.Should().Contain(p => p.Contains($"@page \"/{item.Href}\"", StringComparison.Ordinal), $"{item.Title} braucht eine Seite");
            File.Exists(Path.Combine(root, "wwwroot", "icons", item.Icon + ".svg")).Should().BeTrue($"{item.Title} braucht icons/{item.Icon}.svg");
        }
    }
}
