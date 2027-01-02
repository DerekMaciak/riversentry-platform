using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>
/// Every existing page at phone, tablet and desktop sizes, on the plain website and inside the
/// store app's WebView (?shell=mobile; section 2 of docs/mobile-app-compatibility.md).
/// </summary>
[Collection(SiteCollection.Name)]
public class PageSmokeTests(SiteFixture site)
{
    // Path, and something that appears only once the page has loaded its data.
    private static readonly (string Path, string Ready)[] Pages =
    [
        ("/", "[data-tile=armed]"),
        ("/map", ".map-canvas .device-marker"),
        ("/devices", ".device-grid .device-card"),
        ("/device/{id}", ".section-title:text-is('Sensors')"),
        ("/alerts", ".alarm-player .alarm-btn"),
        ("/alarms", ".alarm-player .alarm-btn"),
        ("/locations", ".locations-grid .location-card")
    ];

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var page in Pages)
            foreach (var viewport in new[] { "phone", "tablet", "desktop" })
                data.Add(page.Path, viewport);
        return data;
    }

    private string Url(string path) => path.Replace("{id}", site.DeviceId.ToString());

    private static string Ready(string path) => Pages.Single(p => p.Path == path).Ready;

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Store_app_layout(string path, string viewport)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named(viewport));
        var page = browser.Page;

        await page.GotoAsync(Url(path) + "?shell=mobile");
        // The released app keeps the overview it had.
        var ready = path == "/" ? ".dashboard-grid .install-item" : Ready(path);
        await Expect(page.Locator(ready).First).ToBeVisibleAsync();

        await Expect(page.Locator(".mobile-shell-container")).ToBeVisibleAsync();
        await Expect(page.Locator(".mobile-shell-header img.mobile-logo")).ToBeVisibleAsync();
        await Expect(page.Locator(".app-header")).ToHaveCountAsync(0);
        await Expect(page.Locator("nav.nav-rail")).ToHaveCountAsync(0);
        await Expect(page.Locator(".app-footer")).ToHaveCountAsync(0);
        // The app turns any /device/{guid} navigation into its native modal.
        await Expect(page.Locator("a[href*='/device/']")).ToHaveCountAsync(0);
        await browser.AssertHealthyAsync();
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Website_layout(string path, string viewport)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named(viewport));
        var page = browser.Page;

        await page.GotoAsync(Url(path));
        // The website's map opens on every tower, so near ones are drawn as a group.
        var ready = path == "/map" ? ".map-canvas :is(.device-marker, .tower-cluster)" : Ready(path);
        await Expect(page.Locator(ready).First).ToBeVisibleAsync();

        await Expect(page.Locator(".mobile-shell-container")).ToHaveCountAsync(0);
        await Expect(page.Locator(".app-header")).ToBeVisibleAsync();
        await Expect(page.Locator("nav.nav-rail")).ToHaveCountAsync(1);
        await Expect(page.Locator(".app-footer")).ToHaveCountAsync(1);
        if (viewport == "phone")
        {
            await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Menu", Exact = true })).ToBeVisibleAsync();
            await Expect(page.Locator("nav.nav-rail")).ToBeHiddenAsync();
        }
        else
        {
            await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Menu", Exact = true })).ToBeHiddenAsync();
            await Expect(page.Locator("nav.nav-rail")).ToBeVisibleAsync();
        }
        await browser.AssertHealthyAsync();
    }
}
