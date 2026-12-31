using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>The account menu at the top right of the website; the app's own header has none.</summary>
[Collection(SiteCollection.Name)]
public class AccountMenuScreenTests(SiteFixture site)
{
    private static ILocator Opener(IPage page) => page.GetByRole(AriaRole.Button, new() { Name = "Account menu for E2E Owner" });
    private static ILocator Menu(IPage page) => page.GetByRole(AriaRole.Group, new() { Name = "Your account" });

    private static async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(path);
        await RoleScreenTests.Settled(page);
    }

    private static async Task ShotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS") is { Length: > 0 } folder)
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"account-menu-{name}.png") });
    }

    [Theory]
    [InlineData("phone", false)]
    [InlineData("desktop", true)]
    public async Task The_menu_shows_who_is_signed_in_and_closes_as_expected(string size, bool named)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named(size), Role.Owner);
        var page = browser.Page;
        await OpenAsync(page, "/towers");

        await Expect(Opener(page).Locator(".avatar")).ToHaveAttributeAsync("data-initials", "EO");
        await Expect(Opener(page).Locator(".account-name")).ToBeVisibleAsync(new() { Visible = named });
        await Expect(Menu(page)).ToBeHiddenAsync();

        // Keyboard: opens with Enter, the next Tab goes into the menu, Escape closes and gives the focus back.
        await Opener(page).FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(Menu(page)).ToBeVisibleAsync();
        await Expect(Menu(page)).ToContainTextAsync("E2E Owner");
        await Expect(Menu(page)).ToContainTextAsync("owner@example.test");
        await Expect(Menu(page).Locator(".muted")).ToHaveTextAsync("Owner");
        await ShotAsync(page, size);
        var layout = await page.EvaluateAsync<System.Text.Json.JsonElement>(RoleScreenTests.Measure);
        Assert.True(layout.GetProperty("wide").GetInt32() <= 1, "The page scrolls sideways.");
        Assert.Empty(layout.GetProperty("small").EnumerateArray().Select(s => s.GetString()));
        await page.Keyboard.PressAsync("Tab");
        await Expect(Menu(page).GetByRole(AriaRole.Link, new() { Name = "Account" })).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Expect(Menu(page)).ToBeHiddenAsync();
        await Expect(Opener(page)).ToBeFocusedAsync();

        // A click outside.
        await Opener(page).ClickAsync();
        await Expect(Menu(page)).ToBeVisibleAsync();
        await page.Mouse.ClickAsync(5, 300);
        await Expect(Menu(page)).ToBeHiddenAsync();

        // Following a link, and going back with the menu open.
        await OpenAsync(page, "/towers");
        await Opener(page).ClickAsync();
        await Menu(page).GetByRole(AriaRole.Link, new() { Name = "Notifications" }).ClickAsync();
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/notifications$"));
        await Expect(Menu(page)).ToBeHiddenAsync();
        await Opener(page).ClickAsync();
        await Expect(Menu(page)).ToBeVisibleAsync();
        await page.GoBackAsync();
        await Expect(Menu(page)).ToBeHiddenAsync();
        await browser.AssertHealthyAsync();

        await Opener(page).ClickAsync();
        await Menu(page).GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
        await Expect(page.GetByText("You are signed out.")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Banner).GetByRole(AriaRole.Link, new() { Name = "Sign in" })).ToBeVisibleAsync();
        await Expect(Opener(page)).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData("phone")]
    [InlineData("desktop")]
    public async Task Signed_out_there_is_a_sign_in_button_that_comes_back_to_the_page(string size)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named(size));
        var page = browser.Page;
        await OpenAsync(page, "/towers");

        var signIn = page.GetByRole(AriaRole.Banner).GetByRole(AriaRole.Link, new() { Name = "Sign in" });
        await Expect(signIn).ToHaveAttributeAsync("href", "auth/sign-in?returnUrl=%2Ftowers");
        await Expect(page.Locator(".account-button")).ToHaveCountAsync(0);
        await ShotAsync(page, $"signed-out-{size}");
        await browser.AssertHealthyAsync();
    }

    [Fact]
    public async Task The_app_header_is_unchanged()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Phone, Role.Owner);
        var page = browser.Page;
        await OpenAsync(page, "/towers?shell=mobile");

        await Expect(page.Locator(".account-button, .account-signin, #rs-account-menu")).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Menu", Exact = true })).ToBeVisibleAsync();
    }
}
