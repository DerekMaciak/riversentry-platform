using System.Net;
using System.Text.Json;
using Microsoft.Playwright;
using RiverSentry.Web.Services.Auth;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>
/// What the website does for the platform app (?shell=mobile&amp;appv=2). The released app sends no
/// appv and is pinned by <see cref="AppBridgeTests"/> and <see cref="PageSmokeTests"/>.
/// </summary>
[Collection(SiteCollection.Name)]
public class PlatformAppTests(SiteFixture site)
{
    private const string App = "?shell=mobile&appv=2";

    [Theory]
    [InlineData("Sign in", "app://signin")]
    [InlineData("Create an account", "app://signup")]
    public async Task Signing_in_is_handed_to_the_app(string button, string expected)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Phone);
        await browser.Page.GotoAsync("/account" + App);

        await browser.Page.GetByRole(AriaRole.Button, new() { Name = button }).ClickAsync();

        Assert.Equal(expected, await browser.NextAppUrlAsync());
        await Expect(browser.Page.Locator("a[href*='auth/']")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task The_released_app_is_still_told_it_cannot_sign_in()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Phone);
        await browser.Page.GotoAsync("/account?shell=mobile");

        await Expect(browser.Page.GetByText("not available inside this version")).ToBeVisibleAsync();
        await Expect(browser.Page.GetByRole(AriaRole.Button, new() { Name = "Sign in" })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task More_lists_the_overview_and_about_and_links_stay_in_the_app()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Phone, Role.Admin);
        var page = browser.Page;
        await page.GotoAsync("/more" + App);

        foreach (var label in new[] { "Overview", "Locations", "Areas", "Families", "Maintenance", "Users & access", "Audit log", "Account" })
            await Expect(page.Locator("main a.row", new() { HasText = label })).ToBeVisibleAsync();

        await page.Locator("main button.row", new() { HasText = "About this app" }).ClickAsync();
        Assert.Equal("app://about", await browser.NextAppUrlAsync());

        await page.Locator("main a.row", new() { HasText = "Areas" }).ClickAsync();
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"/areas\?shell=mobile&appv=2$"));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/towers")]
    [InlineData("/alerts")]
    [InlineData("/more")]
    [InlineData("/account")]
    [InlineData("/maintenance")]
    public async Task App_pages_fit_a_360px_phone(string path)
    {
        await using var browser = await site.OpenPageAsync(new Viewport("small phone", 360, 740, true));
        await browser.Page.GotoAsync(path + App);
        await RoleScreenTests.Settled(browser.Page);

        var layout = await browser.Page.EvaluateAsync<JsonElement>(RoleScreenTests.Measure);
        Assert.InRange(layout.GetProperty("wide").GetInt32(), 0, 1);
        await browser.AssertHealthyAsync();
    }

    [Fact]
    public async Task A_page_still_starting_says_status_is_not_known()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Phone);
        await browser.Page.RouteAsync("**/_framework/blazor.web.js*", route => route.AbortAsync());
        await browser.Page.GotoAsync("/towers" + App);

        await Expect(browser.Page.Locator("#rs-starting")).ToHaveTextAsync("Loading… Tower status is not known yet.");
    }

    [Fact]
    public async Task The_starting_line_goes_when_the_page_is_drawn()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Phone);
        await browser.Page.GotoAsync("/towers" + App);
        await RoleScreenTests.Settled(browser.Page);

        await Expect(browser.Page.Locator("#rs-starting")).ToBeHiddenAsync();
    }

    private HttpClient Client(out CookieContainer cookies)
    {
        cookies = new CookieContainer();
        return new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = cookies })
        {
            BaseAddress = new Uri(site.WebUrl)
        };
    }

    private async Task<string> CodeAsync(HttpClient http, SiteFixture.Person person)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/auth/app/code");
        request.Headers.Add("X-Test-User", person.Id);
        request.Headers.Add("X-Test-Email", person.Email);
        using var response = await http.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("code").GetString()!;
    }

    private static async Task<HttpResponseMessage> RedeemAsync(HttpClient http, string? code, string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (code is not null) request.Headers.Add(AppHandOff.CodeHeader, code);
        return await http.SendAsync(request);
    }

    [Fact]
    public async Task A_code_signs_the_web_view_in_once()
    {
        const string open = "/auth/app/open?returnUrl=%2Faccount%3Fshell%3Dmobile%26appv%3D2";
        using var app = Client(out _);
        var code = await CodeAsync(app, site.People[Role.Viewer]);

        using var view = Client(out var cookies);
        using var first = await RedeemAsync(view, code, open);
        Assert.Equal("/account?shell=mobile&appv=2", first.Headers.Location!.OriginalString);
        Assert.Contains(cookies.GetAllCookies().Cast<System.Net.Cookie>(), c => c.Name.StartsWith("RiverSentry.SignIn"));

        using var other = Client(out var none);
        using var again = await RedeemAsync(other, code, open);
        Assert.Contains("notice=failed", again.Headers.Location!.OriginalString);
        Assert.Empty(none.GetAllCookies());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-code")]
    public async Task No_cookie_without_a_code_in_the_header(string? code)
    {
        using var app = Client(out var cookies);
        var real = await CodeAsync(app, site.People[Role.Viewer]);

        // The code in the address, as a link could carry it, is not accepted.
        using var response = await RedeemAsync(app, code, $"/auth/app/open?code={real}");

        Assert.Contains("notice=failed", response.Headers.Location!.OriginalString);
        Assert.Empty(cookies.GetAllCookies());
    }

    [Fact]
    public async Task A_code_is_not_given_to_somebody_the_api_does_not_know()
    {
        using var app = Client(out _);
        using var response = await app.PostAsync("/auth/app/code", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_return_address_elsewhere_is_ignored()
    {
        using var app = Client(out _);
        var code = await CodeAsync(app, site.People[Role.Viewer]);

        using var response = await RedeemAsync(app, code, "/auth/app/open?returnUrl=%2F%2Fevil.example");

        Assert.Equal("/", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public void A_code_ends_after_a_minute()
    {
        var clock = new Clock();
        var codes = new HandOffCodes(clock);
        var code = codes.Issue(new PendingSignIn([], null, clock.Now.AddHours(1)))!;

        clock.Now += HandOffCodes.Lifetime;

        Assert.Null(codes.Redeem(code));
    }

    [Fact]
    public void The_expiry_of_a_token_is_read()
    {
        static string Part(string json) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_900_000_000),
            AppHandOff.ExpiryOf($"{Part("{}")}.{Part("""{"exp":1900000000}""")}.sig"));
        Assert.Null(AppHandOff.ExpiryOf("not-a-token"));
        Assert.Null(AppHandOff.ExpiryOf("a.b.c"));
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
