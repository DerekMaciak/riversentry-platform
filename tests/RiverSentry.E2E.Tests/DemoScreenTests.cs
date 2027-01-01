using System.Diagnostics;
using System.Text.Json;
using Microsoft.Playwright;
using RiverSentry.Domain;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>A site of its own with demo data allowed, so that 660 made-up towers disturb no other test.</summary>
public sealed class DemoSiteFixture : SiteFixture
{
    protected override IEnumerable<KeyValuePair<string, string>> ApiSettings =>
        [new("Demo__Enabled", "true"), new("Demo__FloodStepMilliseconds", "100")];
}

/// <summary>
/// The demo from the administrator's button to every screen it is shown on, with 600 towers: no sideways scroll,
/// no small controls, and each page read in good time.
/// </summary>
public sealed class DemoScreenTests(DemoSiteFixture site, Xunit.Abstractions.ITestOutputHelper output)
    : IClassFixture<DemoSiteFixture>
{
    // Wider than the fonts here, as on the build machine.
    private const string WideFont = "*:not(.leaflet-container *) { font-family: Verdana, 'DejaVu Sans', sans-serif !important; }";

    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task The_demo_loads_floods_and_is_shown_on_every_screen()
    {
        var shots = Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS");
        var problems = new List<string>();

        await using var admin = await site.OpenPageAsync(Viewport.Desktop, Role.Admin);
        var page = admin.Page;
        await page.GotoAsync("/admin");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Demo data" })).ToBeVisibleAsync();

        // axe-core on what only the demo shows, which the sweep of every page never sees.
        async Task Axe(IPage on, string where, string? within = null) => problems.AddRange(
            (await Accessibility.ViolationsAsync(on, within)).Select(v => $"{where}: {v}"));
        await Axe(page, "demo buttons, nothing loaded", ".demo-controls");

        var clock = Stopwatch.StartNew();
        await page.GetByRole(AriaRole.Button, new() { Name = "Load demo data" }).ClickAsync();
        await Expect(page.GetByText("Demo data is loaded and calm.")).ToBeVisibleAsync(new() { Timeout = 180_000 });
        output.WriteLine($"load: {clock.Elapsed.TotalSeconds:F1}s");

        clock.Restart();
        await page.GetByRole(AriaRole.Button, new() { Name = "Play flood" }).ClickAsync();
        // It can be stopped from the moment play is answered, before any tower sounds.
        await Expect(page.GetByText("The flood is playing.", new() { Exact = false })).ToBeVisibleAsync(new() { Timeout = 180_000 });
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Stop flood" })).ToBeVisibleAsync();
        await Expect(page.Locator(".simulation-banner")).ToBeVisibleAsync(new() { Timeout = 60_000 });
        // The steps end with the front at the foot of the river.
        while ((await site.DbAsync(db => Task.FromResult(db.Incidents.Count()))) < 20
               && clock.Elapsed < TimeSpan.FromMinutes(3))
            await Task.Delay(500);
        await Task.Delay(5000);
        output.WriteLine($"flood to the end: {clock.Elapsed.TotalSeconds:F1}s (0.1s between steps)");

        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Stop flood" })).ToBeVisibleAsync();
        await Axe(page, "demo buttons, flood playing", ".demo-controls");
        foreach (var scheme in new[] { ColorScheme.Dark, ColorScheme.Light })
        {
            await using var during = await site.OpenPageAsync(Viewport.Phone, Role.Admin, scheme: scheme);
            foreach (var (path, ready) in new[]
                     {
                         ("/", ".rv-alarm.sim"), ("/monitor", ".rv-alarm.sim"), ("/alarms", ".alarm-banner"),
                         ("/towers", ".tower-row")
                     })
            {
                await during.Page.GotoAsync(path);
                await RoleScreenTests.Settled(during.Page);
                await Expect(during.Page.Locator(ready).First).ToBeVisibleAsync(new() { Timeout = 60_000 });
                await Axe(during.Page, $"{scheme} {path} during a flood");
            }
        }

        var opal = DemoData.Id(1, 15);
        var kettle = DemoData.Id(1, 11);
        (string Name, string Path, string Ready)[] screens =
        [
            ("overview", "/", ".counts"), ("monitor", "/monitor", ".counts"),
            ("wall", "/monitor?view=wall", ".monitor-row"), ("towers", "/towers", ".tower-row"),
            ("map", "/map", ".tower-row"), ("alarms", "/alarms", ".alarm-banner"),
            ("family-180", $"/families/{opal}", ".tower-row"), ("follow", $"/families/{kettle}/follow", ".follow-rule"),
            ("river-map", "/river-map", "main h1"), ("triggers", "/triggers", "main h1"),
            ("admin", "/admin", ".demo-controls"), ("admin-towers", "/admin/towers", "main table"),
            ("families", "/families", "main h1")
        ];

        foreach (var viewport in new[] { Viewport.Desktop, Viewport.Phone })
        {
            await using var browser = await site.OpenPageAsync(viewport, Role.Admin);
            var shown = browser.Page;
            foreach (var (name, path, ready) in screens)
            {
                clock.Restart();
                await shown.GotoAsync(path);
                await RoleScreenTests.Settled(shown);
                // On a phone the towers of the map page are in a sheet that is pulled up.
                if (ready == ".monitor-row") await RoleScreenTests.OpenSheetAsync(shown);
                await Expect(shown.Locator(ready).First).ToBeVisibleAsync(new() { Timeout = 60_000 });
                var took = clock.Elapsed;
                await shown.AddStyleTagAsync(new() { Content = WideFont });
                await Task.Delay(1000);
                await browser.AssertHealthyAsync();

                var layout = await shown.EvaluateAsync<JsonElement>(RoleScreenTests.Measure);
                var nodes = await shown.EvaluateAsync<int>("() => document.getElementsByTagName('*').length");
                output.WriteLine($"{viewport.Name} {name}: {took.TotalSeconds:F1}s, {nodes} elements");
                if (took > Slow) problems.Add($"{viewport.Name} {path}: took {took.TotalSeconds:F1}s");
                if (layout.GetProperty("wide").GetInt32() > 1)
                    problems.Add($"{viewport.Name} {path}: scrolls sideways by {layout.GetProperty("wide").GetInt32()}px");
                foreach (var small in layout.GetProperty("small").EnumerateArray())
                    problems.Add($"{viewport.Name} {path}: small control {small.GetString()}");

                if (!string.IsNullOrWhiteSpace(shots))
                {
                    Directory.CreateDirectory(shots);
                    await shown.ScreenshotAsync(new() { Path = Path.Combine(shots, $"demo-{viewport.Name}-{name}.png") });
                }
            }
        }

        // Ended and taken away again.
        await page.GotoAsync("/admin");
        await page.GetByRole(AriaRole.Button, new() { Name = "Stop flood" }).ClickAsync();
        await Expect(page.GetByText("The flood has ended.")).ToBeVisibleAsync(new() { Timeout = 180_000 });
        await Expect(page.Locator(".simulation-banner")).ToHaveCountAsync(0, new() { Timeout = 60_000 });
        clock.Restart();
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove demo data" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Alertdialog)).ToBeVisibleAsync();
        await Axe(page, "remove demo data dialog", "[role=alertdialog]");
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove", Exact = true }).ClickAsync();
        await Expect(page.GetByText("Demo data is removed.")).ToBeVisibleAsync(new() { Timeout = 180_000 });
        output.WriteLine($"remove: {clock.Elapsed.TotalSeconds:F1}s");

        foreach (var problem in problems) output.WriteLine(problem);
        Assert.Empty(problems);
    }
}
