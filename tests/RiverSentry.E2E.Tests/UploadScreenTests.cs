using System.Text.Json;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Infrastructure.Data;
using RiverSentry.TowerSimulator;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>
/// A simulated daisy chain uploads to the real API, and the screens show it. It has its own site, so its
/// alarms are not in the other tests' pictures.
/// </summary>
public class UploadScreenTests(SiteFixture site) : IClassFixture<SiteFixture>
{
    private async Task<SimulatedChain> ChainAsync(HttpClient http)
    {
        var keys = Enumerable.Range(1, 5).Select(n => TowerKeyText.Create(SimulatedTowers.KeyId(n))).ToList();
        await site.DbAsync(async db =>
        {
            await SimulatedTowers.ApplyAsync(db, null, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            await SimulatedTowers.ApplyAsync(db, string.Join(",", keys.Select(k => k.SecretHash)),
                Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            return 0;
        });
        var log = (uint)Random.Shared.Next(1, int.MaxValue);
        return new SimulatedChain(keys.Select((k, i) =>
            new SimTower($"0251510000{i + 1:D2}", k.Text, i is 0 or 4, log + (uint)i)).ToList(), http);
    }

    private static async Task<bool> UploadAsync(SimulatedChain chain)
    {
        var ok = await chain.UploadAsync();
        Assert.True(ok, string.Join("\n", chain.Lines));
        return ok;
    }

    [Fact]
    public async Task What_towers_upload_reaches_the_screens_live_and_only_for_those_allowed()
    {
        using var http = new HttpClient { BaseAddress = new Uri(site.ApiUrl + "/") };
        var chain = await ChainAsync(http);
        var third = SimulatedTowerId(3);
        await UploadAsync(chain);

        await using var admin = await site.OpenPageAsync(Viewport.Phone, Role.Admin);
        var page = admin.Page;
        await page.GotoAsync("/alerts");
        await Expect(page.Locator(".alerts-page-banner")).ToContainTextAsync("towers reported in the last 30 minutes");

        // Water at the far end appears on the open page without reloading it (the timer alone would take 30 s).
        chain.Fault(2, 12);
        chain.Disarm(3);
        chain.Phone(1, TowerAlarmKind.Drill, true, Cli.DemoPhone(1));
        await UploadAsync(chain);
        chain.Clear();
        chain.Water(4);
        await UploadAsync(chain);
        await Expect(page.Locator(".alert.real").Filter(new() { HasText = "Water detected at SIMULATED tower 5" })).ToBeVisibleAsync(
            new() { Timeout = 15_000 });
        await Expect(page.Locator(".alerts-page-banner")).ToContainTextAsync("alarm is active");

        var problems = new List<string>();
        foreach (var (path, expected) in new[]
        {
            ("/", "Water detected at SIMULATED tower 5"),
            ("/towers", "SIMULATED"),
            ("/alerts", "Active alarms and drills"),
            ($"/device/{third}", "LoRa"),
            ($"/device/{SimulatedTowerId(4)}", "not watching for water"),
            ($"/device/{SimulatedTowerId(2)}", "Upload keys"),
            ("/towers/register", "Register a tower")
        })
        {
            foreach (var viewport in new[] { Viewport.Phone, Viewport.Desktop })
            {
                await using var view = await site.OpenPageAsync(viewport, Role.Admin);
                await view.Page.GotoAsync(path);
                await RoleScreenTests.Settled(view.Page);
                await Expect(view.Page.GetByText(expected).First).ToBeVisibleAsync();
                await RoleScreenTests.OpenSheetAsync(view.Page);
                foreach (var details in await view.Page.Locator(".incident details > summary").AllAsync())
                    await details.ClickAsync();
                await view.AssertHealthyAsync();
                var layout = await view.Page.EvaluateAsync<JsonElement>(RoleScreenTests.Measure);
                if (layout.GetProperty("wide").GetInt32() > 1) problems.Add($"{viewport.Name} {path}: scrolls sideways");
                foreach (var small in layout.GetProperty("small").EnumerateArray())
                    problems.Add($"{viewport.Name} {path}: small control {small.GetString()}");
                await ShotAsync(view, $"upload-{viewport.Name}-{Array.IndexOf(Names, expected)}-{path.Split('/')[1]}");
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems.Distinct()));

        // Signing a key: it is shown once.
        await page.GotoAsync($"/device/{third}");
        await RoleScreenTests.Settled(page);
        await page.GetByRole(Microsoft.Playwright.AriaRole.Button, new() { Name = "Issue a key" }).ClickAsync();
        await Expect(page.GetByText("copy it now")).ToBeVisibleAsync();

        // The public sees nothing of private towers.
        await using var open = await site.OpenPageAsync(Viewport.Phone);
        foreach (var path in new[] { "/", "/towers", "/alerts", "/map" })
        {
            await open.Page.GotoAsync(path);
            await RoleScreenTests.Settled(open.Page);
            // By the towers' names: the help text speaks of simulations too.
            await Expect(open.Page.GetByText("SIMULATED tower")).ToHaveCountAsync(0);
        }
        await open.Page.GotoAsync("/alerts");
        await Expect(open.Page.Locator(".alerts-page-banner")).ToContainTextAsync("Live alarm status is not available");
    }

    private static readonly string[] Names =
    [
        "Water detected at SIMULATED tower 5", "SIMULATED", "Active alarms and drills", "LoRa",
        "not watching for water", "Upload keys", "Register a tower"
    ];

    private static Guid SimulatedTowerId(int n) => Guid.Parse($"51000000-0000-4000-8000-0000000001{n:D2}");

    private static async Task ShotAsync(SitePage view, string name)
    {
        var shots = Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS");
        if (string.IsNullOrWhiteSpace(shots)) return;
        await view.Page.ScreenshotAsync(new() { Path = Path.Combine(shots, name + ".png"), FullPage = true });
    }
}
