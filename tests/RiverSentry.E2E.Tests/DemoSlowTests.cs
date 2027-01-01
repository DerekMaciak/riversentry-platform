using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>
/// A load or removal that takes longer than one request may: the database is held by another writer for longer
/// than the website waits for an answer, as a small database tier would hold it. The page must say that it is
/// still working, never that it failed, and say it is done only when it is.
/// </summary>
public sealed class DemoSlowTests(DemoSiteFixture site, Xunit.Abstractions.ITestOutputHelper output)
    : IClassFixture<DemoSiteFixture>
{
    /// <summary>Longer than the 30 seconds the website allows a request.</summary>
    private static readonly TimeSpan Held = TimeSpan.FromSeconds(35);

    [Fact]
    public async Task A_slow_load_and_removal_are_reported_truthfully()
    {
        await using var admin = await site.OpenPageAsync(Viewport.Desktop, Role.Admin);
        var page = admin.Page;
        await page.GotoAsync("/admin");
        await RoleScreenTests.Settled(page);

        await WhileHeldAsync(page, async () =>
            await page.GetByRole(AriaRole.Button, new() { Name = "Load demo data" }).ClickAsync());
        await Expect(page.GetByText("Demo data is loaded and calm.")).ToBeVisibleAsync(new() { Timeout = 180_000 });
        Assert.Equal(660, await DemoTowersAsync());

        await WhileHeldAsync(page, async () =>
        {
            await page.GetByRole(AriaRole.Button, new() { Name = "Remove demo data" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Remove", Exact = true }).ClickAsync();
        });
        await Expect(page.GetByText("Demo data is removed.")).ToBeVisibleAsync(new() { Timeout = 180_000 });
        Assert.Equal(0, await DemoTowersAsync());
    }

    private Task<int> DemoTowersAsync() => site.DbAsync(db => db.Devices.CountAsync(d => d.Name.StartsWith("Demo")));

    private async Task WhileHeldAsync(IPage page, Func<Task> press)
    {
        var clock = Stopwatch.StartNew();
        await site.DbAsync(async db =>
        {
            await using var hold = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SELECT TOP (0) 1 FROM Families WITH (TABLOCKX, HOLDLOCK)");
            await press();
            await Task.Delay(Held);
            var said = await page.Locator(".demo-controls").InnerTextAsync();
            output.WriteLine($"after {clock.Elapsed.TotalSeconds:F0}s the card says: {said}");
            Assert.DoesNotContain("could not be reached", said);
            Assert.DoesNotContain("is loaded and calm", said);
            Assert.DoesNotContain("is removed", said);
            Assert.Contains("Still", said);
            // The words are the announcement; the turning ring beside them is for the eye.
            await Expect(page.Locator(".demo-controls [role=status] .spinner[aria-hidden=true]")).ToBeVisibleAsync();
            if (Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS") is { Length: > 0 } shots)
                await page.Locator(".demo-controls").ScreenshotAsync(new() { Path = Path.Combine(shots, "demo-busy.png") });
            await hold.RollbackAsync();
            return 0;
        });
    }
}
