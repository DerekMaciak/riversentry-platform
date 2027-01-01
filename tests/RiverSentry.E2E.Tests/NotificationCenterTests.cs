using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>The panel behind the bell: by mouse, finger, keyboard and screen reader, in dark and light.</summary>
[Collection(SiteCollection.Name)]
public class NotificationCenterTests(SiteFixture site)
{
    private static async Task ShotAsync(IPage page, string name)
    {
        var shots = Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS");
        if (!string.IsNullOrWhiteSpace(shots))
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{name}.png") });
    }

    private Task<Guid> OwnerAsync() => site.DbAsync(db => db.Users
        .Where(u => u.ExternalId == site.People[Role.Owner].Id).Select(u => u.Id).SingleAsync());

    /// <summary>An unverified water alarm that is on, at a tower last heard yesterday, and a fault.</summary>
    private Task<int> SeedAsync(Guid user, Guid incident) => site.DbAsync(async db =>
    {
        // Other tests leave lines behind (remote commands tell owners).
        await db.UserNotifications.Where(n => n.UserId == user).ExecuteDeleteAsync();
        var now = DateTime.UtcNow;
        db.Add(new Incident { Id = incident, ScopeId = site.FamilyId, StartedAt = now, UpdatedAt = now });
        db.Add(new IncidentTower
        {
            Id = Guid.NewGuid(), IncidentId = incident, DeviceId = site.AlarmDeviceId,
            AlarmKind = (byte)TowerAlarmKind.Water, Cause = (byte)TowerCause.WaterSensor, OnReceivedAt = now,
            IsActive = true
        });
        db.Add(new UserNotification
        {
            Id = Guid.NewGuid(), UserId = user, DeviceId = site.AlarmDeviceId, Kind = NotificationKind.Alarm,
            SubjectId = incident, Title = $"Flood alarm: {SiteFixture.AlarmDeviceName}",
            Body = $"Water detected at {SiteFixture.AlarmDeviceName}", Verified = false, OccurredAt = now,
            CreatedAt = now, DedupKey = $"a:{incident}"
        });
        db.Add(new UserNotification
        {
            Id = Guid.NewGuid(), UserId = user, DeviceId = site.DeviceId, Kind = NotificationKind.Fault,
            Title = $"Fault reported: {SiteFixture.DeviceName}", Body = "Battery", OccurredAt = now.AddMinutes(-5),
            CreatedAt = now.AddMinutes(-5), DedupKey = $"f:{incident}"
        });
        return await db.SaveChangesAsync();
    });

    private Task CleanAsync(Guid user, Guid incident) => site.DbAsync(async db =>
    {
        await db.UserNotifications.Where(n => n.UserId == user).ExecuteDeleteAsync();
        await db.IncidentTowers.Where(t => t.IncidentId == incident).ExecuteDeleteAsync();
        return await db.Incidents.Where(i => i.Id == incident).ExecuteDeleteAsync();
    });

    // Text in the panel with too little contrast (WCAG 1.4.3), and controls under 44px (2.5.8 asks 24).
    private const string Audit = """
        () => {
            const rgb = c => { const m = c.match(/[\d.]+/g).map(Number); return { r: m[0], g: m[1], b: m[2], a: m[3] ?? 1 }; };
            const lum = c => [c.r, c.g, c.b].map(v => v / 255)
                .map(v => v <= .04045 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4)
                .reduce((sum, v, i) => sum + v * [.2126, .7152, .0722][i], 0);
            const behind = el => {
                for (; el; el = el.parentElement) {
                    const c = rgb(getComputedStyle(el).backgroundColor);
                    if (c.a > .9) return c;
                }
                return rgb(getComputedStyle(document.body).backgroundColor);
            };
            const panel = document.querySelector('.notify-panel');
            const bad = [];
            for (const el of panel.querySelectorAll('*')) {
                if (!el.checkVisibility() || el.closest('.sr-only, option, [disabled]')) continue;
                if (![...el.childNodes].some(n => n.nodeType === 3 && n.textContent.trim())) continue;
                const style = getComputedStyle(el);
                const [a, b] = [lum(rgb(style.color)), lum(behind(el))];
                const ratio = (Math.max(a, b) + .05) / (Math.min(a, b) + .05);
                const size = parseFloat(style.fontSize);
                const large = size >= 24 || size >= 18.66 && Number(style.fontWeight) >= 700;
                if (ratio < (large ? 3 : 4.5)) bad.push(`contrast ${ratio.toFixed(2)}: ${el.textContent.trim().slice(0, 40)}`);
            }
            for (const el of panel.querySelectorAll('button, a.btn, select, summary')) {
                if (!el.checkVisibility()) continue;
                const box = el.getBoundingClientRect();
                if (box.height < 44 || box.width < 44) bad.push(`small: ${el.textContent.trim().slice(0, 40)} ${box.width}x${box.height}`);
            }
            if (panel.scrollWidth > panel.clientWidth) {
                const edge = panel.getBoundingClientRect().left + panel.clientWidth - parseFloat(getComputedStyle(panel).paddingRight);
                const wide = [...panel.querySelectorAll('*')].filter(e => e.checkVisibility() && e.getBoundingClientRect().right > edge + 1);
                bad.push(`scrolls sideways by ${panel.scrollWidth - panel.clientWidth}: ` + wide.slice(0, 5).map(e => `${e.tagName.toLowerCase()}.${e.className} ${Math.round(e.getBoundingClientRect().width)} '${e.textContent.trim().slice(0, 25)}'`).join(', '));
            }
            return bad;
        }
        """;

