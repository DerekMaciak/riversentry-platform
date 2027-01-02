using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>
/// The Help and Ask buttons in the top bar and the one panel they show and hide.
/// Set RIVERSENTRY_E2E_SCREENSHOTS to a folder outside the repository to keep pictures.
/// </summary>
[Collection(SiteCollection.Name)]
public class HelpPanelScreenTests(SiteFixture site)
{
    private static ILocator Button(IPage page, string name) => page.Locator($"header [data-help-tab='{name}']");

    private static async Task ShotAsync(IPage page, string name)
    {
        var folder = Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS");
        if (string.IsNullOrWhiteSpace(folder)) return;
        Directory.CreateDirectory(folder);
        await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"help-{name}.png") });
    }

    [Theory]
    [InlineData("phone", ColorScheme.Dark)]
    [InlineData("tablet", ColorScheme.Light)]
    [InlineData("desktop", ColorScheme.Dark)]
    [InlineData("desktop", ColorScheme.Light)]
    public async Task A_visitor_opens_help_from_the_top_bar_and_the_alarm_line_stays_in_sight(string size, ColorScheme scheme)
    {
        var viewport = Viewport.Named(size);
        await using var browser = await site.OpenPageAsync(viewport, scheme: scheme);
        var page = browser.Page;
        await page.GotoAsync("/towers");
        await RoleScreenTests.Settled(page);
        var help = Button(page, "help");
        var panel = page.Locator("#rs-help");
        await Expect(Button(page, "ask")).ToHaveCountAsync(0);
        await Expect(panel).ToBeHiddenAsync();
        await Expect(help).ToHaveAttributeAsync("aria-expanded", "false");

        await help.ClickAsync();
        await Expect(panel).ToBeVisibleAsync();
        await Expect(help).ToHaveAttributeAsync("aria-expanded", "true");
        await Expect(panel.Locator("h3.help-title")).ToHaveTextAsync("Tower list");
        var alarm = (await page.Locator(".header-alarm").BoundingBoxAsync())!;
        var box = (await panel.BoundingBoxAsync())!;
        Assert.True(box.Y >= alarm.Y + alarm.Height - 0.5, "The panel covers the alarm line.");
        if (viewport.Width >= 1100)
        {
            var content = (await page.Locator("main h1").First.BoundingBoxAsync())!;
            var main = await page.EvaluateAsync<double>("document.querySelector('main').getBoundingClientRect().right");
            Assert.True(main <= box.X + 0.5 && content.X < box.X, $"The page does not make room: {main} > {box.X}");
        }
        await Accessibility.AssertAsync(page, $"help panel {size} {scheme}");
        await ShotAsync(page, $"{size}-{scheme}");

        await page.Keyboard.PressAsync("Escape");
        await Expect(panel).ToBeHiddenAsync();
        await Expect(help).ToBeFocusedAsync();

        // The same button closes it too.
        await help.ClickAsync();
        await Expect(panel).ToBeVisibleAsync();
        await help.ClickAsync();
        await Expect(panel).ToBeHiddenAsync();
    }

    [Fact]
    public async Task A_visitor_searches_only_the_public_topics()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Desktop);
        var page = browser.Page;
        await page.GotoAsync("/help");
        await RoleScreenTests.Settled(page);
        await Expect(page.Locator(".help-list a", new() { HasText = "Audit log" })).ToHaveCountAsync(0);
        await page.GetByLabel("Search help").FillAsync("unknown");
        await page.Locator(".help-list a", new() { HasText = "Why is my tower Unknown?" }).ClickAsync();
        await Expect(page.Locator(".help-topic h2")).ToHaveTextAsync("Why is my tower Unknown?");
        await page.GotoAsync("/help?topic=audit");
        await Expect(page.GetByText("That topic was not found")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task With_no_assistant_the_site_says_so_and_carries_on()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Desktop, Role.Owner);
        var page = browser.Page;
        await page.GotoAsync("/towers");
        await RoleScreenTests.Settled(page);
        await Button(page, "ask").ClickAsync();
        await Expect(page.Locator("#rs-help")).ToContainTextAsync("The assistant is not available");
        await Button(page, "help").ClickAsync();
        await Expect(Button(page, "ask")).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(page.Locator("#rs-help h3.help-title")).ToHaveTextAsync("Tower list");
    }

    [Theory]
    [InlineData("phone")]
    [InlineData("desktop")]
    public async Task A_change_asked_for_is_made_only_by_the_confirm_button(string size)
    {
        var store = Path.Combine(Path.GetTempPath(), $"assistant-e2e-{Guid.NewGuid():N}.db");
        var (web, assistant) = await site.StartWithAssistantAsync(store);
        using var first = web;
        using var second = assistant;
        await using var browser = await site.OpenPageAsync(Viewport.Named(size), Role.Owner, web.BaseUrl);
        var page = browser.Page;
        await page.GotoAsync("/towers");
        await RoleScreenTests.Settled(page);
        await Button(page, "ask").ClickAsync();
        await Expect(page.Locator("#rs-help")).ToContainTextAsync("not an AI");
        var name = $"Renamed {size}";
        var before = await site.DbAsync(db => Task.FromResult(db.Devices.Single(d => d.Id == site.PrivateDeviceId).Name));
        await page.Locator("#rs-ask").FillAsync(
            $"/tool edit_tower {{\"towerId\":\"{site.PrivateDeviceId}\",\"name\":\"{name}\"}}");
        // Enter sends, as in other chats; a phone has the button.
        if (size == "phone") await page.GetByRole(AriaRole.Button, new() { Name = "Send" }).ClickAsync();
        else await page.Locator("#rs-ask").PressAsync("Enter");

        var card = page.Locator(".chat-action");
        await Expect(card).ToContainTextAsync(name);
        await Accessibility.AssertAsync(page, $"card {size}", "#rs-help");
        await ShotAsync(page, $"card-{size}");
        Assert.Equal(before, await site.DbAsync(db => Task.FromResult(db.Devices.Single(d => d.Id == site.PrivateDeviceId).Name)));

        await card.GetByRole(AriaRole.Button, new() { Name = "Confirm" }).ClickAsync();
        await Expect(card).ToContainTextAsync("done");
        Assert.Equal(name, await site.DbAsync(db => Task.FromResult(db.Devices.Single(d => d.Id == site.PrivateDeviceId).Name)));
        // Other tests look this tower up by name.
        await site.DbAsync(db =>
        {
            db.Devices.Single(d => d.Id == site.PrivateDeviceId).Name = before;
            return db.SaveChangesAsync();
        });
    }
}
