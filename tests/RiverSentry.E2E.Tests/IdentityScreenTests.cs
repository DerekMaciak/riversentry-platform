using System.Text.Json;
using Microsoft.Playwright;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;
using RiverSentry.TowerSimulator;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>Tower keys and the "Unverified" labels on a small phone, 360 pixels wide.</summary>
public class IdentityScreenTests(SiteFixture site) : IClassFixture<SiteFixture>
{
    private static readonly Viewport Small = new("small", 360, 740, true);

    private static async Task<List<string>> ProblemsAsync(IPage page, string path)
    {
        var layout = await page.EvaluateAsync<JsonElement>(RoleScreenTests.Measure);
        var problems = new List<string>();
        if (layout.GetProperty("wide").GetInt32() > 1) problems.Add($"{path}: scrolls sideways");
        problems.AddRange(layout.GetProperty("small").EnumerateArray().Select(s => $"{path}: {s.GetString()}"));
        var shots = Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS");
        if (!string.IsNullOrWhiteSpace(shots))
            await page.ScreenshotAsync(new()
            {
                Path = Path.Combine(shots, $"identity-{path.Trim('/').Replace('/', '_')}.png"), FullPage = true
            });
        return problems;
    }

    [Fact]
    public async Task An_unregistered_tower_says_it_is_not_public_and_an_RS1A_says_it_does_not_report()
    {
        var id = Guid.NewGuid();
        // A family with nothing registered is not in the public list of locations at all.
        var family = new Family { Id = Guid.NewGuid(), Name = "E2E unbuilt family" };
        await site.DbAsync(db =>
        {
            db.Families.Add(family);
            db.Devices.Add(new Device
            {
                Id = id, Name = "E2E unregistered", MacAddress = "E2E0000000F1", ProductTypeId = 2,
                FamilyId = family.Id, Latitude = 30.07, Longitude = -99.37, CreatedAt = DateTime.UtcNow
            });
            db.AlertEvents.Add(new AlertEvent
            {
                Id = Guid.NewGuid(), DeviceId = id, AlarmType = AlarmType.HighWaterAlarm,
                TriggeredAt = DateTime.UtcNow
            });
            return db.SaveChangesAsync();
        });
        var silent = SeedData.GetDevices()[0].Id;
        var problems = new List<string>();
        await using var admin = await site.OpenPageAsync(Small, Role.Admin);

        foreach (var (path, expected) in new[]
        {
            ($"/device/{id}", "Not registered yet"),
            ($"/device/{silent}", "does not report")
        })
        {
            await admin.Page.GotoAsync(path);
            await RoleScreenTests.Settled(admin.Page);
            await Expect(admin.Page.GetByText(expected).First).ToBeVisibleAsync();
            problems.AddRange(await ProblemsAsync(admin.Page, path));
            await admin.AssertHealthyAsync();
        }

        foreach (var path in new[] { "/", "/alerts" })
        {
            await admin.Page.GotoAsync(path);
            await RoleScreenTests.Settled(admin.Page);
            await RoleScreenTests.OpenSheetAsync(admin.Page);
            var row = admin.Page.Locator("li.row").Filter(new() { HasText = "E2E unregistered" })
                .Filter(new() { HasText = "Not registered yet" }).Filter(new() { HasText = "High water alarm" });
            await Expect(row.First).ToBeVisibleAsync();
            problems.AddRange(await ProblemsAsync(admin.Page, path));
            await admin.AssertHealthyAsync();
        }

        await admin.Page.GotoAsync("/locations");
        await RoleScreenTests.Settled(admin.Page);
        var card = admin.Page.Locator(".location-card").Filter(new() { HasText = family.Name });
        await card.GetByRole(AriaRole.Button, new() { Name = "Show 1 tower" }).ClickAsync();
        await Expect(card.GetByText("E2E unregistered")).ToBeVisibleAsync();
        await Expect(card.GetByText("Not registered yet")).ToBeVisibleAsync();
        await admin.AssertHealthyAsync();

        await using var anyone = await site.OpenPageAsync(Small);
        foreach (var path in new[] { "/devices", "/", "/alerts", "/locations" })
        {
            await anyone.Page.GotoAsync(path);
            await RoleScreenTests.Settled(anyone.Page);
            await Expect(anyone.Page.GetByText("E2E unregistered")).ToHaveCountAsync(0);
            await Expect(anyone.Page.GetByText(family.Name)).ToHaveCountAsync(0);
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems.Distinct()));
    }

    [Fact]
    public async Task Keys_are_listed_and_revoked_and_unsigned_reports_are_labelled_on_a_small_screen()
    {
        var keys = Enumerable.Range(1, 2).Select(n => TowerKeyText.Create(SimulatedTowers.KeyId(n))).ToList();
        var identities = Enumerable.Range(1, 2).Select(_ => SimulatorKey.Create()).ToList();
        var setting = string.Join(",", keys.Zip(identities, (k, i) => $"{k.SecretHash}:{Convert.ToHexString(i.PublicKey)}"));
        await site.DbAsync(async db =>
        {
            await SimulatedTowers.ApplyAsync(db, setting, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            return 0;
        });
        using var http = new HttpClient { BaseAddress = new Uri(site.ApiUrl + "/") };
        var log = (uint)Random.Shared.Next(1, int.MaxValue);
        // Tower 1 signs; tower 2 sends the same things unsigned.
        var towers = keys.Select((k, i) => new SimTower($"0251510000{i + 1:D2}", k.Text, true, log + (uint)i)).ToList();
        towers[0].Identity = identities[0];
        var chain = new SimulatedChain(towers, http);
        chain.Water(0);
        await chain.UploadAsync();

        var first = SimulatedTowers.TowerId(1);
        var problems = new List<string>();
        await using var admin = await site.OpenPageAsync(Small, Role.Admin);
        var page = admin.Page;

        foreach (var (path, expected) in new[]
        {
            ("/tower-keys", "Key in use"),
            ($"/tower-keys/{first}", "In use"),
            ($"/device/{first}", "Registration and history"),
            ($"/device/{SimulatedTowers.TowerId(2)}", "Unverified"),
            ("/alerts", "Unverified")
        })
        {
            await page.GotoAsync(path);
            await RoleScreenTests.Settled(page);
            // Per-tower labels sit inside each incident's list of towers.
            await Expect(page.GetByText(expected).First).ToBeAttachedAsync();
            foreach (var details in await page.Locator(".incident details > summary").AllAsync())
                await details.ClickAsync();
            await Expect(page.GetByText(expected).Filter(new() { Visible = true }).First).ToBeVisibleAsync();
            problems.AddRange(await ProblemsAsync(page, path));
            await admin.AssertHealthyAsync();
        }

        await page.GotoAsync($"/tower-keys/{first}");
        await RoleScreenTests.Settled(page);
        await page.GetByLabel("Why revoke it").FillAsync("Board taken from the site");
        await page.GetByRole(AriaRole.Button, new() { Name = "Revoke this key" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Alertdialog);
        await Expect(dialog).ToContainTextAsync("RS_5151000001");
        await Expect(dialog).ToContainTextAsync("SIMULATED tower 1");
        problems.AddRange(await ProblemsAsync(page, "/tower-keys/confirm"));
        var revoke = dialog.GetByRole(AriaRole.Button, new() { Name = "Revoke key", Exact = true });
        await Expect(revoke).ToBeDisabledAsync();
        await dialog.GetByRole(AriaRole.Textbox).FillAsync("RS_5151000001");
        await revoke.ClickAsync();
        await Expect(page.GetByText("Board taken from the site").First).ToBeVisibleAsync();

        // Every page tells the administrator until they say they have seen it.
        await page.GotoAsync("/");
        await RoleScreenTests.Settled(page);
        var notice = page.Locator(".admin-notice").Filter(new() { HasText = "Tower key revoked: SIMULATED tower 1" });
        await Expect(notice).ToBeVisibleAsync();
        problems.AddRange(await ProblemsAsync(page, "/notice"));
        await notice.GetByRole(AriaRole.Button, new() { Name = "I have seen this" }).ClickAsync();
        await Expect(page.Locator(".admin-notice")).ToHaveCountAsync(0);

        // Someone without the role sees neither the menu entry nor the page.
        await using var viewer = await site.OpenPageAsync(Small, Role.Viewer);
        await viewer.Page.GotoAsync("/tower-keys");
        await RoleScreenTests.Settled(viewer.Page);
        await Expect(viewer.Page.GetByText("Key in use")).ToHaveCountAsync(0);
        await viewer.Page.GotoAsync("/more");
        await RoleScreenTests.Settled(viewer.Page);
        await Expect(viewer.Page.GetByText("Tower keys")).ToHaveCountAsync(0);

        Assert.True(problems.Count == 0, string.Join("\n", problems.Distinct()));
    }

    [Fact]
    public async Task Software_issues_take_one_line_until_opened()
    {
        var ids = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToList();
        await site.DbAsync(db =>
        {
            db.AdminNotices.AddRange(ids.Select((id, i) => new RiverSentry.Domain.Entities.AdminNotice
            {
                Id = id, At = DateTime.UtcNow, Kind = "issue", DeviceId = Guid.NewGuid(),
                TowerName = $"web: a made-up fault {i}", Reason = "Critical"
            }));
            return db.SaveChangesAsync();
        });
        try
        {
            await using var admin = await site.OpenPageAsync(Small, Role.Admin);
            var page = admin.Page;
            await page.GotoAsync("/");
            await RoleScreenTests.Settled(page);

            var issues = page.Locator(".admin-issues");
            await Expect(issues.Locator("summary")).ToContainTextAsync(new System.Text.RegularExpressions.Regex(@"\d+ software issues, \d+ critical"));
            await Expect(issues.GetByText("web: a made-up fault 0")).ToBeHiddenAsync();
            var box = await issues.BoundingBoxAsync();
            Assert.True(box!.Height <= 80, $"The closed line is {box.Height} px high.");

            await issues.Locator("summary").ClickAsync();
            await Expect(issues.GetByText("web: a made-up fault 0")).ToBeVisibleAsync();

            // The page's name is at the very top and the notices are under it, on every page.
            var wrong = new List<string>();
            foreach (var path in new[]
            {
                "/", "/towers", "/alarms", "/events", "/locations", "/maintenance", "/following", "/notifications",
                "/admin", "/issues", "/report", "/remote", "/tower-keys", "/towers/register"
            })
            {
                await page.GotoAsync(path);
                await RoleScreenTests.Settled(page);
                var bar = page.Locator("main .pagebar").First;
                if (await bar.CountAsync() == 0) { wrong.Add($"{path}: no page bar"); continue; }
                var top = await bar.BoundingBoxAsync();
                var below = await page.Locator(".admin-notices").BoundingBoxAsync();
                if (top!.Y + top.Height > below!.Y + 1) wrong.Add($"{path}: the notices are above the page's name");
            }
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }
        finally
        {
            await site.DbAsync(db =>
            {
                db.AdminNotices.RemoveRange(db.AdminNotices.Where(n => ids.Contains(n.Id)));
                return db.SaveChangesAsync();
            });
        }
    }
}
