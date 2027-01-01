using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>Six families alarming at once.</summary>
public sealed class ManyAlarmsSiteFixture : SiteFixture, IAsyncLifetime
{
    async Task IAsyncLifetime.InitializeAsync()
    {
        await InitializeAsync();
        await DbAsync(db =>
        {
            var now = DateTime.UtcNow;
            for (var i = 1; i <= 6; i++)
            {
                var family = new Family { Id = Guid.NewGuid(), Name = $"E2E flooded family {i}" };
                db.Families.Add(family);
                db.Devices.Add(new Device
                {
                    Id = Guid.NewGuid(), Name = $"E2E wet tower {i}", MacAddress = $"E2A{i:D9}", FamilyId = family.Id,
                    ProductTypeId = 2, GrandfatheredAt = now, Latitude = 30.0 + i * 0.01, Longitude = -99.3,
                    State = DeviceState.AlarmWater, IsOnline = true, CreatedAt = now, LastStatusAt = now
                });
            }
            return db.SaveChangesAsync();
        });
    }
}

/// <summary>A real flood of many families is a short list that still names every one of them.</summary>
public sealed class AlarmFloodScreenTests(ManyAlarmsSiteFixture site) : IClassFixture<ManyAlarmsSiteFixture>
{
    [Theory]
    [InlineData("/")]
    [InlineData("/alerts")]
    public async Task Many_alarms_are_summed_up_and_every_family_is_named(string path)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Phone, Role.Admin);
        var page = browser.Page;
        await page.GotoAsync(path);
        await RoleScreenTests.Settled(page);

        var shown = page.Locator("main .alarm-banner:visible");
        await Expect(shown.First).ToContainTextAsync("FLOOD ALARM");
        Assert.InRange(await shown.CountAsync(), 1, 3);

        await page.Locator("main summary", new() { HasText = "families named" }).ClickAsync();
        var names = page.Locator("main .rv-names p");
        for (var i = 1; i <= 6; i++) await Expect(names).ToContainTextAsync($"E2E flooded family {i}");

        // And every banner is one press away.
        await page.Locator("main summary", new() { HasText = "more alarm" }).ClickAsync();
        Assert.True(await shown.CountAsync() >= 7);
        await browser.AssertHealthyAsync();
    }
}
