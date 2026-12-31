using Microsoft.Playwright;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>Its own site: these add alarms and records that other tests must not see.</summary>
[CollectionDefinition(Name)]
public sealed class RefreshCollection : ICollectionFixture<SiteFixture>
{
    public const string Name = "refresh";
}

/// <summary>
/// One alarm wording on every screen, the alarm line beside the notification panel, and the older list screens
/// that the data tables replaced.
/// </summary>
[Collection(RefreshCollection.Name)]
public class RefreshScreenTests(SiteFixture site)
{
    private static async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(path);
        await RoleScreenTests.Settled(page);
    }

    [Fact]
    public async Task A_high_water_alert_is_called_that_and_not_a_flood_alarm()
    {
        var id = Guid.NewGuid();
        await site.DbAsync(db =>
        {
            db.AlertEvents.Add(new AlertEvent
            {
                Id = id, DeviceId = site.SilentDeviceId, AlarmType = AlarmType.HighWaterAlarm,
                Severity = AlertSeverity.Warning, TriggeredAt = DateTime.UtcNow.AddMinutes(-5)
            });
            return db.SaveChangesAsync();
        });
        try
        {
            await using var browser = await site.OpenPageAsync(Viewport.Desktop);
            var page = browser.Page;
            foreach (var path in new[] { "/monitor", "/alerts", "/" })
            {
                await OpenAsync(page, path);
                var banner = page.Locator("main .alarm-banner", new() { HasText = SiteFixture.SilentDeviceName });
                await Expect(banner).ToContainTextAsync("HIGH WATER ALARM");
                await Expect(banner).Not.ToContainTextAsync("FLOOD ALARM");
            }
        }
        finally
        {
            await site.DbAsync(db =>
            {
                db.AlertEvents.Remove(db.AlertEvents.Single(a => a.Id == id));
                return db.SaveChangesAsync();
            });
        }
    }

    [Theory]
    [InlineData("phone")]
    [InlineData("desktop")]
    public async Task The_alarm_line_stays_in_sight_while_the_notification_panel_is_open(string size)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named(size), Role.Admin);
        var page = browser.Page;
        await OpenAsync(page, "/towers");
        var line = page.Locator(".header-alarm");
        await Expect(line).ToBeVisibleAsync();

        await page.Locator(".bell").ClickAsync();
        await Expect(page.Locator(".notify-panel")).ToBeVisibleAsync();

        // In sight means nothing is drawn over it.
        Assert.True(await line.EvaluateAsync<bool>("""
            line => { const box = line.getBoundingClientRect();
                return [0.1, 0.5, 0.9].every(x => line.contains(document.elementFromPoint(box.left + box.width * x, box.top + box.height / 2))); }
            """), "Something covers the alarm line.");
    }

    [Theory]
    [InlineData("/users", "/admin/users", "Users & access")]
    [InlineData("/families", "/admin/families", "Families")]
    [InlineData("/areas", "/admin/areas", "Areas")]
    [InlineData("/device-types", "/admin/device-types", "Device types")]
    [InlineData("/api-clients", "/admin/api-clients", "Licensed clients")]
    [InlineData("/audit", "/admin/audit", "Audit log")]
    public async Task An_administrator_following_an_old_address_arrives_at_the_table(string old, string table, string heading)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Desktop, Role.Admin);
        var page = browser.Page;

        await page.GotoAsync(old);

        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(table + "$"));
        await Expect(page.Locator("main h1")).ToHaveTextAsync(heading);
        // The redirect keeps the website's look and the chosen theme.
        await Expect(page.Locator("html[data-look=new][data-theme]")).ToHaveCountAsync(1);
        await browser.AssertHealthyAsync();
    }

    [Fact]
    public async Task Somebody_who_manages_a_family_keeps_the_list_of_what_they_manage()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Desktop, Role.Owner);
        var page = browser.Page;

        await OpenAsync(page, "/users");
        await Expect(page.Locator("main a.row", new() { HasText = site.FamilyName })).ToBeVisibleAsync();
        await OpenAsync(page, "/families");
        await Expect(page.Locator("main a.row", new() { HasText = site.FamilyName })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Editing_a_device_type_keeps_not_defined_apart_from_not_fitted()
    {
        var id = await site.DbAsync(async db =>
        {
            var type = new ProductType { Code = "ZZ-9", Name = "Undefined type", IsActive = true };
            db.ProductTypes.Add(type);
            await db.SaveChangesAsync();
            return type.Id;
        });

        await using var browser = await site.OpenPageAsync(Viewport.Desktop, Role.Admin);
        var page = browser.Page;
        await OpenAsync(page, "/admin/device-types");
        await page.GetByRole(AriaRole.Button, new() { Name = "Edit ZZ-9" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.GetByLabel("Name", new() { Exact = true }).FillAsync("Renamed type");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(page.GetByText("Saved.")).ToBeVisibleAsync();

        var saved = await site.DbAsync(db => Task.FromResult(db.ProductTypes.Single(t => t.Id == id)));
        Assert.Equal("Renamed type", saved.Name);
        Assert.Null(saved.HasWaterSensor);
        Assert.Null(saved.HasCellular);
    }
}
