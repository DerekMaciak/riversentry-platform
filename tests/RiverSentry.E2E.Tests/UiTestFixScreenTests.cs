using Microsoft.Playwright;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>Faults found by testing the whole website by hand.</summary>
[Collection(SiteCollection.Name)]
public class UiTestFixScreenTests(SiteFixture site)
{
    private static async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(path);
        await RoleScreenTests.Settled(page);
    }

    [Fact]
    public async Task A_tower_with_a_report_but_no_old_status_row_opens()
    {
        var id = Guid.NewGuid();
        var now = DateTime.UtcNow;
        await site.DbAsync(db =>
        {
            db.Devices.Add(new Device
            {
                Id = id, Name = "Zz report only tower", MacAddress = "E2E0000000F1", ProductTypeId = 2,
                FamilyId = site.FamilyId, Latitude = 30.07, Longitude = -99.37, State = DeviceState.Armed,
                IsOnline = true, CreatedAt = now, LastStatusAt = now, GrandfatheredAt = now
            });
            db.TowerReports.Add(new TowerReport
            {
                Id = Guid.NewGuid(), DeviceId = id, GatewayDeviceId = id, MeasuredAt = now, ReceivedAt = now,
                State = 1, HealthFormat = 1, HealthOverall = 1
            });
            return db.SaveChangesAsync();
        });
        try
        {
            await using var browser = await site.OpenPageAsync(Viewport.Desktop, Role.Owner);
            var page = browser.Page;
            await OpenAsync(page, $"/device/{id}");

            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Zz report only tower" })).ToBeVisibleAsync();
            await Expect(page.Locator(".kv > div", new() { Has = page.GetByText("Wi-Fi", new() { Exact = true }) })).ToContainTextAsync("Unknown");
            await browser.AssertHealthyAsync();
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

    [Fact]
    public async Task River_map_is_offered_only_to_those_who_may_open_it()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Desktop, Role.Owner);
        await OpenAsync(browser.Page, "/more");

        await Expect(browser.Page.Locator("main").GetByRole(AriaRole.Link, new() { Name = "Trigger towers" })).ToBeVisibleAsync();
        await Expect(browser.Page.Locator("a[href$='river-map']")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Dates_the_wrong_way_round_are_said_and_not_searched()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Desktop, Role.Owner);
        var page = browser.Page;
        await OpenAsync(page, "/events");

        await page.Locator("#event-from").FillAsync("2030-01-05");
        await page.Locator("#event-to").FillAsync("2030-01-01");
        await page.GetByRole(AriaRole.Button, new() { Name = "Apply dates" }).ClickAsync();

        await Expect(page.GetByText("The From date is after the To date.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_closed_confirm_dialog_gives_the_keyboard_back()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Desktop, Role.Admin);
        var page = browser.Page;
        await OpenAsync(page, "/account");

        var opener = page.GetByRole(AriaRole.Button, new() { Name = "Delete my account" });
        await opener.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.GetByRole(AriaRole.Alertdialog).GetByRole(AriaRole.Button, new() { Name = "Cancel" })).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");

        await Expect(page.GetByRole(AriaRole.Alertdialog)).ToHaveCountAsync(0);
        await Expect(opener).ToBeFocusedAsync();
    }
}
