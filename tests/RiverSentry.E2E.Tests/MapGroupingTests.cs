using System.Text.Json;
using Microsoft.Playwright;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>A site of its own with towers close enough together to be grouped.</summary>
public sealed class MapSiteFixture : SiteFixture, IAsyncLifetime
{
    public const string SameSpot = "E2E same spot";

    async Task IAsyncLifetime.InitializeAsync()
    {
        await InitializeAsync();
        await DbAsync(db =>
        {
            var now = DateTime.UtcNow;
            void Add(string name, double latitude, double longitude, DateTime? heard) => db.Devices.Add(new Device
            {
                Id = Guid.NewGuid(), Name = name, MacAddress = $"E2F{db.ChangeTracker.Entries().Count():D9}",
                ProductTypeId = 2, GrandfatheredAt = now, Latitude = latitude, Longitude = longitude,
                State = DeviceState.Armed, IsOnline = true, CreatedAt = now, LastStatusAt = heard
            });
            // Armed towers, and one never heard from, round the fixture's alarm tower.
            for (var i = 0; i < 12; i++) Add($"E2E near {i}", 30.0556 + i * 0.0004, -99.3452, now);
            Add("E2E near, not heard", 30.0545, -99.3449, null);
            // A calm group with one silent tower in it, and three towers on one spot.
            for (var i = 0; i < 5; i++) Add($"E2E calm {i}", 28.00 + i * 0.0005, -101.00, now);
            Add("E2E calm, not heard", 28.0001, -101.0001, null);
            for (var i = 0; i < 3; i++) Add($"{SameSpot} {i}", 28.00, -96.00, now);
            return db.SaveChangesAsync();
        });
    }
}

/// <summary>The website's grouped maps (deviceMap.js, mapClusters.js).</summary>
public sealed class MapGroupingTests(MapSiteFixture site) : IClassFixture<MapSiteFixture>
{
    // How many towers the markers on the map stand for, and how many of them are shown as in alarm.
    private const string Shown = """
        () => {
            let towers = 0, alarms = 0;
            for (const m of document.querySelectorAll('.map-canvas .leaflet-marker-icon')) {
                if (m.classList.contains('tower-cluster')) {
                    towers += Number(m.querySelector('b').textContent);
                    if (m.classList.contains('cluster-alarm')) alarms += parseInt(m.querySelector('.chip-word').textContent);
                } else {
                    towers++;
                    if (m.classList.contains('marker-alarm')) alarms++;
                }
            }
            return [towers, alarms];
        }
        """;

    private async Task<(int Towers, int Alarms)> CountAsync(IPage page)
    {
        await page.WaitForTimeoutAsync(600);
        var counts = await page.EvaluateAsync<int[]>(Shown);
        return (counts[0], counts[1]);
    }

    private static async Task<SitePage> OpenMapAsync(MapSiteFixture site, Viewport viewport)
    {
        var browser = await site.OpenPageAsync(viewport);
        await browser.Page.GotoAsync("/map");
        await Expect(browser.Page.Locator(".map-canvas .leaflet-marker-icon").First).ToBeVisibleAsync();
        await RoleScreenTests.Settled(browser.Page);
        return browser;
    }

    [Theory]
    [InlineData("desktop")]
    [InlineData("phone")]
    public async Task Opens_on_the_alarm_and_never_hides_it(string viewport)
    {
        await using var browser = await OpenMapAsync(site, Viewport.Named(viewport));
        var page = browser.Page;
        var (near, alarms) = await CountAsync(page);
        Assert.Equal(1, alarms);
        await Expect(page.GetByRole(AriaRole.Status).Filter(new() { HasText = "outside this view" })).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Zoom to all" }).ClickAsync();
        var (all, stillOne) = await CountAsync(page);
        Assert.Equal(near, all);   // every tower has its place, in view or not
        Assert.Equal(1, stillOne);
        await Expect(page.Locator(".map-outside")).ToHaveTextAsync("");

        // As far out as it goes.
        for (var i = 0; i < 8; i++)
        {
            var out_ = page.Locator(".leaflet-control-zoom-out");
            if (await out_.GetAttributeAsync("aria-disabled") == "true") break;
            await out_.ClickAsync();
            await page.WaitForTimeoutAsync(350);
            Assert.Equal((all, 1), await CountAsync(page));
        }
        await Accessibility.AssertAsync(page, $"/map zoomed out on {viewport}", ".map-canvas");

        await page.GetByRole(AriaRole.Button, new() { Name = "Zoom to alarms" }).ClickAsync();
        Assert.Equal(1, (await CountAsync(page)).Alarms);
        await browser.AssertHealthyAsync();
    }

