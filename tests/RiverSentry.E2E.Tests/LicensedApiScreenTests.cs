using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>An administrator creates a customer, gives it a webhook and revokes it, also on a narrow phone.</summary>
[Collection(SiteCollection.Name)]
public class LicensedApiScreenTests(SiteFixture site)
{
    private static readonly Viewport Narrow = new("narrow", 360, 740, true);

    [Theory]
    [InlineData("narrow")]
    [InlineData("desktop")]
    public async Task An_administrator_manages_a_licensed_client(string size)
    {
        var viewport = size == "narrow" ? Narrow : Viewport.Named(size);
        await using var browser = await site.OpenPageAsync(viewport, Role.Admin);
        var page = browser.Page;
        var name = $"E2E customer {size} with a rather long organisation name";

        await page.GotoAsync("/api-clients");
        await RoleScreenTests.Settled(page);
        await page.GetByRole(AriaRole.Button, new() { Name = "New client" }).ClickAsync();
        await page.GetByLabel("Customer name").FillAsync(name);
        await page.GetByLabel("Alarm events and webhooks").CheckAsync();
        await page.GetByRole(AriaRole.Group, new() { Name = "Families" }).GetByLabel(site.FamilyName).CheckAsync();
        await FitsAsync(browser);
        await page.GetByRole(AriaRole.Button, new() { Name = "Create and show key" }).ClickAsync();

        var key = page.GetByTestId("issued-key").Locator("input");
        await Expect(key).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("^rsk_"));
        var text = await key.InputValueAsync();
        await FitsAsync(browser);

        // The key works against the API, and is not shown again.
        using var api = new HttpClient { BaseAddress = new Uri(site.ApiUrl) };
        api.DefaultRequestHeaders.Authorization = new("ApiKey", text);
        Assert.True((await api.GetAsync("api/licensed/v1/events")).IsSuccessStatusCode);

        await page.GetByRole(AriaRole.Link, new() { Name = "Open the client" }).ClickAsync();
        await RoleScreenTests.Settled(page);
        await Expect(page.GetByTestId("issued-key")).ToHaveCountAsync(0);

        // An address inside the server's network is refused; a public one is accepted.
        await page.GetByLabel("New webhook address (https)").FillAsync("https://169.254.169.254/metadata");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add webhook" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Main).GetByRole(AriaRole.Alert)).ToContainTextAsync("public internet");
        var url = "https://93.184.215.14/a/rather/long/webhook/address/that/must/wrap/on/a/phone/screen";
        await page.GetByLabel("New webhook address (https)").FillAsync(url);
        await page.GetByRole(AriaRole.Button, new() { Name = "Add webhook" }).ClickAsync();
        await Expect(page.GetByTestId("issued-secret").Locator("input"))
            .ToHaveValueAsync(new System.Text.RegularExpressions.Regex("^whsec_"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Delivery log" }).ClickAsync();
        await Expect(page.GetByText("Nothing has been sent yet.")).ToBeVisibleAsync();
        await FitsAsync(browser);

        await page.GetByRole(AriaRole.Button, new() { Name = "Revoke client" }).ClickAsync();
        await FitsAsync(browser);
        await page.GetByRole(AriaRole.Alertdialog).GetByRole(AriaRole.Button, new() { Name = "Revoke" }).ClickAsync();
        await Expect(page.GetByText("Client revoked.")).ToBeVisibleAsync();
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await api.GetAsync("api/licensed/v1/me")).StatusCode);
    }

    private static async Task FitsAsync(SitePage browser)
    {
        await browser.AssertHealthyAsync();
        var layout = await browser.Page.EvaluateAsync<System.Text.Json.JsonElement>(RoleScreenTests.Measure);
        Assert.True(layout.GetProperty("wide").GetInt32() <= 1, "The page scrolls sideways.");
        Assert.Empty(layout.GetProperty("small").EnumerateArray().Select(s => s.GetString()));
    }
}
