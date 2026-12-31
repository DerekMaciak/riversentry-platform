using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using RiverSentry.Api.IntegrationTests;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain.Entities;
using RiverSentry.TowerSimulator;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>Choosing which other families' towers a family follows, on a phone and a desktop.</summary>
[Collection(SiteCollection.Name)]
public class FollowScreenTests(SiteFixture site) : IAsyncLifetime
{
    private readonly List<Guid> _added = [];

    public Task InitializeAsync() => Task.CompletedTask;

    /// <summary>The database is shared, and other tests count the private towers in it.</summary>
    public async Task DisposeAsync() => await site.DbAsync(async db =>
    {
        db.RemoveRange(await db.Devices.Where(d => _added.Contains(d.Id)).ToListAsync());
        return await db.SaveChangesAsync();
    });

    private async Task<(Device, FollowerTower)> AddTowerAsync(Family family, string name, double latitude)
    {
        var mac = "E2EF" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var keyId = Guid.NewGuid();
        var (text, hash) = TowerKeyText.Create(keyId);
        var identity = SimulatorKey.Create();
        var device = new Device
        {
            Id = Guid.NewGuid(), Name = name, MacAddress = mac, ProductTypeId = 2, FamilyId = family.Id,
            GrandfatheredAt = DateTime.UtcNow, Latitude = latitude, Longitude = -99.37, CreatedAt = DateTime.UtcNow,
            // Kept off the public lists, which other tests count on.
            PublicVisibility = false
        };
        await site.DbAsync(db =>
        {
            db.AddRange(device,
                new TowerKey { Id = keyId, DeviceId = device.Id, SecretHash = hash, CreatedAt = DateTime.UtcNow },
                new TowerIdentityKey
                {
                    Id = Guid.NewGuid(), DeviceId = device.Id, Algorithm = 1, PublicKey = identity.PublicKey,
                    SealingPublicKey = SimulatorKey.Create().PublicKey, KeyId = identity.KeyId,
                    Status = IdentityKeyStatus.Active, Provenance = KeyProvenance.Technician,
                    RegisteredAt = DateTime.UtcNow
                });
            return db.SaveChangesAsync();
        });
        _added.Add(device.Id);
        return (device, new FollowerTower(mac, text, identity));
    }

    [Theory]
    [InlineData("phone")]
    [InlineData("desktop")]
    public async Task An_administrator_picks_a_tower_and_sees_applied_only_after_the_tower_signs(string viewport)
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var here = new Family { Id = Guid.NewGuid(), Name = "E2E follow " + tag };
        var there = new Family { Id = Guid.NewGuid(), Name = "E2E upstream " + tag };
        await site.DbAsync(db =>
        {
            db.AddRange(here, there);
            return db.SaveChangesAsync();
        });
        var (_, follower) = await AddTowerAsync(here, "Follower " + tag, 30.07);
        var (source, _) = await AddTowerAsync(there, // The longest name a tower takes, with nowhere to break: it must wrap on a phone.
            "UPSTREAMBRIDGENORTHBANKSID" + tag, 30.12);

        using var api = new HttpClient { BaseAddress = new Uri(site.ApiUrl + "/") };
        await using var browser = await site.OpenPageAsync(Viewport.Named(viewport), Role.Admin);
        var page = browser.Page;
        await page.GotoAsync($"/families/{here.Id}/follow");
        await Expect(page.Locator("main")).ToContainTextAsync("No other family's tower triggers this one.");

