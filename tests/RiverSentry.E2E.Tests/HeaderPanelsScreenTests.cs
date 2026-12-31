using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>
/// The alarm line, module search, notification panel and account menu share the website's header:
/// each opens without covering the alarm line or leaving the screen.
/// Set RIVERSENTRY_E2E_SCREENSHOTS to a folder outside the repository to keep pictures.
/// </summary>
[Collection(SiteCollection.Name)]
public class HeaderPanelsScreenTests(SiteFixture site)
{
    [Theory]
    [InlineData("phone", ColorScheme.Dark)]
    [InlineData("phone", ColorScheme.Light)]
    [InlineData("tablet", ColorScheme.Light)]
    [InlineData("desktop", ColorScheme.Dark)]
    [InlineData("desktop", ColorScheme.Light)]
    public async Task Search_notifications_and_account_work_together_under_the_alarm_line(string size, ColorScheme scheme)
    {
        var viewport = Viewport.Named(size);
        await using var browser = await site.OpenPageAsync(viewport, Role.Admin, scheme: scheme);
        var page = browser.Page;
        await page.GotoAsync("/towers");
        await RoleScreenTests.Settled(page);
        var alarm = page.Locator(".header-alarm");
        await Expect(alarm).ToBeVisibleAsync();
        var header = (await page.Locator(".app-header").BoundingBoxAsync())!;
        Assert.Equal(64 + 48, header.Height, 0.5);
        var bell = page.Locator(".app-header a.bell");
        var account = page.Locator(".app-header .account-button");
        foreach (var control in new[] { bell, account, page.Locator("#rs-search-button") })
        {
            var box = await control.BoundingBoxAsync();
            Assert.NotNull(box);
            Assert.True(box.X >= 0 && box.X + box.Width <= viewport.Width, $"Off screen: {box.X} + {box.Width}");
            Assert.True(box.Y + box.Height <= (await alarm.BoundingBoxAsync())!.Y + 0.5, "A header control runs into the alarm line.");
        }
        await ShotAsync(page, $"{size}-{scheme}-header");
        // On wider screens the rail, and the module list when it is docked, start under the alarm line too.
        if (viewport.Width >= 700)
        {
            var bottom = (await alarm.BoundingBoxAsync())!;
            foreach (var part in await page.Locator(".nav-rail, .app-pane.open:visible").AllAsync())
            {
                var box = (await part.BoundingBoxAsync())!;
                Assert.True(box.Y >= bottom.Y + bottom.Height - 0.5, $"The navigation runs under the header: {box.Y}, line {bottom.Y}+{bottom.Height}.");
            }
        }

        // The top bar is deep blue in both themes: what is on it is white.
        await Expect(bell).ToHaveCSSAsync("color", "rgb(255, 255, 255)");
        await bell.ClickAsync();
        var panel = page.Locator(".notify-panel");
        await Expect(panel.Locator(".feed")).ToBeVisibleAsync();
        var panelBox = (await panel.BoundingBoxAsync())!;
        Assert.True(panelBox.X >= 0 && panelBox.X + panelBox.Width <= viewport.Width + 0.5, "The panel leaves the screen.");
        Assert.True(panelBox.Y + panelBox.Height <= viewport.Height + 0.5, "The panel runs below the screen.");
        // On a phone the panel is the whole screen.
        var line = (await alarm.BoundingBoxAsync())!;
        if (viewport.Width >= 700) Assert.True(panelBox.Y >= line.Y + line.Height - 0.5, "The panel covers the alarm line.");
        // What opens from the bar keeps the page's theme.
        await Expect(panel).ToHaveCSSAsync("color", scheme == ColorScheme.Light ? "rgb(20, 32, 51)" : "rgb(242, 246, 252)");
        await Expect(panel.Locator(".feed .btn").First).ToBeVisibleAsync();
        await ShotAsync(page, $"{size}-{scheme}-notifications");
        await page.Keyboard.PressAsync("Escape");
        await Expect(panel).ToHaveCountAsync(0);

        await account.ClickAsync();
        var menu = page.Locator(".account-menu");
        await Expect(menu).ToBeVisibleAsync();
        var menuBox = (await menu.BoundingBoxAsync())!;
        line = (await alarm.BoundingBoxAsync())!;
        Assert.True(menuBox.Y >= line.Y + line.Height - 0.5, $"The account menu covers the alarm line: menu at {menuBox.Y}, line {line.Y}+{line.Height}.");
        Assert.True(menuBox.X >= 0 && menuBox.X + menuBox.Width <= viewport.Width + 0.5
            && menuBox.Y + menuBox.Height <= viewport.Height + 0.5, "The account menu leaves the screen.");
        await ShotAsync(page, $"{size}-{scheme}-account");
        await page.Keyboard.PressAsync("Escape");
        await Expect(menu).ToBeHiddenAsync();

        await page.Locator("#rs-search-button").ClickAsync();
        await Expect(page.Locator("#rs-search")).ToBeVisibleAsync();
        await ShotAsync(page, $"{size}-{scheme}-search");
        await page.Keyboard.PressAsync("Escape");
        await Expect(page.Locator("#rs-search")).ToBeHiddenAsync();
        await browser.AssertHealthyAsync();
    }

    private static async Task ShotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS") is { Length: > 0 } folder)
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"header-{name}.png") });
    }
}
