using Microsoft.Playwright;
using RiverSentry.Api.IntegrationTests;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain.Entities;
using RiverSentry.TowerSimulator;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>Disabling a tower from the website, on a phone and a desktop, with the tower's answers.</summary>
[Collection(SiteCollection.Name)]
public class RemoteScreenTests(SiteFixture site)
{
    private async Task<(Device, RemoteTower)> AddTowerAsync()
    {
        var mac = "E2ED" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var keyId = Guid.NewGuid();
        var (text, hash) = TowerKeyText.Create(keyId);
        var identity = SimulatorKey.Create();
        var device = new Device
        {
            Id = Guid.NewGuid(), Name = "E2E remote " + mac[4..], MacAddress = mac, ProductTypeId = 2,
            GrandfatheredAt = DateTime.UtcNow, Latitude = 30.07, Longitude = -99.37, CreatedAt = DateTime.UtcNow,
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
        return (device, new RemoteTower(mac, text, identity));
    }

    [Theory]
    [InlineData("phone")]
    [InlineData("desktop")]
    public async Task The_owner_disables_a_tower_and_sees_it_confirmed_only_by_the_tower(string viewport)
    {
        var (device, tower) = await AddTowerAsync();
        using var api = new HttpClient { BaseAddress = new Uri(site.ApiUrl + "/") };
        await using var browser = await site.OpenPageAsync(Viewport.Named(viewport), Role.Admin);
        var page = browser.Page;
        await page.GotoAsync($"/device/{device.Id}");
        var panel = page.Locator(".remote-controls");

        // The first choice can come before the page is interactive, so it is made until it takes.
        await Expect(panel.Locator("#remote-action")).ToBeVisibleAsync();
        await page.WaitForTimeoutAsync(1500);
        await panel.Locator("#remote-action").SelectOptionAsync("disable");
        await panel.Locator("#remote-hours").FillAsync("2");
        await panel.Locator("#remote-hours").BlurAsync();
        await panel.Locator("#remote-reason").FillAsync("Bridge works this morning");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Review" }).ClickAsync();

        var send = panel.GetByRole(AriaRole.Button, new() { Name = "Send request" });
        await Expect(panel.Locator(".remote-confirm")).ToContainTextAsync("It stops protecting");
        await Expect(send).ToBeDisabledAsync();
        await panel.Locator("#remote-confirm").FillAsync(device.Name);
        await send.ClickAsync();

        var command = panel.Locator("li.remote-command");
        await Expect(command).ToHaveAttributeAsync("data-status", "requested");
        await Expect(panel.Locator(".not-protected")).ToHaveCountAsync(0);

        await tower.PollAsync(api);
        await Expect(command).ToHaveAttributeAsync("data-status", "delivered", new() { Timeout = 20_000 });
        await tower.PollAsync(api);
        await Expect(command).ToHaveAttributeAsync("data-status", "confirmed", new() { Timeout = 20_000 });
        await Expect(panel).ToContainTextAsync("NOT PROTECTED");

        await page.ReloadAsync();
        await Expect(page.Locator("main")).ToContainTextAsync("Disabled: not protecting");
        await Expect(page.Locator(".badge.disabled-tower").First).ToBeVisibleAsync();
        Assert.True(await page.EvaluateAsync<int>(
            "() => document.documentElement.scrollWidth - document.documentElement.clientWidth") <= 1);
        if (Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS") is { Length: > 0 } shots)
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"remote-{viewport}.png"), FullPage = true });
        await browser.AssertHealthyAsync();
    }
}
