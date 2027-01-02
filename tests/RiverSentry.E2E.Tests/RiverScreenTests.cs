using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using RiverSentry.Domain.Enums;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>
/// The map page during a demo flood: one alarm panel, the replay that never passes for now, a real alarm over both,
/// and counts that agree with the tower list.
/// </summary>
public sealed class RiverScreenTests(DemoSiteFixture site) : IClassFixture<DemoSiteFixture>
{
    private const string WideFont = "*:not(.leaflet-container *) { font-family: Verdana, 'DejaVu Sans', sans-serif !important; }";

    [Fact]
    public async Task A_flood_is_replayed_and_a_real_alarm_takes_over()
    {
        await SetAlarmAsync(DeviceState.Armed, DateTime.UtcNow);
        await using var admin = await site.OpenPageAsync(Viewport.Desktop, Role.Admin);
        var page = admin.Page;
        await page.GotoAsync("/admin");
        await page.GetByRole(AriaRole.Button, new() { Name = "Load demo data" }).ClickAsync();
        await Expect(page.GetByText("Demo data is loaded and calm.")).ToBeVisibleAsync(new() { Timeout = 180_000 });
        await page.GetByRole(AriaRole.Button, new() { Name = "Play flood" }).ClickAsync();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (await site.DbAsync(db => Task.FromResult(db.Incidents.Count())) < 20 && clock.Elapsed < TimeSpan.FromMinutes(3))
            await Task.Delay(500);
        await Task.Delay(3000);

        await page.GotoAsync("/");
        await RoleScreenTests.Settled(page);
        await page.AddStyleTagAsync(new() { Content = WideFont });

        // One panel, plainly a simulation; the line under the header and the notice would only say it again.
        var sim = page.Locator(".rv-alarm.sim");
        await Expect(sim).ToContainTextAsync("SIMULATION: FLOOD ALARM");
        await Expect(page.Locator(".rv-alarm.real")).ToHaveCountAsync(0);
        await Expect(page.Locator(".header-alarm")).ToBeHiddenAsync();
        await Expect(page.Locator(".simulation-banner")).ToBeHiddenAsync();
        await Expect(page.Locator(".rv-replay")).ToHaveCountAsync(0);

        // The made-up alarms have a count of their own; the red one holds only the real alarm.
        var red = int.Parse(await page.Locator("[data-tile=alarm] b").InnerTextAsync());
        var made = int.Parse(await page.Locator("[data-tile=sim] b").InnerTextAsync());
        Assert.Equal(0, red); // no real alarm yet: only the simulation runs
        Assert.True(made > 100, $"simulated count {made}");
        // It says since when and where, and its towers are never dressed as really alarming.
        await Expect(sim).ToContainTextAsync("since");
        await Expect(sim).ToContainTextAsync("Where: first warned at Demo ");
        await Expect(page.Locator(".monitor-row .state-badge.sim-alarm").First).ToContainTextAsync("SIMULATED ALARM");
        await Expect(page.Locator(".monitor-row", new() { HasText = "Demo " }).Locator(".state-badge.alarm")).ToHaveCountAsync(0);

        // The river is drawn from the site's own file: the tests have no map tiles.
        await Expect(page.Locator(".rv-map path.rv-water").First).ToBeAttachedAsync();
        await Expect(page.Locator(".rv-timeline li")).ToHaveCountAsync(20);

        // The counts are the tower list's counts.
        var counts = new Dictionary<string, string>();
        foreach (var tile in await page.Locator("[data-tile]").AllAsync())
            counts[(await tile.GetAttributeAsync("data-tile"))!] = (await tile.Locator("b").InnerTextAsync()).Trim();

        // Looking back is said to be looking back, and live is one press away.
        await page.GetByRole(AriaRole.Button, new() { Name = "Previous warning" }).ClickAsync();
        var replay = page.Locator(".rv-replay");
        await Expect(replay).ToContainTextAsync("REPLAY of");
        await Expect(replay).ToContainTextAsync("Not the current state");
        await Expect(page.Locator(".rv-note")).ToContainTextAsync("Counts are live, not the replay");
        await Expect(sim).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Back to live" }).ClickAsync();
        await Expect(replay).ToHaveCountAsync(0);

        // The line under the header, the overview and the tower list say the same numbers.
        await using (var other = await site.OpenPageAsync(Viewport.Desktop, Role.Admin))
        {
            await other.Page.GotoAsync("/towers");
            await RoleScreenTests.Settled(other.Page);
            await Expect(other.Page.Locator(".header-alarm")).ToContainTextAsync($"{counts["sim"]} towers and ");
            foreach (var (word, key) in new[] { ("Alarm", "alarm"), ("Simulated", "sim"), ("Armed", "armed"), ("Fault", "fault"), ("Unknown", "unknown") })
                await Expect(other.Page.Locator(".chip", new() { HasTextRegex = new Regex($@"^\s*{word} \(") })).ToHaveTextAsync($"{word} ({counts[key]})");
        }
        await Expect(sim).ToContainTextAsync($"{counts["sim"]} demo towers and ");

        var slider = page.GetByRole(AriaRole.Slider, new() { Name = "Time in the alarm" });
        await slider.FocusAsync();
        await page.Keyboard.PressAsync("Home");
        await Expect(replay).ToBeVisibleAsync();
        await Expect(page.Locator(".rv-timeline li.yet").First).ToContainTextAsync("Not yet warned");
        await Expect(page.Locator(".rv-name.waiting").First).ToContainTextAsync("not yet warned");

        // A real alarm ends the replay, is said on its own above the simulation, and stops the simulation's replay.
        await SetAlarmAsync(DeviceState.AlarmWater, DateTime.UtcNow);
        await Expect(page.Locator(".rv-alarm.real")).ToContainTextAsync(SiteFixture.AlarmDeviceName, new() { Timeout = 45_000 });
        await Expect(replay).ToHaveCountAsync(0);
        await Expect(page.Locator(".rv-left")).ToContainTextAsync("real alarm");
        await Expect(page.Locator(".rv-alarm").First).ToHaveClassAsync(new Regex(@"\breal\b"));
        await Expect(sim).ToBeVisibleAsync();
        await Expect(page.Locator(".rv-alarm.real")).Not.ToContainTextAsync("SIMULATION");
        await Expect(page.Locator(".rv-bar")).ToContainTextAsync("only the live map is shown");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Replay" })).ToHaveCountAsync(0);
        await admin.AssertHealthyAsync();

        // Last heard alarming long ago: still an alarm, and said not to be known.
        await SetAlarmAsync(DeviceState.AlarmWater, DateTime.UtcNow.AddDays(-1));
        await page.GotoAsync("/monitor");
        await RoleScreenTests.Settled(page);
        var unheard = page.Locator(".rv-alarm.real.unheard");
        await Expect(unheard).ToContainTextAsync("FLOOD ALARM");
        await Expect(unheard).ToContainTextAsync("Current state not known");
        await SetAlarmAsync(DeviceState.Armed, DateTime.UtcNow);

        // The same numbers on the tower list, whose chips say "Word (n)".
        await page.GotoAsync("/towers");
        await RoleScreenTests.Settled(page);
        foreach (var (word, key) in new[] { ("Offline", "offline"), ("Disarmed", "disarmed"), ("Disabled", "disabled-tower"), ("Drill", "drill") })
            await Expect(page.Locator(".chip", new() { HasTextRegex = new Regex($@"^\s*{word} \(") })).ToHaveTextAsync($"{word} ({counts[key]})");

        // With reduced motion nothing plays by itself; the same moments are stepped through.
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        await page.GotoAsync("/");
        await RoleScreenTests.Settled(page);
        await Expect(page.Locator(".rv-playbutton")).ToBeHiddenAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Previous warning" })).ToBeVisibleAsync();

        // A phone: the counts and the map are on the first screen.
        await using var phone = await site.OpenPageAsync(Viewport.Phone, Role.Admin);
        await phone.Page.GotoAsync("/");
        await RoleScreenTests.Settled(phone.Page);
        await phone.Page.AddStyleTagAsync(new() { Content = WideFont });
        var armed = (await phone.Page.Locator("[data-tile=armed]").BoundingBoxAsync())!;
        var map = (await phone.Page.Locator(".rv-map").BoundingBoxAsync())!;
        Assert.True(armed.Y + armed.Height < Viewport.Phone.Height && map.Y + 120 < Viewport.Phone.Height,
            $"Counts end at {armed.Y + armed.Height:F0}, the map starts at {map.Y:F0}.");
        var layout = await phone.Page.EvaluateAsync<JsonElement>(RoleScreenTests.Measure);
        Assert.True(layout.GetProperty("wide").GetInt32() <= 1);
        Assert.Empty(layout.GetProperty("small").EnumerateArray());
        await phone.Page.GetByRole(AriaRole.Button, new() { Name = "Show towers and warnings" }).ClickAsync();
        await Expect(phone.Page.Locator(".monitor-row").First).ToBeVisibleAsync();
        await phone.AssertHealthyAsync();
    }

    private Task<int> SetAlarmAsync(DeviceState state, DateTime heard) => site.DbAsync(async db =>
    {
        var tower = db.Devices.Single(d => d.Id == site.AlarmDeviceId);
        tower.State = state;
        tower.LastStatusAt = heard;
        return await db.SaveChangesAsync();
    });
}
