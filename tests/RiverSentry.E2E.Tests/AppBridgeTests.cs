using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>
/// Section 3 of docs/mobile-app-compatibility.md: the exact app:// URLs the published app intercepts.
/// </summary>
[Collection(SiteCollection.Name)]
public class AppBridgeTests(SiteFixture site)
{
    private async Task<SitePage> OpenAsync(string path, string ready)
    {
        var browser = await site.OpenPageAsync(Viewport.Phone);
        await browser.Page.GotoAsync(path);
        await Expect(browser.Page.Locator(ready).First).ToBeVisibleAsync();
        return browser;
    }

    [Fact]
    public async Task Device_card_opens_the_native_detail()
    {
        await using var browser = await OpenAsync("/devices?shell=mobile", ".device-card");

        await browser.Page.Locator(".device-card", new() { HasText = SiteFixture.DeviceName }).ClickAsync();

        Assert.Equal($"app://device/{site.DeviceId}", await browser.NextAppUrlAsync());
    }

    [Fact]
    public async Task Close_button_closes_the_native_modal()
    {
        await using var browser = await OpenAsync($"/device/{site.DeviceId}?shell=mobile", ".btn-close-detail");

        await browser.Page.Locator(".btn-close-detail").ClickAsync();

        Assert.Equal("app://close", await browser.NextAppUrlAsync());
    }

    [Theory]
    [InlineData("Flood Danger Alert", "upstream")]
    [InlineData("High Water Alert", "water")]
    public async Task Test_alert_uses_native_notification_and_no_web_audio(string button, string type)
    {
        await using var browser = await OpenAsync("/alerts?shell=mobile", ".alarm-btn");
        var page = browser.Page;

        await page.Locator(".alarm-btn", new() { HasText = button }).ClickAsync();
        Assert.Equal($"app://notification/{type}?device=Test%20Device", await browser.NextAppUrlAsync());

        // Forced: the active button pulses, so Playwright never sees it as still.
        await page.Locator(".alarm-btn.active").ClickAsync(new() { Force = true });
        Assert.Equal("app://notification/stop", await browser.NextAppUrlAsync());

        Assert.Equal(0, await page.EvaluateAsync<int>("() => window.__audioCreated"));
        await browser.AssertHealthyAsync();
    }

    // No page button sends these three today; the functions that build them are checked directly.
    [Theory]
    [InlineData("sendNativeNotification('test', 'Test Device')", "app://notification/test?device=Test%20Device")]
    [InlineData("switchNativeTab('home')", "app://tab/home")]
    [InlineData("switchNativeTab('more')", "app://tab/more")]
    public async Task Bridge_function_builds_the_url(string script, string expected)
    {
        await using var browser = await OpenAsync("/alerts?shell=mobile", ".alarm-btn");

        await browser.Page.EvaluateAsync($"() => {{ window.{script}; }}");

        Assert.Equal(expected, await browser.NextAppUrlAsync());
    }

    [Theory]
    [InlineData("View Map", "map")]
    [InlineData("Alarms", "alarms")]
    [InlineData("All Devices", "devices")]
    public async Task Home_quick_action_switches_the_native_tab(string button, string tab)
    {
        await using var browser = await OpenAsync("/?shell=mobile", ".quick-action-btn");

        await browser.Page.Locator(".quick-action-btn", new() { HasText = button }).ClickAsync();

        Assert.Equal($"app://tab/{tab}", await browser.NextAppUrlAsync());
        Assert.EndsWith("/?shell=mobile", browser.Page.Url);
    }

    [Fact]
    public async Task Home_location_opens_the_map_tab_for_that_family()
    {
        await using var browser = await OpenAsync("/?shell=mobile", ".family-item");
        var item = browser.Page.Locator(".family-item").First;
        var family = await item.Locator(".family-name").InnerTextAsync();

        await item.ClickAsync();

        Assert.Equal($"app://tab/map?family={Encode(family)}", await browser.NextAppUrlAsync());
    }

    [Fact]
    public async Task Home_new_installation_opens_the_map_tab_at_that_device()
    {
        await using var browser = await OpenAsync("/?shell=mobile", ".install-item");

        await browser.Page.Locator(".install-item", new() { HasText = SiteFixture.DeviceLocation }).ClickAsync();

        Assert.Equal(
            $"app://tab/map?family={Encode(site.FamilyName)}&deviceId={site.DeviceId}",
            await browser.NextAppUrlAsync());
    }

    // The same encoding as JavaScript's encodeURIComponent for the seeded family names.
    private static string Encode(string value) =>
        Uri.EscapeDataString(value).Replace("%27", "'");

    [Fact]
    public async Task Website_outside_the_app_plays_the_sound_itself()
    {
        await using var browser = await OpenAsync("/alerts", ".alarm-btn");

        await browser.Page.Locator(".alarm-btn", new() { HasText = "High Water Alert" }).ClickAsync();
        await browser.Page.WaitForFunctionAsync("() => window.__audioCreated === 1");

        Assert.Empty(await browser.Page.EvaluateAsync<string[]>("() => window.__appUrls"));
    }
}
