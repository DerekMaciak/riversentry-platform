using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>Light and dark: the device's setting, the sun button, the apps, and contrast in both.</summary>
[Collection(SiteCollection.Name)]
public class ThemeScreenTests(SiteFixture site)
{
    private const string Theme = "() => document.documentElement.dataset.theme";
    private const string Dark = "rgb(22, 27, 34)";
    private const string Light = "rgb(255, 255, 255)";

    private static async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(path);
        await RoleScreenTests.Settled(page);
    }

    private static Task BeAsync(IPage page, string theme) =>
        page.WaitForFunctionAsync("t => document.documentElement.dataset.theme === t", theme);

    private static async Task ShotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS") is { Length: > 0 } folder)
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"theme-{name}.png") });
    }

    [Fact]
    public async Task The_website_follows_the_device_and_the_sun_button_overrides_it()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named("desktop"), scheme: ColorScheme.Light);
        var page = browser.Page;
        var sun = page.GetByRole(AriaRole.Button, new() { Name = "Switch between dark and light" }).First;
        await OpenAsync(page, "/towers");
        Assert.Equal("light", await page.EvaluateAsync<string>(Theme));

        // The device changes while the page is open.
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await BeAsync(page, "dark");

        // A choice against the device is kept, through a reload.
        await sun.ClickAsync();
        await BeAsync(page, "light");
        await OpenAsync(page, "/towers");
        Assert.Equal("light", await page.EvaluateAsync<string>(Theme));

        // Choosing what the device says goes back to following it.
        await sun.ClickAsync();
        await BeAsync(page, "dark");
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await BeAsync(page, "light");
    }

    [Theory]
    [InlineData("/towers?shell=mobile&appv=2", "light")]
    [InlineData("/alerts?shell=mobile", "dark")]
    [InlineData("/?shell=mobile", "dark")]
    public async Task In_the_apps_only_the_platform_app_follows_a_light_device(string path, string theme)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Phone, scheme: ColorScheme.Light);
        var page = browser.Page;
        await page.AddInitScriptAsync("localStorage.setItem('rs-theme', 'light')");
        await OpenAsync(page, path);

        Assert.Equal(theme, await page.EvaluateAsync<string>(Theme));
    }

    [Theory]
    [InlineData(ColorScheme.Light)]
    [InlineData(ColorScheme.Dark)]
    public async Task The_new_controls_are_readable_and_follow_a_change_without_reloading(ColorScheme scheme)
    {
        var (name, surface) = scheme == ColorScheme.Light ? ("light", Light) : ("dark", Dark);
        var (other, otherSurface) = scheme == ColorScheme.Light ? (ColorScheme.Dark, Dark) : (ColorScheme.Light, Light);
        await using var browser = await site.OpenPageAsync(Viewport.Named("desktop"), Role.Admin, scheme: scheme);
        var page = browser.Page;

        async Task BothAsync(string selector, string what)
        {
            var part = page.Locator(selector).First;
            await Expect(part).ToHaveCSSAsync("background-color", surface);
            await ShotAsync(page, $"{what}-{name}");
            await Accessibility.AssertAsync(page, $"{what}, {name}");
            await page.EmulateMediaAsync(new() { ColorScheme = other });
            await Expect(part).ToHaveCSSAsync("background-color", otherSurface);
            await page.EmulateMediaAsync(new() { ColorScheme = scheme });
            await Expect(part).ToHaveCSSAsync("background-color", surface);
        }

        await OpenAsync(page, "/");
        await BothAsync(".nav-rail", "overview");
        await page.GetByRole(AriaRole.Button, new() { Name = "Account menu" }).ClickAsync();
        await BothAsync("#rs-account-menu", "account-menu");
        await page.Keyboard.PressAsync("Escape");
        await page.Keyboard.PressAsync("Control+k");
        await BothAsync("#rs-search", "search");
        await page.Keyboard.PressAsync("Escape");

        await OpenAsync(page, "/admin/towers");
        await Expect(page.Locator(".rs-mud .mud-table-row").Nth(1)).ToBeVisibleAsync();
        await BothAsync(".rs-mud .mud-table", "grid");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Edit ") }).First.ClickAsync();
        await BothAsync(".rs-mud .mud-dialog", "edit-dialog");
        await page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^History ") }).First.ClickAsync();
        await Expect(page.Locator(".rs-history")).ToBeVisibleAsync();
        await BothAsync(".rs-mud .mud-dialog", "history");
    }

    [Theory]
    [InlineData(ColorScheme.Light)]
    [InlineData(ColorScheme.Dark)]
    public async Task Every_page_passes_the_automatic_accessibility_checks(ColorScheme scheme)
    {
        string[] paths =
        [
            "/", "/monitor", "/towers", "/map", "/river-map", "/alerts", "/events", "/families", "/locations", "/areas",
            "/triggers", "/maintenance", "/towers/register", "/device-types", "/remote", "/tower-keys",
            "/phone-credentials", "/notifications", "/following", "/users", "/api-clients", "/audit", "/account", "/more",
            $"/device/{site.PrivateDeviceId}", $"/towers/{site.PrivateDeviceId}/edit",
            "/admin", "/admin/towers", "/admin/users", "/admin/families", "/admin/areas", "/admin/device-types",
            "/admin/api-clients", "/admin/audit"
        ];
        await using var browser = await site.OpenPageAsync(Viewport.Named("desktop"), Role.Admin, scheme: scheme);
        var page = browser.Page;
        var found = new List<string>();
        foreach (var path in paths)
        {
            await OpenAsync(page, path);
            if (path.StartsWith("/admin/")) await Expect(page.Locator(".rs-mud .mud-table-root")).ToBeVisibleAsync();
            found.AddRange((await Accessibility.ViolationsAsync(page)).Select(v => $"{path}: {v}"));
        }

        Assert.True(found.Count == 0, string.Join("\n", found));
    }
}
