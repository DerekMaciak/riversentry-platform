using System.Text.RegularExpressions;
using Microsoft.Playwright;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>Fixes from docs/ux-review.md: titles, the alarms page, contradictions, pickers and long lists.</summary>
[Collection(SiteCollection.Name)]
public class UxFixScreenTests(SiteFixture site)
{
    private static async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(path);
        await RoleScreenTests.Settled(page);
    }

    private static async Task ShotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS") is { Length: > 0 } folder)
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"ux-{name}.png"), FullPage = true });
    }

    private static async Task FitsAsync(IPage page) => Assert.True(await page.EvaluateAsync<int>(
        "() => document.documentElement.scrollWidth - document.documentElement.clientWidth") <= 1, "The page scrolls sideways.");

    [Fact]
    public async Task Every_page_has_its_own_browser_title()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Desktop, Role.Admin);
        var page = browser.Page;
        var seen = new List<string>();
        var titles = new Dictionary<string, string>();
        foreach (var path in new[]
        {
            "/towers", "/alerts", "/events", "/maintenance", "/following", "/notifications", "/remote", "/tower-keys",
            "/admin/towers", "/admin/families", "/admin/areas", "/admin/users",
            $"/device/{site.DeviceId}"
        })
        {
            await OpenAsync(page, path);
            try
            {
                await Expect(page).ToHaveTitleAsync(new Regex(" - River Sentry$"));
            }
            catch (PlaywrightException ex)
            {
                Assert.Fail($"{path} has no title of its own. {ex.Message}");
            }
            seen.Add(await page.TitleAsync());
            titles[path] = seen[^1];
        }

        Assert.Equal([], titles.GroupBy(t => t.Value).Where(g => g.Count() > 1).Select(g => $"{g.Key}: {string.Join(", ", g.Select(x => x.Key))}"));
        Assert.Contains($"{SiteFixture.DeviceName} - River Sentry", seen);
    }

    [Theory]
    [InlineData("phone")]
    [InlineData("desktop")]
    public async Task Active_alarms_come_before_history_and_sample_sounds_come_last(string viewport)
    {
        var active = Guid.NewGuid();
        var ended = Enumerable.Range(0, 12).Select(_ => Guid.NewGuid()).ToList();
        await site.DbAsync(db =>
        {
            db.AlertEvents.Add(new AlertEvent
            {
                Id = active, DeviceId = site.SilentDeviceId, AlarmType = AlarmType.HighWaterAlarm,
                Severity = AlertSeverity.Warning, TriggeredAt = DateTime.UtcNow.AddMinutes(-5)
            });
            db.AlertEvents.AddRange(ended.Select((id, i) => new AlertEvent
            {
                Id = id, DeviceId = site.DeviceId, AlarmType = AlarmType.HighWaterAlarm, Severity = AlertSeverity.Warning,
                TriggeredAt = DateTime.UtcNow.AddHours(-i - 2), ResolvedAt = DateTime.UtcNow.AddHours(-i - 1)
            }));
            return db.SaveChangesAsync();
        });
        try
        {
            await using var browser = await site.OpenPageAsync(Viewport.Named(viewport));
            var page = browser.Page;
            await OpenAsync(page, "/alerts");

            await Expect(page.Locator(".active-alarms")).ToContainTextAsync(SiteFixture.SilentDeviceName);
            await Expect(page.Locator(".alarm-history")).Not.ToContainTextAsync(SiteFixture.SilentDeviceName);
            Assert.True(await page.EvaluateAsync<bool>("""
                () => {
                    const parts = ['.active-alarms', '.alarm-history', '.alarm-player'].map(s => document.querySelector(s));
                    return parts.every((p, i) => i === 0 || parts[i - 1].compareDocumentPosition(p) & Node.DOCUMENT_POSITION_FOLLOWING);
                }
                """));
            await page.Locator(".alarm-player summary").ClickAsync();
            await Expect(page.Locator(".alarm-player")).ToContainTextAsync("does not ring your phone");
            await Expect(page.Locator(".alarm-player")).Not.ToContainTextAsync("you may hear on your phone");
            await ShotAsync(page, $"alerts-{viewport}");

            var history = page.Locator(".alarm-history li.row");
            var shown = await history.CountAsync();
            await page.Locator(".alarm-history").GetByRole(AriaRole.Button, new() { NameRegex = new("ended alarms") }).ClickAsync();
            await Expect(history).Not.ToHaveCountAsync(shown);
            await FitsAsync(page);
            await browser.AssertHealthyAsync();
        }
        finally
        {
            await site.DbAsync(db =>
            {
                db.AlertEvents.RemoveRange(db.AlertEvents.Where(a => a.Id == active || ended.Contains(a.Id)));
                return db.SaveChangesAsync();
            });
        }
    }

    [Fact]
    public async Task The_released_app_keeps_its_alarms_tab_as_shipped()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Phone);
        var page = browser.Page;
        await OpenAsync(page, "/alerts?shell=mobile");

        await page.Locator(".alarm-player summary").ClickAsync();

        await Expect(page.Locator(".alarm-player")).ToContainTextAsync("you may hear on your phone");
        await Expect(page.Locator(".active-alarms")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData("phone")]
    [InlineData("desktop")]
    public async Task A_tower_that_does_not_report_is_grey_armed_not_monitored(string viewport)
    {
        var id = Guid.NewGuid();
        var now = DateTime.UtcNow;
        const string word = "Armed, not monitored";
        await site.DbAsync(db =>
        {
            db.Devices.Add(new Device
            {
                Id = id, Name = "Aa quiet tower", MacAddress = "E2E0000000F3", ProductTypeId = 1, FamilyId = site.FamilyId,
                Latitude = 30.07, Longitude = -99.37, State = DeviceState.Armed, CreatedAt = now, GrandfatheredAt = now
            });
            return db.SaveChangesAsync();
        });
        // Written straight to the database, which the website cannot know of: a list it read a moment ago is shared for
        // three seconds (ReadCache), so wait that out. A tower's own upload clears it.
        await Task.Delay(TimeSpan.FromSeconds(4));
        try
        {
            await using var browser = await site.OpenPageAsync(Viewport.Named(viewport));
            var page = browser.Page;

            await OpenAsync(page, $"/device/{id}");
            await Expect(page.Locator(".status-badge")).ToHaveTextAsync(word);
            await Expect(page.Locator(".status-badge.armed")).ToHaveCountAsync(0);
            await ShotAsync(page, $"quiet-tower-{viewport}");

            await OpenAsync(page, "/towers?state=unmonitored");
            // Quiet families are drawn a few at a time and other tests add many, so it is looked for, as a person would.
            await page.Locator("input[type=search]").FillAsync("Aa quiet tower");
            var row = page.Locator(".tower-row", new() { HasText = "Aa quiet tower" });
            await Expect(row.Locator(".state-badge.unmonitored")).ToHaveTextAsync(word);
            await Expect(page.Locator("main .state-badge.armed")).ToHaveCountAsync(0);
            await Expect(page.GetByRole(AriaRole.Button, new() { NameRegex = new($"^{word} \\(") })).ToBeVisibleAsync();
            await ShotAsync(page, $"quiet-list-{viewport}");

            await OpenAsync(page, "/towers?state=armed");
            await Expect(page.Locator("main")).Not.ToContainTextAsync("Aa quiet tower");

            await OpenAsync(page, "/map");
            await Expect(page.Locator(".legend .state-badge.unmonitored")).ToHaveTextAsync(word);
            await ShotAsync(page, $"quiet-map-{viewport}");

            // The released app is as it shipped.
            await OpenAsync(page, $"/device/{id}?shell=mobile");
            await Expect(page.Locator(".status-badge")).ToHaveTextAsync("Armed");
            // The API the released app reads is unchanged.
            using var api = new HttpClient { BaseAddress = new Uri(site.ApiUrl + "/") };
            Assert.DoesNotContain("monitored", await api.GetStringAsync("api/devices"), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await site.DbAsync(db =>
            {
                db.Devices.RemoveRange(db.Devices.Where(d => d.Id == id));
                return db.SaveChangesAsync();
            });
        }
    }

    [Fact]
    public async Task A_tower_in_alarm_is_not_said_to_have_no_alarm_events()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Desktop);
        var page = browser.Page;
        await OpenAsync(page, $"/device/{site.AlarmDeviceId}");

        await Expect(page.Locator("#events")).ToContainTextAsync("alarm is shown above");
        await Expect(page.Locator("#events")).Not.ToContainTextAsync("No alarm events");
    }

    [Theory]
    [InlineData("phone", true)]
    [InlineData("desktop", false)]
    public async Task Lights_and_speaker_say_what_the_self_test_says_and_no_more(string viewport, bool measured)
    {
        var id = Guid.NewGuid();
        var now = DateTime.UtcNow;
        long Bit(string check) => 1L << Array.FindIndex(TowerChecks.All, c => c.Name == check);
        var lamps = Bit("redLamp") | Bit("whiteLamp") | Bit("speaker");
        await site.DbAsync(db =>
        {
            db.Devices.Add(new Device
            {
                Id = id, Name = "Zz lamp test tower", MacAddress = "E2E0000000F2", ProductTypeId = 2,
                FamilyId = site.FamilyId, Latitude = 30.07, Longitude = -99.37, State = DeviceState.Armed,
                IsOnline = true, CreatedAt = now, LastStatusAt = now, GrandfatheredAt = now, PublicVisibility = false
            });
            db.TowerReports.Add(new TowerReport
            {
                Id = Guid.NewGuid(), DeviceId = id, GatewayDeviceId = id, MeasuredAt = now, ReceivedAt = now,
                State = 1, HealthFormat = 1, HealthOverall = 1, Verification = (byte)RiverSentry.Contracts.Identity.Verification.Verified,
                // A board with no feedback on its lamps and speaker reports neither a pass nor "unchecked".
                PassMask = Bit("battery") | (measured ? lamps : 0)
            });
            return db.SaveChangesAsync();
        });
        try
        {
            await using var browser = await site.OpenPageAsync(Viewport.Named(viewport), Role.Owner);
            var page = browser.Page;
            await OpenAsync(page, $"/device/{id}");

            foreach (var label in new[] { "Lights", "Speaker" })
            {
                var fact = page.Locator("#health .kv > div", new() { Has = page.GetByText(label, new() { Exact = true }) });
                await Expect(fact).ToContainTextAsync(measured ? "OK in self-test" : "Cannot be measured");
            }
            await ShotAsync(page, $"tower-{viewport}");
        }
        finally
        {
            await site.DbAsync(db =>
            {
                db.TowerReports.RemoveRange(db.TowerReports.Where(r => r.DeviceId == id));
                db.Devices.RemoveRange(db.Devices.Where(d => d.Id == id));
                return db.SaveChangesAsync();
            });
        }
    }

    [Theory]
    [InlineData("phone")]
    [InlineData("desktop")]
    public async Task The_remote_picker_searches_chooses_nothing_by_itself_and_the_confirmation_names_the_tower(string viewport)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named(viewport), Role.Admin);
        var page = browser.Page;
        await OpenAsync(page, "/remote");
        var pick = page.Locator("#remote-scope");
        await Expect(pick).ToHaveValueAsync("");
        var all = await pick.Locator("option").CountAsync();

        // A single match is still only offered, never taken.
        await page.Locator("#remote-scope-search").FillAsync("silent E2E");
        await Expect(pick.Locator("option")).ToHaveCountAsync(2);
        Assert.True(all > 2);
        await Expect(pick).ToHaveValueAsync("");
        await ShotAsync(page, $"remote-search-{viewport}");

        await pick.SelectOptionAsync($"t:{site.SilentDeviceId}");
        // Searching for something else afterwards does not lose or change the choice.
        await page.Locator("#remote-scope-search").FillAsync("zzzz");
        await Expect(pick).ToHaveValueAsync($"t:{site.SilentDeviceId}");

        var panel = page.Locator(".remote-controls");
        await Expect(panel.Locator(".remote-towers li")).ToHaveCountAsync(1);
        await panel.Locator("#remote-action").SelectOptionAsync("enable");
        await panel.Locator("#remote-reason").FillAsync("Checking the wording");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Review" }).ClickAsync();

        await Expect(panel.Locator(".remote-confirm .head")).ToHaveTextAsync($"Enable {SiteFixture.SilentDeviceName} again?");
        await FitsAsync(page);
        await ShotAsync(page, $"remote-confirm-{viewport}");
        await browser.AssertHealthyAsync();
    }

    [Theory]
    [InlineData("phone")]
    [InlineData("desktop")]
    public async Task Tower_keys_and_the_tower_list_are_paged_and_searched(string viewport)
    {
        var now = DateTime.UtcNow;
        var towers = Enumerable.Range(0, 40).Select(i => new Device
        {
            Id = Guid.NewGuid(), Name = $"Zz paged tower {i:00}", MacAddress = $"E2EF000000{i:00}",
            // A model that does not report: nothing to look at, so its family may be paged.
            ProductTypeId = 1, GrandfatheredAt = now,
            Latitude = 30.08, Longitude = -99.38, State = DeviceState.Armed, CreatedAt = now, PublicVisibility = false
        }).ToList();
        var families = Enumerable.Range(0, 40).Select(i => new Family { Id = Guid.NewGuid(), Name = $"Zz paged family {i:00}" }).ToList();
        for (var i = 0; i < towers.Count; i++) towers[i].FamilyId = families[i < 12 ? 0 : i].Id;
        // More towers needing attention in one family than its usual eight rows.
        // A model that reports and has never been heard is Unknown.
        foreach (var tower in towers.Take(12)) tower.ProductTypeId = 2;
        var keys = towers.Select((t, i) => new TowerIdentityKey
        {
            Id = Guid.NewGuid(), DeviceId = t.Id, Algorithm = 1, PublicKey = Guid.NewGuid().ToByteArray(), SealingPublicKey = Guid.NewGuid().ToByteArray(),
            KeyId = BitConverter.GetBytes(900000 + i), Status = IdentityKeyStatus.Active, Provenance = KeyProvenance.Technician, RegisteredAt = now
        }).ToList();
        await site.DbAsync(db =>
        {
            db.AddRange(families);
            db.AddRange(towers);
            db.AddRange(keys);
            return db.SaveChangesAsync();
        });
        try
        {
            await using var browser = await site.OpenPageAsync(Viewport.Named(viewport), Role.Admin);
            var page = browser.Page;
            await OpenAsync(page, "/tower-keys");
            var rows = page.Locator(".registered-towers li");
            await Expect(rows).ToHaveCountAsync(25);
            await ShotAsync(page, $"keys-{viewport}");
            await page.Locator("main input[type=search]").FillAsync("paged tower 37");
            await Expect(rows).ToHaveCountAsync(1);
            await FitsAsync(page);

            await OpenAsync(page, "/towers");
            var groups = page.Locator("main .device-grid");
            await Expect(page.GetByRole(AriaRole.Button, new() { NameRegex = new("more families") })).ToBeVisibleAsync();
            var first = await groups.CountAsync();
            await Expect(page.Locator("main section.card").Filter(new() { HasText = "Zz paged family 00" }).Locator(".device-grid li"))
                .ToHaveCountAsync(12);
            await ShotAsync(page, $"towers-{viewport}");
            await page.GetByRole(AriaRole.Button, new() { NameRegex = new("more families") }).ClickAsync();
            await Expect(groups).Not.ToHaveCountAsync(first);
            await FitsAsync(page);
            await browser.AssertHealthyAsync();
        }
        finally
        {
            await site.DbAsync(db =>
            {
                db.RemoveRange(keys);
                db.RemoveRange(towers);
                db.RemoveRange(families);
                return db.SaveChangesAsync();
            });
        }
    }
}