    [Fact]
    public async Task A_group_says_what_is_in_it_and_opens_with_the_keyboard()
    {
        await using var browser = await OpenMapAsync(site, Viewport.Desktop);
        var page = browser.Page;
        await page.GetByRole(AriaRole.Button, new() { Name = "Zoom to all" }).ClickAsync();
        await page.WaitForTimeoutAsync(600);

        var alarmGroup = page.Locator(".tower-cluster.cluster-alarm").First;
        await Expect(alarmGroup).ToHaveAttributeAsync("aria-label",
            new System.Text.RegularExpressions.Regex(@"towers: 1 in flood alarm, .*Show these towers\."));
        await Expect(alarmGroup.Locator(".chip-word")).ToHaveTextAsync("1 ALARM");
        // A group with a tower that was not heard says so, though most of it is armed: it does not look simply fine.
        var partly = page.Locator(".tower-cluster.cluster-armed.worst-unknown").First;
        await Expect(partly.Locator(".chip-word")).ToHaveTextAsync("1 NOT KNOWN");
        await Expect(partly).ToHaveAttributeAsync("aria-label",
            new System.Text.RegularExpressions.Regex("^1 NOT KNOWN, "));

        var pin = page.Locator($".device-marker.marker-alarm[aria-label^='{SiteFixture.AlarmDeviceName}']");
        for (var i = 0; i < 12 && await pin.CountAsync() == 0; i++)
        {
            await page.Locator(".tower-cluster.cluster-alarm").First.FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await page.WaitForTimeoutAsync(600);
        }
        await Expect(pin).ToBeVisibleAsync();
        await pin.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Open tower" })).ToBeVisibleAsync();
        await browser.AssertHealthyAsync();
    }

    [Fact]
    public async Task Towers_on_one_spot_are_listed()
    {
        await using var browser = await OpenMapAsync(site, Viewport.Desktop);
        var page = browser.Page;
        await page.GetByRole(AriaRole.Button, new() { Name = "Zoom to all" }).ClickAsync();
        await page.WaitForTimeoutAsync(600);

        var list = page.Locator(".leaflet-popup .map-popup");
        var spot = page.Locator($".tower-cluster[aria-label^='3 towers']");
        for (var i = 0; i < 12 && !await list.IsVisibleAsync(); i++)
        {
            await spot.First.FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await page.WaitForTimeoutAsync(600);
        }
        await Expect(list.GetByRole(AriaRole.Button)).ToHaveCountAsync(3);
        await Expect(list.GetByRole(AriaRole.Button).First).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Expect(list).ToHaveCountAsync(0);
        await browser.AssertHealthyAsync();
    }

    [Fact]
    public async Task The_released_app_has_every_pin_and_no_groups()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Phone);
        var page = browser.Page;
        await page.GotoAsync("/map?shell=mobile");
        await Expect(page.Locator(".map-canvas .device-marker").First).ToBeVisibleAsync();
        await RoleScreenTests.Settled(page);
        await page.WaitForTimeoutAsync(600);
        await Expect(page.Locator(".tower-cluster, .map-views, .marker-concern")).ToHaveCountAsync(0);
        Assert.Equal(await page.Locator(".rows > li").CountAsync(), await page.Locator(".map-canvas .device-marker").CountAsync());
        await browser.AssertHealthyAsync();
    }

    [Fact]
    public async Task The_grouping_rules_hold_for_any_towers()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Desktop);
        var page = browser.Page;
        await page.GotoAsync("/map");
        var found = await page.EvaluateAsync<JsonElement>("""
            async () => {
                const m = await import('/_content/RiverSentry.UI.Shared/js/mapClusters.js');
                let seed = 1;
                const random = () => (seed = (seed * 48271) % 2147483647) / 2147483647;
                const kinds = ['armed', 'armed', 'armed', 'unknown', 'offline', 'drill', 'alarm', 'alarm silent'];
                const problems = [];
                for (let round = 0; round < 50; round++) {
                    const towers = Array.from({ length: 300 }, (_, i) => ({
                        id: `${round}-${i}`, css: kinds[Math.floor(random() * kinds.length)],
                        concern: random() < .1 ? 'Disarmed' : null, demo: random() < .5,
                        lat: random(), lng: random(), x: random() * 1000, y: random() * 600
                    }));
                    const groups = m.cluster(towers, t => t, 72);
                    if (groups.reduce((n, g) => n + g.members.length, 0) !== towers.length) problems.push('towers lost');
                    for (const g of groups) {
                        const worst = Math.min(...g.members.map(m.level));
                        if (m.level(g.lead) !== worst) problems.push('a group is drawn calmer than its worst tower');
                        if (g.members.some(t => Math.hypot(t.x - g.at.x, t.y - g.at.y) >= 72)) problems.push('too far');
                    }
                }
                const at = (id, lat, lng, css = 'armed', demo = false) => ({ id, lat, lng, css, demo });
                const river = [at('a', 30, -99.3), at('b', 30.05, -99.1), at('c', 30.1, -98.9)];
                const far = [at('d', 33, -96), at('e', 29, -95)];
                const ids = list => m.opening(list).map(t => t.id).sort().join();
                return {
                    problems,
                    most: ids([...far, ...river]),
                    demoAlarm: ids([...river, at('f', 33, -96, 'alarm', true)]),
                    realAlarm: ids([at('g', 30, -99, 'alarm', true), at('h', 29, -95, 'alarm'), ...river]),
                    family: ids([{ ...at('i', 29, -95, 'alarm'), familyName: 'F' }, { ...at('j', 31, -98), familyName: 'F' }, ...river])
                };
            }
            """);
        Assert.Empty(found.GetProperty("problems").EnumerateArray().Select(p => p.GetString()));
        // Everything; only a real alarm narrows the view, to itself and its family.
        Assert.Equal("a,b,c,d,e", found.GetProperty("most").GetString());
        Assert.Equal("a,b,c,f", found.GetProperty("demoAlarm").GetString());
        Assert.Equal("h", found.GetProperty("realAlarm").GetString());
        Assert.Equal("i,j", found.GetProperty("family").GetString());
    }
}
