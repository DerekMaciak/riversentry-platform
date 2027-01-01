using System.Text.RegularExpressions;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>The screens show only what is actually known (docs/ux/design.md, sections 0 and 1).</summary>
[Collection(SiteCollection.Name)]
public class HonestStatusTests(SiteFixture site)
{
    private async Task<SitePage> OpenAsync(string path, string ready)
    {
        var browser = await site.OpenPageAsync(Viewport.Phone);
        await browser.Page.GotoAsync(path);
        await Expect(browser.Page.Locator(ready).First).ToBeVisibleAsync();
        return browser;
    }

    [Theory]
    [InlineData("/alerts")]
    [InlineData("/alerts?shell=mobile")]
    public async Task Alerts_never_claims_there_are_none(string path)
    {
        await using var browser = await OpenAsync(path, ".alarm-btn");

        await Expect(browser.Page.Locator(".alerts-page-banner")).ToContainTextAsync("Live alarm status is not available");
        await Expect(browser.Page.GetByText("No Current Alerts")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task The_header_does_not_claim_the_system_is_online()
    {
        await using var browser = await OpenAsync("/alerts", ".app-header");

        await Expect(browser.Page.GetByText("System Online")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task A_tower_never_heard_from_is_unknown_whatever_is_stored()
    {
        await using var browser = await OpenAsync($"/device/{site.SilentDeviceId}?shell=mobile", ".status-badge");
        var page = browser.Page;

        await Expect(page.Locator(".status-badge")).ToHaveTextAsync("Unknown");
        await Expect(page.Locator(".detail-value", new() { HasText = "Unknown" })).ToHaveCountAsync(4);
        await Expect(page.GetByText("Clear", new() { Exact = true })).ToHaveCountAsync(0);
        await Expect(page.GetByText("No report received").First).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_fresh_report_is_shown_with_its_time()
    {
        await using var browser = await OpenAsync($"/device/{site.DeviceId}", ".status-badge");
        var page = browser.Page;

        await Expect(page.Locator(".status-badge")).ToHaveTextAsync("Armed");
        await Expect(page.GetByText("Clear", new() { Exact = true })).ToHaveCountAsync(2);
        await Expect(page.Locator(".reading-time").First).ToContainTextAsync("Measured");
    }

    [Theory]
    [InlineData("")]
    [InlineData("?shell=mobile")]
    public async Task Notes_are_not_shown_to_visitors(string query)
    {
        await using var browser = await OpenAsync($"/device/{site.DeviceId}{query}", ".status-badge");

        await Expect(browser.Page.GetByText("private e2e note")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task The_device_list_says_unknown_for_a_silent_tower()
    {
        await using var browser = await OpenAsync("/devices", ".device-card");
        // Many towers are drawn a few families at a time, so it is looked for, as a person would.
        await browser.Page.Locator("input[type=search]").FillAsync(SiteFixture.SilentDeviceName);
        var card = browser.Page.Locator(".device-card", new() { HasText = SiteFixture.SilentDeviceName });

        await Expect(card.Locator(".device-state-word")).ToContainTextAsync("Unknown");
        await Expect(card.Locator(".status-dot.online")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Back_to_devices_keeps_the_app_layout_and_bridge()
    {
        await using var browser = await OpenAsync($"/device/{Guid.NewGuid()}?shell=mobile", ".btn-retry");
        var page = browser.Page;

        await page.Locator("a.btn-retry").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex(@"/devices\?shell=mobile$"));
        await page.Locator(".device-card", new() { HasText = SiteFixture.DeviceName }).ClickAsync();

        Assert.Equal($"app://device/{site.DeviceId}", await browser.NextAppUrlAsync());
    }

    [Theory]
    [InlineData("/alerts")]
    [InlineData("/alerts?shell=mobile")]
    public async Task Losing_the_connection_is_shown(string path)
    {
        await using var browser = await OpenAsync(path, ".alarm-btn");
        var page = browser.Page;
        var notice = page.Locator("#components-reconnect-modal");
        await Expect(notice).ToBeHiddenAsync();

        await page.Context.SetOfflineAsync(true);
        await Expect(notice).ToBeVisibleAsync();
        await Expect(notice).ToContainTextAsync("This screen is not updating");
        await Expect(notice).ToContainTextAsync("Connection lost at");

        await page.Context.SetOfflineAsync(false);
        await Expect(notice).ToBeHiddenAsync();
    }
}