    private static Task<bool> FocusInPanelAsync(IPage page) =>
        page.EvaluateAsync<bool>("() => !!document.activeElement.closest('.notify-panel')");

    [Theory]
    [InlineData("phone")]
    [InlineData("desktop")]
    public async Task The_panel_opens_over_the_page_pins_the_alarm_and_works_by_keyboard(string viewport)
    {
        var user = await OwnerAsync();
        var incident = Guid.NewGuid();
        await SeedAsync(user, incident);
        try
        {
            await using var browser = await site.OpenPageAsync(Viewport.Named(viewport), Role.Owner);
            var page = browser.Page;
            await page.GotoAsync("/towers");
            // The long tower list is slow the first time the website runs.
            await Expect(page.Locator("main .statebox[role=status]")).ToHaveCountAsync(0, new() { Timeout = 60_000 });
            var bell = page.Locator(".bell:visible");
            await Expect(bell).ToHaveAttributeAsync("aria-label", "Alarm on. Notifications: 2 unread");
            await Expect(page.Locator(".alarm-said[aria-live=assertive]")).ToContainTextAsync("Alarm on. Flood alarm");

            await bell.FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            var panel = page.GetByRole(AriaRole.Dialog, new() { Name = "Notifications" });
            await Expect(panel).ToBeFocusedAsync();
            Assert.EndsWith("/towers", page.Url);
            await Expect(bell).ToHaveAttributeAsync("aria-expanded", "true");
            await Expect(panel).ToContainTextAsync("The tower sirens and lights are the warning.");

            var pinned = panel.Locator(".feed-pinned .entry");
            await Expect(pinned).ToContainTextAsync("Alarm on · nothing current from the tower");
            await Expect(pinned).ToContainTextAsync("Unverified");
            await Expect(panel.Locator(".feed-items .entry")).ToContainTextAsync("State now not known");

            // The alarm line is read on its own and can arrive after the bell; the panel moves under it then.
            await Expect(page.Locator(".header-alarm")).ToBeVisibleAsync();
            var box = (await panel.BoundingBoxAsync())!;
            if (viewport == "phone")
            {
                // The whole screen under the alarm line, which stays in sight.
                var line = (await page.Locator(".header-alarm").BoundingBoxAsync())!;
                Assert.Equal((0f, 390f), (box.X, box.Width));
                Assert.Equal(line.Y + line.Height, box.Y, 1f);
                Assert.Equal(844, box.Y + box.Height, 1f);
            }
            else Assert.True(box.Width < 460);

            foreach (var theme in new[] { "dark", "light" })
            {
                await page.EvaluateAsync("t => document.documentElement.dataset.theme = t", theme);
                Assert.Empty(await page.EvaluateAsync<string[]>(Audit));
                await ShotAsync(page, $"panel-{viewport}-{theme}");
            }

            // Tab never leaves the dialog, in either direction.
            for (var i = 0; i < 20; i++)
            {
                await page.Keyboard.PressAsync(i < 14 ? "Tab" : "Shift+Tab");
                Assert.True(await FocusInPanelAsync(page), $"focus left the panel at step {i}");
            }

            // Reading does not take the alarm away, and the focus stays on its entry.
            await pinned.GetByRole(AriaRole.Button, new() { Name = "Mark as read:" }).PressAsync("Enter");
            await Expect(pinned.Locator(".notification.unread")).ToHaveCountAsync(0);
            await Expect(pinned.Locator(".notification")).ToBeFocusedAsync();
            await Expect(panel.Locator(".feed-said")).ToHaveTextAsync("Marked as read.");

            await panel.GetByRole(AriaRole.Button, new() { Name = "Faults", Exact = true }).PressAsync("Enter");
            await Expect(panel.Locator(".feed-said")).ToHaveTextAsync("1 entry shown, and 1 on now above.");
            await panel.GetByRole(AriaRole.Button, new() { Name = "Admin", Exact = true }).ClickAsync();
            await Expect(panel.Locator(".feed-empty")).ToContainTextAsync("No remote commands here");
            await Expect(pinned).ToBeVisibleAsync();
            await panel.GetByRole(AriaRole.Button, new() { Name = "All", Exact = true }).ClickAsync();
            await Expect(panel.Locator(".feed-items .entry")).ToHaveCountAsync(1);
            await panel.GetByRole(AriaRole.Button, new() { Name = "Mark all as read" }).ClickAsync();
            await Expect(panel.GetByRole(AriaRole.Button, new() { Name = "Mark all as read" })).ToHaveCountAsync(0);
            await Expect(panel.Locator(".notification.unread")).ToHaveCountAsync(0);
            Assert.True(await FocusInPanelAsync(page), "focus was lost with the button");
            await Expect(pinned).ToBeVisibleAsync();
            await ShotAsync(page, $"panel-{viewport}-read");

            await page.Keyboard.PressAsync("Escape");
            await Expect(panel).ToHaveCountAsync(0);
            await Expect(bell).ToBeFocusedAsync();
            await Expect(bell.Locator(".bell-count")).ToHaveTextAsync("!");

            await page.GotoAsync("/notifications");
            await RoleScreenTests.Settled(page);
            await Expect(page.Locator("main .feed-pinned")).ToContainTextAsync("Alarm on");
            await page.Locator("main").GetByLabel("Area").SelectOptionAsync(site.AreaId.ToString());
            await Expect(page.Locator("main .feed-items .entry")).ToHaveCountAsync(1);
            await ShotAsync(page, $"notification-page-{viewport}");
            await browser.AssertHealthyAsync();
        }
        finally
        {
            await CleanAsync(user, incident);
        }
    }

