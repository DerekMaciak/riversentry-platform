using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>Applications and modules: the rail, the phone drawer, the module search and the alarm line.</summary>
[Collection(SiteCollection.Name)]
public class NavScreenTests(SiteFixture site)
{
    private static ILocator Rail(IPage page) => page.GetByRole(AriaRole.Navigation, new() { Name = "Applications" });
    private static ILocator App(IPage page, string name) => Rail(page).GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
    private static ILocator Pane(IPage page, string app) => page.GetByRole(AriaRole.Group, new() { Name = $"{app} modules" });
    private static ILocator Link(ILocator within, string name) => within.GetByRole(AriaRole.Link, new() { Name = name, Exact = true });
    private static ILocator Keep(IPage page) => Rail(page).GetByRole(AriaRole.Button, new() { Name = "Keep modules open" });
    private static ILocator Filter(ILocator within) => within.GetByRole(AriaRole.Textbox, new() { Name = "Filter modules" });

    private static async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(path);
        await RoleScreenTests.Settled(page);
    }

    private static async Task ShotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS") is { Length: > 0 } folder)
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"nav-{name}.png") });
    }

    private static async Task FitsAsync(IPage page)
    {
        var layout = await page.EvaluateAsync<System.Text.Json.JsonElement>(RoleScreenTests.Measure);
        Assert.True(layout.GetProperty("wide").GetInt32() <= 1, "The page scrolls sideways.");
        Assert.Empty(layout.GetProperty("small").EnumerateArray().Select(s => s.GetString()));
    }

    [Fact]
    public async Task Docked_modules_stay_open_and_the_choice_is_remembered()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named("desktop"), Role.Admin);
        var page = browser.Page;
        await OpenAsync(page, "/towers");

        // Wide screens start docked, on the application of the page.
        await Expect(App(page, "Towers")).ToHaveAttributeAsync("aria-current", "true");
        await Expect(App(page, "Towers")).ToHaveAttributeAsync("aria-expanded", "true");
        await Expect(Link(Pane(page, "Towers"), "Towers")).ToHaveAttributeAsync("aria-current", "page");
        await App(page, "Administration").ClickAsync();
        await Expect(Link(Pane(page, "Administration"), "Audit log")).ToBeVisibleAsync();
        await Expect(Pane(page, "Towers")).ToBeHiddenAsync();
        await ShotAsync(page, "docked");
        await FitsAsync(page);
        await Accessibility.AssertAsync(page, "docked, dark", ".nav-rail");

        // Unpinned: the pane goes, the focus stays on the application, and it is still so after a reload.
        await Keep(page).ClickAsync();
        await Expect(Pane(page, "Administration")).ToBeHiddenAsync();
        await Expect(Keep(page)).ToBeFocusedAsync();
        await Expect(Keep(page)).ToHaveAttributeAsync("aria-pressed", "false");
        await OpenAsync(page, "/towers");
        await Expect(App(page, "Towers")).ToHaveAttributeAsync("aria-current", "true");
        await Expect(Pane(page, "Towers")).ToBeHiddenAsync();
        await browser.AssertHealthyAsync();
    }

    [Fact]
    public async Task Fly_out_modules_work_from_the_keyboard_and_close()
    {
        await using var browser = await site.OpenPageAsync(new Viewport("tablet", 900, 800, false), Role.Admin);
        var page = browser.Page;
        await OpenAsync(page, "/towers");
        await Expect(Pane(page, "Towers")).ToBeHiddenAsync();

        await App(page, "Monitoring").FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(Pane(page, "Monitoring")).ToBeVisibleAsync();
        await ShotAsync(page, "flyout");
        await FitsAsync(page);
        await Accessibility.AssertAsync(page, "fly-out, dark", ".nav-rail");
        await page.Keyboard.PressAsync("Tab");
        await Expect(Filter(Pane(page, "Monitoring"))).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Expect(Link(Pane(page, "Monitoring"), "Overview")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Expect(Pane(page, "Monitoring")).ToBeHiddenAsync();
        await Expect(App(page, "Monitoring")).ToBeFocusedAsync();

        // Outside click, then following a link.
        await App(page, "Control").ClickAsync();
        await page.Mouse.ClickAsync(800, 500);
        await Expect(Pane(page, "Control")).ToBeHiddenAsync();
        await App(page, "Monitoring").ClickAsync();
        await Link(Pane(page, "Monitoring"), "Map").ClickAsync();
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/map$"));
        await Expect(Pane(page, "Monitoring")).ToBeHiddenAsync();

        // Pinning from the fly-out docks it.
        await App(page, "Notifications").ClickAsync();
        await Keep(page).ClickAsync();
        await Expect(Keep(page)).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(Pane(page, "Notifications")).ToBeVisibleAsync();
        await browser.AssertHealthyAsync();
    }

    // The rail names that do not fit whole, on one line: "name: its width > the room for it".
    private const string ClippedRailNames = """
        () => {
            const rail = document.querySelector('.nav-rail');
            const clipped = [...rail.querySelectorAll('.app-button span')]
                .map(s => ({ s, wide: s.getBoundingClientRect().width, room: s.parentElement.clientWidth,
                    lines: s.getClientRects().length && Math.round(s.getBoundingClientRect().height / parseFloat(getComputedStyle(s).lineHeight)) }))
                .filter(x => x.wide > x.room || x.lines > 1)
                .map(x => `${x.s.textContent}: ${Math.ceil(x.wide)}px > ${x.room}px, ${x.lines} line(s)`);
            if (rail.scrollWidth > rail.clientWidth) clipped.push(`rail scrolls sideways by ${rail.scrollWidth - rail.clientWidth}px`);
            return clipped;
        }
        """;

    // The rail names its own fonts, so a font set on the page alone would not reach them: this one wins.
    private const string Verdana = "*, *::before { font-family: Verdana, 'DejaVu Sans', sans-serif !important; }";

    // Short windows give the rail a scroll bar, which takes from its width.
    [Theory]
    [InlineData(1280, 800)]
    [InlineData(700, 800)]
    [InlineData(1280, 360)]
    public async Task Every_rail_name_is_whole_in_a_wide_font(int width, int height)
    {
        await using var browser = await site.OpenPageAsync(new Viewport("rail", width, height, false), Role.Admin);
        var page = browser.Page;
        // Where you are is bold, so the longest name is tried as the current one.
        await OpenAsync(page, "/admin");
        await Expect(App(page, "Administration")).ToHaveAttributeAsync("aria-current", "true");
        await Expect(Rail(page).Locator(".app-button")).ToHaveCountAsync(5);
        await page.AddStyleTagAsync(new() { Content = Verdana });
        await ShotAsync(page, $"rail-wide-font-{width}x{height}");
        Assert.Empty(await page.EvaluateAsync<string[]>(ClippedRailNames));
        await FitsAsync(page);
        await browser.AssertHealthyAsync();
    }

    [Fact]
    public async Task Modules_are_filtered_and_the_rail_names_stay_whole_in_both_themes()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named("desktop"), Role.Admin);
        var page = browser.Page;
        await OpenAsync(page, "/towers");
        var towers = Pane(page, "Towers");

        await Filter(towers).FillAsync("county");
        await Expect(towers.GetByRole(AriaRole.Link)).ToHaveTextAsync(["Areas"]);
        await Filter(towers).FillAsync("zzz");
        await Expect(towers).ToContainTextAsync("No module matches.");
        await Filter(towers).FillAsync("");
        await Expect(towers.GetByRole(AriaRole.Link).First).ToHaveTextAsync("Towers");
        await ShotAsync(page, "rail-dark");
        await FitsAsync(page);
        await Accessibility.AssertAsync(page, "rail and pane, dark", ".nav-rail");

        Assert.Empty(await page.EvaluateAsync<string[]>(ClippedRailNames));

        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await page.WaitForFunctionAsync("() => document.documentElement.dataset.theme === 'light'");
        await ShotAsync(page, "rail-light");
        await Accessibility.AssertAsync(page, "rail and pane, light", ".nav-rail");
        await browser.AssertHealthyAsync();
    }

    [Fact]
    public async Task The_phone_drawer_filters_too()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named("phone"), Role.Admin);
        var page = browser.Page;
        await OpenAsync(page, "/towers");
        await page.GetByRole(AriaRole.Button, new() { Name = "Menu", Exact = true }).ClickAsync();
        var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Menu" });

        await Filter(drawer).FillAsync("who did");
        await Expect(drawer.GetByRole(AriaRole.Link)).ToHaveTextAsync(["Audit log"]);
        await ShotAsync(page, "drawer-filtered");
        await FitsAsync(page);
        await Accessibility.AssertAsync(page, "filtered drawer", "#rs-drawer");
        await browser.AssertHealthyAsync();
    }

    [Theory]
    [InlineData(Role.SignedOut, "Monitoring,Towers")]
    [InlineData(Role.Viewer, "Monitoring,Towers,Notifications")]
    [InlineData(Role.Admin, "Monitoring,Towers,Control,Notifications,Administration")]
    public async Task Only_applications_with_something_in_them_are_shown(Role role, string apps)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named("desktop"), role);
        await OpenAsync(browser.Page, "/");

        await Expect(Rail(browser.Page).Locator(".app-button")).ToHaveTextAsync(apps.Split(','));
    }

    [Fact]
    public async Task A_phone_has_a_drawer_of_applications_and_modules()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named("phone"), Role.Admin);
        var page = browser.Page;
        await OpenAsync(page, "/towers");

        await Expect(Rail(page)).ToBeHiddenAsync();
        await Expect(page.Locator("nav.tabs")).ToHaveCountAsync(0);
        await FitsAsync(page);
        var menu = page.GetByRole(AriaRole.Button, new() { Name = "Menu", Exact = true });
        await menu.ClickAsync();
        var drawer = page.GetByRole(AriaRole.Dialog, new() { Name = "Menu" });
        await Expect(drawer).ToBeVisibleAsync();
        foreach (var heading in new[] { "Monitoring", "Towers", "Control", "Notifications", "Administration" })
            await Expect(drawer.GetByRole(AriaRole.Heading, new() { Name = heading })).ToBeVisibleAsync();
        await Expect(Link(drawer, "Towers")).ToHaveAttributeAsync("aria-current", "page");
        await ShotAsync(page, "drawer");
        await FitsAsync(page);
        await Accessibility.AssertAsync(page, "drawer, dark", "#rs-drawer");

        await page.Keyboard.PressAsync("Escape");
        await Expect(drawer).ToBeHiddenAsync();
        await Expect(menu).ToBeFocusedAsync();
        await menu.ClickAsync();
        await page.Mouse.ClickAsync(380, 400);
        await Expect(drawer).ToBeHiddenAsync();
        await menu.ClickAsync();
        await Link(drawer, "Families").ClickAsync();
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/families$"));
        await Expect(drawer).ToBeHiddenAsync();
        await browser.AssertHealthyAsync();
    }

    [Theory]
    [InlineData("desktop")]
    [InlineData("phone")]
    public async Task Search_finds_a_module_by_another_name(string size)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named(size), Role.Admin);
        var page = browser.Page;
        await OpenAsync(page, "/");

        await page.Keyboard.PressAsync("Control+k");
        var box = page.GetByRole(AriaRole.Combobox, new() { Name = "Find a module" });
        await Expect(box).ToBeFocusedAsync();
        await box.FillAsync("third party");
        await Expect(page.Locator("#rs-search").GetByRole(AriaRole.Option)).ToHaveCountAsync(1);
        await Expect(page.Locator("#rs-search").GetByRole(AriaRole.Option)).ToContainTextAsync("Licensed clients");
        await box.FillAsync("tow");
        await Expect(page.Locator("#rs-search").GetByRole(AriaRole.Option).First).ToContainTextAsync("Towers");
        await page.Keyboard.PressAsync("ArrowDown");
        await Expect(page.Locator("#rs-search").GetByRole(AriaRole.Option).Nth(1)).ToHaveAttributeAsync("aria-selected", "true");
        await ShotAsync(page, $"search-{size}");
        await Accessibility.AssertAsync(page, "search, dark", "#rs-search");
        await page.Keyboard.PressAsync("Escape");
        await Expect(box).ToBeHiddenAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Search modules" }).ClickAsync();
        await box.FillAsync("who did what");
        await Expect(page.Locator("#rs-search").GetByRole(AriaRole.Option)).ToHaveCountAsync(1);
        await box.PressAsync("Enter");
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/audit$"));
        await Expect(box).ToBeHiddenAsync();
        await browser.AssertHealthyAsync();
    }

    [Fact]
    public async Task Search_offers_only_what_the_person_may_open()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named("desktop"));
        var page = browser.Page;
        await OpenAsync(page, "/");

        await page.Keyboard.PressAsync("Control+k");
        await page.GetByRole(AriaRole.Combobox).FillAsync("licensed");
        await Expect(page.Locator("#rs-search").GetByRole(AriaRole.Option)).ToHaveCountAsync(0);
        await Expect(page.GetByText("No module matches.")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData("desktop", "/locations")]
    [InlineData("phone", "/account")]
    [InlineData("desktop", "/admin/towers")]
    public async Task An_active_alarm_is_in_the_header_of_every_page(string size, string path)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named(size), Role.Admin);
        var page = browser.Page;
        await OpenAsync(page, path);

        var alarm = page.GetByRole(AriaRole.Banner).GetByRole(AriaRole.Alert);
        await Expect(alarm).ToContainTextAsync("FLOOD ALARM");
        await Expect(alarm).ToBeInViewportAsync();
        await ShotAsync(page, $"alarm-{size}{path.Replace('/', '-')}");
        await alarm.ClickAsync();
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/alarms$"));
    }

    [Fact]
    public async Task A_failed_alarm_check_is_not_shown_as_all_clear()
    {
        using var web = await site.StartCutOffWebAsync();
        await using var browser = await site.OpenPageAsync(Viewport.Named("phone"), baseUrl: web.BaseUrl);
        await browser.Page.GotoAsync("/account");

        await Expect(browser.Page.GetByRole(AriaRole.Banner)).ToContainTextAsync("Alarm status could not be checked");
    }
}
