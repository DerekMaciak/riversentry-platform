using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>The central monitor, following, the inbox and the event history, on a phone and a large screen.</summary>
[Collection(SiteCollection.Name)]
public class MonitorScreenTests(SiteFixture site)
{
    private async Task ShotAsync(IPage page, string name)
    {
        var shots = Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS");
        if (!string.IsNullOrWhiteSpace(shots))
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"{name}.png"), FullPage = true });
    }

    [Theory]
    [InlineData("phone")]
    [InlineData("desktop")]
    public async Task The_monitor_shows_alarms_first_never_calls_a_silent_tower_armed_and_filters(string viewport)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named(viewport), Role.Admin);
        var page = browser.Page;
        await page.GotoAsync("/monitor");
        await RoleScreenTests.Settled(page);

        var alarm = page.Locator("main .alarm-banner", new() { HasText = SiteFixture.AlarmDeviceName });
        await Expect(alarm).ToContainTextAsync("FLOOD ALARM");
        await Expect(alarm).ToContainTextAsync("Current state not known");

        var silent = page.Locator(".monitor-row", new() { HasText = SiteFixture.SilentDeviceName });
        await Expect(silent).ToContainTextAsync("Never reported: state not known");
        await Expect(silent.Locator(".state-badge")).Not.ToContainTextAsync("Armed");
        await Expect(silent).Not.ToContainTextAsync("Health ok");
        await Expect(page.Locator(".monitor-row", new() { HasText = SiteFixture.PrivateDeviceName }))
            .ToContainTextAsync("Private");
        // A model without software is "Armed, not monitored": never counted or drawn as confirmed armed.
        var plain = page.Locator(".monitor-row", new() { HasText = "Plumtree Acres" });
        await Expect(plain.Locator(".state-badge")).ToHaveTextAsync("Armed, not monitored");
        await Expect(plain.Locator(".state-badge.armed")).ToHaveCountAsync(0);
        await Expect(plain).ToContainTextAsync("Does not report");
        await Expect(plain).Not.ToContainTextAsync("Health");
        await Expect(page.Locator("[data-tile=unmonitored]")).ToContainTextAsync("Armed, not monitored");
        await Expect(page.Locator("[data-tile=unmonitored] b")).Not.ToHaveTextAsync("0");
        await ShotAsync(page, $"monitor-{viewport}");

        // On a phone the towers are in the sheet at the bottom.
        await RoleScreenTests.OpenSheetAsync(page);
        await page.Locator(".monitor-filters summary").ClickAsync();
        await page.GetByLabel("Search", new() { Exact = true }).FillAsync("private house");
        await Expect(page.Locator(".monitor-row")).ToHaveCountAsync(1);
        // Filtering never hides an alarm.
        await Expect(alarm).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Clear filters" }).ClickAsync();
        await page.GetByLabel("Which towers").SelectOptionAsync("private");
        await Expect(page.Locator(".monitor-row")).ToHaveCountAsync(1);
        await browser.AssertHealthyAsync();
    }

    [Fact]
    public async Task The_large_screen_view_uses_the_whole_width()
    {
        await using var browser = await site.OpenPageAsync(new Viewport("wall", 1920, 1080, false), Role.Admin);
        var page = browser.Page;
        await page.GotoAsync("/monitor?view=wall");
        await RoleScreenTests.Settled(page);

        await Expect(page.Locator("nav.nav-rail")).ToBeHiddenAsync();
        Assert.True((await page.Locator(".monitor").BoundingBoxAsync())!.Width > 1700);
        await ShotAsync(page, "monitor-wall");
        await browser.AssertHealthyAsync();
    }

    [Fact]
    public async Task The_public_monitor_shows_no_private_tower()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Phone);
        var page = browser.Page;
        await page.GotoAsync("/monitor?shell=mobile");
        await RoleScreenTests.Settled(page);

        await Expect(page.Locator(".monitor-row", new() { HasText = SiteFixture.DeviceName })).ToBeVisibleAsync();
        await Expect(page.Locator("main")).Not.ToContainTextAsync(SiteFixture.PrivateDeviceName);
        await page.Locator(".monitor-row", new() { HasText = SiteFixture.DeviceName }).ClickAsync();
        Assert.Equal($"app://device/{site.DeviceId}", await browser.NextAppUrlAsync());
    }

    [Theory]
    [InlineData("phone")]
    [InlineData("desktop")]
    public async Task Follow_from_a_tower_then_change_and_remove_it(string viewport)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named(viewport), Role.Viewer);
        var page = browser.Page;
        await page.GotoAsync($"/device/{site.DeviceId}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Follow tower" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Following tower" })).ToBeVisibleAsync();

        await page.GotoAsync("/following");
        var card = page.Locator(".follow-card", new() { HasText = SiteFixture.DeviceName });
        await Expect(card).ToBeVisibleAsync();
        await Expect(page.Locator(".channel-note")).ToContainTextAsync("No push messages or e-mails are sent yet");
        var drills = card.GetByLabel("Drills and tests");
        await Expect(drills).Not.ToBeCheckedAsync();
        await drills.ClickAsync();
        await Expect(page.GetByText("Saved.")).ToBeVisibleAsync();
        await Expect(drills).ToBeCheckedAsync();
        await ShotAsync(page, $"following-{viewport}");

        await card.GetByRole(AriaRole.Button, new() { Name = "Unfollow" }).ClickAsync();
        await Expect(page.Locator(".follow-card")).ToHaveCountAsync(0);
        await browser.AssertHealthyAsync();
    }

    [Theory]
    [InlineData("phone")]
    [InlineData("desktop")]
    public async Task The_inbox_counts_unread_and_marks_them_read(string viewport)
    {
        var title = $"E2E notice {viewport}";
        var user = await site.DbAsync(db => db.Users.Where(u => u.ExternalId == site.People[Role.Owner].Id)
            .Select(u => u.Id).SingleAsync());
        await site.DbAsync(async db =>
        {
            db.UserNotifications.Add(new UserNotification
            {
                Id = Guid.NewGuid(), UserId = user, DeviceId = site.DeviceId, Kind = NotificationKind.NotHeard,
                Title = title, Body = "Its state is not known.", OccurredAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
                DedupKey = title
            });
            return await db.SaveChangesAsync();
        });
        try
        {
            await using var browser = await site.OpenPageAsync(Viewport.Named(viewport), Role.Owner);
            var page = browser.Page;
            await page.GotoAsync("/towers");
            await Expect(page.Locator(".bell:visible .bell-count")).ToHaveTextAsync("1");
            // The panel opens over the page, which may still be loading.
            await page.Locator(".bell:visible").ClickAsync();
            await Expect(page.Locator(".notification.unread", new() { HasText = title })).ToBeVisibleAsync();
            await ShotAsync(page, $"notifications-{viewport}");

            await page.GetByRole(AriaRole.Button, new() { Name = "Mark all as read" }).ClickAsync();
            await Expect(page.Locator(".notification.unread")).ToHaveCountAsync(0);
            await Expect(page.Locator(".bell:visible .bell-count")).ToHaveCountAsync(0);
            await browser.AssertHealthyAsync();
        }
        finally
        {
            await site.DbAsync(db => db.UserNotifications.Where(n => n.UserId == user).ExecuteDeleteAsync());
        }
    }

    [Theory]
    [InlineData("phone")]
    [InlineData("desktop")]
    public async Task Event_history_filters_and_exports(string viewport)
    {
        var record = new MaintenanceRecord
        {
            Id = Guid.NewGuid(), DeviceId = site.DeviceId, ServiceType = ServiceType.BatteryReplacement,
            PerformedAt = DateTime.UtcNow.AddHours(-1), PerformedBy = "E2E technician", Notes = $"e2e event {viewport}"
        };
        await site.DbAsync(async db =>
        {
            db.MaintenanceRecords.Add(record);
            return await db.SaveChangesAsync();
        });
        try
        {
            await using var browser = await site.OpenPageAsync(Viewport.Named(viewport), Role.Viewer);
            var page = browser.Page;
            await page.GotoAsync($"/device/{site.DeviceId}");
            await page.GetByRole(AriaRole.Link, new() { Name = "Event history" }).ClickAsync();
            await RoleScreenTests.Settled(page);
            var row = page.Locator(".events li", new() { HasText = record.Notes });
            await Expect(row).ToBeVisibleAsync();
            await ShotAsync(page, $"events-{viewport}");

            await page.GetByRole(AriaRole.Button, new() { Name = "Alarms", Exact = true }).ClickAsync();
            await Expect(row).ToHaveCountAsync(0);
            await page.GetByRole(AriaRole.Button, new() { Name = "All types and dates" }).ClickAsync();
            await Expect(row).ToBeVisibleAsync();

            var download = await page.RunAndWaitForDownloadAsync(
                () => page.GetByRole(AriaRole.Button, new() { Name = "Export CSV" }).ClickAsync());
            Assert.Contains(record.Notes!, await File.ReadAllTextAsync(await download.PathAsync()));
            await browser.AssertHealthyAsync();
        }
        finally
        {
            await site.DbAsync(db => db.MaintenanceRecords.Where(m => m.Id == record.Id).ExecuteDeleteAsync());
        }
    }
}