        await Expect(page.Locator(".follow-rule")).ToContainTextAsync("any one");
        var picker = page.Locator(".picker");
        await Expect(page.Locator(".follow-map-card .leaflet-container")).ToBeVisibleAsync();
        // The page is drawn before it can be used.
        await page.WaitForTimeoutAsync(1500);
        await picker.GetByLabel("Search by tower, family or area").FillAsync("nothing " + tag);
        await Expect(picker.GetByRole(AriaRole.Status)).ToHaveTextAsync("No tower to add matches that search.");
        await picker.GetByLabel("Search by tower, family or area").FillAsync("upstream " + tag);
        await Expect(picker.Locator(".pick-list li")).ToHaveCountAsync(1);
        // A tower that has not been chosen is never drawn as ticked.
        await Expect(picker.Locator(".pick-list input:checked")).ToHaveCountAsync(0);
        await picker.Locator(".pick-list input").ClickAsync();
        await Expect(page.Locator(".follow-map-card .device-marker.follow-chosen")).ToHaveCountAsync(1);
        await page.GetByRole(AriaRole.Button, new() { Name = "Review 1 change" }).ClickAsync();

        var dialog = page.GetByRole(AriaRole.Alertdialog).Or(page.GetByRole(AriaRole.Dialog));
        await Expect(dialog).ToContainTextAsync("any one");
        await Expect(dialog).ToContainTextAsync(source.Name);
        await Expect(dialog).ToContainTextAsync("(new)");
        await Expect(dialog).ToContainTextAsync("It will not sound for");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();

        var followed = page.Locator(".followed li");
        await Expect(followed).ToContainTextAsync("Not yet confirmed");
        var member = page.Locator(".followers li");
        await Expect(member.Locator(".badge")).ToHaveTextAsync("WAITING");

        for (var i = 0; i < 3; i++) await follower.PollAsync(api);
        await page.ReloadAsync();
        await Expect(member.Locator(".badge")).ToHaveTextAsync("APPLIED");
        Assert.True(await page.EvaluateAsync<int>(
            "() => document.documentElement.scrollWidth - document.documentElement.clientWidth") <= 1);
        if (Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS") is { Length: > 0 } shots)
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"follow-{viewport}.png"), FullPage = true });

        follower.ChangeOnSite();
        await follower.PollAsync(api);
        await page.ReloadAsync();
        await Expect(member.Locator(".badge")).ToHaveTextAsync("NEEDS A DECISION");

        await page.GotoAsync("/triggers");
        var trigger = page.Locator(".trigger-list li").Filter(new() { HasText = source.Name });
        await Expect(trigger).ToContainTextAsync("Triggers 1 family");
        await Expect(trigger).ToContainTextAsync(here.Name);
        await Expect(trigger).ToContainTextAsync("RS-1B");

        await page.GotoAsync("/river-map");
        await Expect(page.Locator(".follow-map-card .leaflet-container")).ToBeVisibleAsync();
        await page.WaitForTimeoutAsync(1500);
        await page.Locator(".river-pick select").SelectOptionAsync(source.Id.ToString());
        var quiet = page.Locator(".river-result li").Filter(new() { HasText = here.Name });
        await Expect(quiet).ToContainTextAsync("Sounds");
        // The pins carry only tags; the key under the map says in words who sets off whom.
        var key = page.Locator(".follow-map-card .map-key");
        await Expect(key).ToContainTextAsync($"WET: {source.Name}");
        await Expect(key.Locator(".key-arrow")).ToContainTextAsync(here.Name);
        await Expect(key).ToContainTextAsync($"SOUNDS: {here.Name}");
        if (Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS") is { Length: > 0 } maps)
            await page.ScreenshotAsync(new() { Path = Path.Combine(maps, $"river-{viewport}.png"), FullPage = true });

        await page.GetByRole(AriaRole.Button, new() { Name = "Edit connections" }).ClickAsync();
        await page.Locator(".river-edit").GetByRole(AriaRole.Button, new() { Name = $"Stop {here.Name} sounding" })
            .ClickAsync();
        await Expect(page.Locator(".river-draft")).ToContainTextAsync("Removal");
        await page.GetByRole(AriaRole.Button, new() { Name = "Publish these changes" }).ClickAsync();
        await Expect(page.Locator("main")).ToContainTextAsync("Waiting for towers to confirm");
        await Expect(page.Locator(".river-draft")).ToHaveCountAsync(0);
        await browser.AssertHealthyAsync();
    }
}
