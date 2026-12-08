using System.Text.RegularExpressions;
using NUnit.Framework;
using Ohrbob.E2ETests.Infrastructure;

namespace Ohrbob.E2ETests;

/// <summary>
/// The demo page is the reference consumer of the shared pivot component: one
/// active pane with the next peeking, tab clicks, keyboard arrows and dragging.
/// </summary>
public class ComponentsTests : E2EPageTest
{
    [Test]
    public async Task Demo_ShowsOnePaneAndSwitchesSections()
    {
        SignOut();
        await Page.SetViewportSizeAsync(1440, 900);
        await Page.GotoAsync($"{_factory.ServerAddress}/Components/Panorama");

        await Expect(Page.Locator("#demoPivotNav .panorama__tab")).ToHaveCountAsync(5);
        await Expect(Page.Locator("#demo-pane-1")).ToBeVisibleAsync();

        var visible = await Page.EvaluateAsync<int>(@"() => {
            const viewport = document.getElementById('demoPivotViewport').getBoundingClientRect();
            return Array.from(document.querySelectorAll('#demoPivotPages > .tab-pane'))
                .filter(pane => {
                    const r = pane.getBoundingClientRect();
                    const shown = Math.min(r.right, viewport.right) - Math.max(r.left, viewport.left);
                    return shown > r.width * 0.5;
                }).length;
        }");
        Assert.That(visible, Is.EqualTo(1), "one pane is active with the next peeking");

        await Page.ClickAsync("#demo-tab-2");
        await Expect(Page.Locator("#demo-tab-2"))
            .ToHaveClassAsync(new Regex("\\bis-active\\b"));
        await Expect(Page.Locator("#demo-pane-2")).ToBeVisibleAsync();
        await Expect(Page.Locator("#demoPivotStatus")).ToHaveTextAsync("appearance");

        await Page.FocusAsync("#demo-tab-2");
        await Page.Keyboard.PressAsync("ArrowRight");
        await Expect(Page.Locator("#demo-tab-3"))
            .ToHaveClassAsync(new Regex("\\bis-active\\b"));
        await Expect(Page.Locator("#demo-pane-3")).ToBeVisibleAsync();
    }

    [Test]
    public async Task ComponentDemos_RenderEverySharedComponent()
    {
        SignOut();

        await Page.GotoAsync($"{_factory.ServerAddress}/Components");
        await Expect(Page.Locator(".account-link-card")).ToHaveCountAsync(5);

        var demos = new (string Path, string Selector)[]
        {
            ("/Components/Panorama", "#demoPivotNav .panorama__tab"),
            ("/Components/StationCard", ".card-station"),
            ("/Components/PlaylistEntry", ".card-episode"),
            ("/Components/StationFeed", ".card-station-feed"),
            ("/Components/DiscoverFeed", ".podcast-card")
        };

        foreach (var demo in demos)
        {
            await Page.GotoAsync($"{_factory.ServerAddress}{demo.Path}");
            await Expect(Page.Locator(demo.Selector).First)
                .ToBeVisibleAsync(new() { Timeout = 15000 });
        }
    }
}