    [Fact]
    public async Task An_alarm_that_starts_while_a_page_is_open_is_announced_and_following_says_how()
    {
        var user = await OwnerAsync();
        var incident = Guid.NewGuid();
        await using var browser = await site.OpenPageAsync(Viewport.Desktop, Role.Owner);
        var page = browser.Page;
        try
        {
            await page.GotoAsync($"/device/{site.DeviceId}");
            await page.GetByRole(AriaRole.Button, new() { Name = "Follow tower" }).ClickAsync();
            await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Following tower" })).ToBeVisibleAsync();
            await page.GotoAsync("/following");
            var card = page.Locator(".follow-card", new() { HasText = SiteFixture.DeviceName });
            await Expect(card).ToContainTextAsync("in River Sentry only");
            await card.GetByLabel("Alarms").ClickAsync();
            await Expect(card).ToContainTextAsync("Alarms are off for this follow.");
            await ShotAsync(page, "following-how");
            await card.GetByRole(AriaRole.Button, new() { Name = "Unfollow" }).ClickAsync();
            await Expect(page.Locator(".follow-card")).ToHaveCountAsync(0);

            var said = page.Locator(".alarm-said[aria-live=assertive]");
            await Expect(said).ToHaveTextAsync("");
            await SeedAsync(user, incident);
            // Read again every half minute.
            await Expect(said).ToContainTextAsync("Alarm on. Flood alarm", new() { Timeout = 45_000 });
            await browser.AssertHealthyAsync();
        }
        finally
        {
            await CleanAsync(user, incident);
        }
    }
}
