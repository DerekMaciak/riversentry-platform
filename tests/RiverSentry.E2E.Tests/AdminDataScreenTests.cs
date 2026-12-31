using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using RiverSentry.Domain.Entities;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>
/// The data tables: an administrator finds a record, edits it, sees its history, and is refused a stale save;
/// a licensed client is changed only after a confirmation. On a narrow phone and a desktop.
/// Set RIVERSENTRY_E2E_SCREENSHOTS to a folder outside the repository to keep pictures.
/// </summary>
[Collection(SiteCollection.Name)]
public class AdminDataScreenTests(SiteFixture site)
{
    private static readonly Viewport Narrow = new("narrow", 360, 740, true);

    private static Viewport Sized(string size) => size == "narrow" ? Narrow : Viewport.Named(size);

    private static async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(path);
        await RoleScreenTests.Settled(page);
    }

    private static async Task ShotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS") is { Length: > 0 } folder)
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"data-{name}.png") });
    }

    private static async Task FitsAsync(SitePage browser)
    {
        await browser.AssertHealthyAsync();
        // A dialog grows from 90% to full size as it opens: measured part way, its buttons read as too small.
        await browser.Page.WaitForFunctionAsync(
            "() => document.getAnimations().every(a => a.playState !== 'running' || a.effect.getComputedTiming().endTime === Infinity)");
        var layout = await browser.Page.EvaluateAsync<System.Text.Json.JsonElement>(RoleScreenTests.Measure);
        Assert.True(layout.GetProperty("wide").GetInt32() <= 1, "The page scrolls sideways.");
        var small = string.Join("\n", layout.GetProperty("small").EnumerateArray().Select(s => s.GetString()));
        Assert.True(small.Length == 0, $"Small controls on {browser.Page.Url}:\n{small}");
    }

    [Theory]
    [InlineData("narrow")]
    [InlineData("desktop")]
    public async Task A_record_is_searched_edited_and_its_history_read(string size)
    {
        var id = Guid.NewGuid();
        var name = $"Zq table area {size}";
        await site.DbAsync(db =>
        {
            db.Areas.Add(new Area { Id = id, Name = name });
            return db.SaveChangesAsync();
        });
        await using var browser = await site.OpenPageAsync(Sized(size), Role.Admin);
        var page = browser.Page;
        await OpenAsync(page, "/admin/areas");

        await page.GetByLabel("Search", new() { Exact = true }).FillAsync(name);
        await Expect(page.GetByTestId("total")).ToHaveTextAsync("1 record");
        await FitsAsync(browser);
        await ShotAsync(page, $"{size}-list");

        await page.GetByRole(AriaRole.Button, new() { Name = $"Edit {name}" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        // An empty name is stopped before it is sent.
        await dialog.GetByLabel("Name").FillAsync("");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(dialog.GetByText("Correct the marked fields.")).ToBeVisibleAsync();
        await dialog.GetByLabel("Name").FillAsync(name);
        await dialog.GetByLabel("Description").FillAsync("Changed in the browser");
        await FitsAsync(browser);
        await ShotAsync(page, $"{size}-edit");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(page.GetByText("Saved.")).ToBeVisibleAsync(new() { Timeout = 20_000 });
        await Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);

        await page.GetByRole(AriaRole.Button, new() { Name = $"History of {name}" }).ClickAsync();
        await Expect(dialog.GetByRole(AriaRole.Cell, new() { Name = "Changed in the browser" })).ToBeVisibleAsync();
        await Expect(dialog).ToContainTextAsync("E2E Admin");
        await FitsAsync(browser);
        await ShotAsync(page, $"{size}-history");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();

        // Someone else changes it while the form is open: the save is refused and nothing is overwritten.
        await page.GetByRole(AriaRole.Button, new() { Name = $"Edit {name}" }).ClickAsync();
        await dialog.GetByLabel("Description").FillAsync("Mine");
        await site.DbAsync(async db =>
        {
            (await db.Areas.SingleAsync(a => a.Id == id)).Description = "Theirs";
            return await db.SaveChangesAsync();
        });
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(dialog).ToContainTextAsync("Someone else changed this record");
        await ShotAsync(page, $"{size}-stale");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Reload the record" }).ClickAsync();
        await Expect(dialog.GetByLabel("Description")).ToHaveValueAsync("Theirs");
        Assert.Equal("Theirs", await site.DbAsync(db => db.Areas.Where(a => a.Id == id).Select(a => a.Description).SingleAsync()));
    }

    [Theory]
    [InlineData("narrow")]
    [InlineData("desktop")]
    public async Task A_licensed_client_is_changed_only_after_confirming_and_keeps_its_key(string size)
    {
        var name = $"Zq table client {size}";
        using var api = new HttpClient { BaseAddress = new Uri(site.ApiUrl) };
        var id = Guid.NewGuid();
        await site.DbAsync(db =>
        {
            var admin = db.Users.Single(u => u.ExternalId == site.People[Role.Admin].Id);
            db.ApiClients.Add(new ApiClient
            {
                Id = id, Name = name, Scopes = LicenceScope.Status, RequestsPerMinute = 60,
                CreatedAt = DateTime.UtcNow, CreatedByUserId = admin.Id, ExpiresAt = DateTime.UtcNow.AddDays(100),
                Grants = [new ApiClientGrant { Id = Guid.NewGuid(), FamilyId = site.FamilyId }]
            });
            return db.SaveChangesAsync();
        });

        await using var browser = await site.OpenPageAsync(Sized(size), Role.Admin);
        var page = browser.Page;
        await OpenAsync(page, "/admin/api-clients");
        await page.GetByLabel("Search", new() { Exact = true }).FillAsync(name);
        await Expect(page.GetByTestId("total")).ToHaveTextAsync("1 record");
        await page.GetByRole(AriaRole.Button, new() { Name = $"Edit {name}" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog).First;
        await dialog.GetByLabel("Tower health").CheckAsync();
        await dialog.GetByRole(AriaRole.Group, new() { Name = "Areas" }).GetByLabel("E2E county").CheckAsync();
        await dialog.GetByLabel("Requests per minute").FillAsync("30");
        await FitsAsync(browser);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();

        var says = page.GetByTestId("consequences");
        await Expect(says).ToContainTextAsync("May now read: Tower health.");
        await Expect(says).ToContainTextAsync("Adds the area: E2E county.");
        await Expect(says).ToContainTextAsync("Lowers the limit from 60 to 30");
        await ShotAsync(page, $"{size}-confirm");
        // Nothing is changed until it is confirmed.
        Assert.Equal(60, await site.DbAsync(db => db.ApiClients.Where(c => c.Id == id).Select(c => c.RequestsPerMinute).SingleAsync()));
        await page.GetByRole(AriaRole.Button, new() { Name = "Change", Exact = true }).ClickAsync();

        await Expect(page.GetByText("Saved. It applies from the client's next request.")).ToBeVisibleAsync();
        Assert.Equal(30, await site.DbAsync(db => db.ApiClients.Where(c => c.Id == id).Select(c => c.RequestsPerMinute).SingleAsync()));
        Assert.Equal(2, await site.DbAsync(db => db.ApiClientGrants.CountAsync(g => g.ClientId == id)));

        await page.GetByRole(AriaRole.Button, new() { Name = $"History of {name}" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Dialog)).ToContainTextAsync("Client's coverage");
        await FitsAsync(browser);
        await ShotAsync(page, $"{size}-client-history");
    }

    [Fact]
    public async Task The_towers_grid_sorts_and_pages_and_other_pages_get_no_library_styles()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Desktop, Role.Admin);
        var page = browser.Page;

        // An ordinary page loads nothing of the control library.
        await OpenAsync(page, "/towers");
        Assert.Equal(0, await page.Locator("link[href*='_rs-admin'], script[src*='MudBlazor']").CountAsync());

        await OpenAsync(page, "/admin/towers");
        await Expect(page.GetByTestId("total")).ToContainTextAsync("records");
        await ShotAsync(page, "desktop-towers");
        var first = page.Locator(".rs-grid tbody tr").First;
        var header = page.GetByRole(AriaRole.Columnheader, new() { Name = "Name" }).Locator(".sortable-column-header");
        await header.ClickAsync();
        var ascending = await first.InnerTextAsync();
        await header.ClickAsync();
        await Expect(first).Not.ToHaveTextAsync(ascending);
        await browser.AssertHealthyAsync();

        // Still on the site: the styles are limited to the wrapper and the site's own are unchanged.
        var css = await page.EvaluateAsync<string>("async () => await (await fetch('_rs-admin/mud.css')).text()");
        Assert.Contains(".rs-mud .mud-button-root", css);
        Assert.DoesNotContain("}body{", css);
        Assert.DoesNotContain("}*,::after,::before{", css);
    }
}
