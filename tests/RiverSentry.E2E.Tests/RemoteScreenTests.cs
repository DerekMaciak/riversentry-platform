using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Playwright;
using RiverSentry.Api.IntegrationTests;
using RiverSentry.Contracts.DTOs.V1;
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

    [Fact]
    public async Task The_page_says_where_a_command_carried_by_a_phone_is()
    {
        var (device, tower) = await AddTowerAsync();
        using var api = new HttpClient { BaseAddress = new Uri(site.ApiUrl + "/") };
        api.DefaultRequestHeaders.Add("X-Test-User", site.People[Role.Admin].Id);
        async Task<T> PostAsync<T>(string path, object? body = null)
        {
            using var response = await api.PostAsJsonAsync(path, body);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<T>(new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
        }
        Task<RemoteCarryResultDto> ReportAsync(IEnumerable<byte[]> answers, RemoteHandedDto? handed = null) =>
            PostAsync<RemoteCarryResultDto>("api/v1/remote/carry/report", new RemoteCarryReportDto(
                answers.Select(a => new RemoteCarriedAnswerDto(Convert.ToHexString(a), 0)).ToList(),
                handed is null ? [] : [handed]));

        await ReportAsync([tower.Status()]);
        await PostAsync<RemoteRequestedDto>("api/v1/remote/commands",
            new RemoteRequestDto("disable", device.Id, null, 2, 2, "Carried to the tower", device.Name));

        await using var browser = await site.OpenPageAsync(Viewport.Named("phone"), Role.Admin);
        var page = browser.Page;
        await page.GotoAsync($"/device/{device.Id}");
        var command = page.Locator(".remote-controls li.remote-command");
        var badge = command.Locator(".badge");
        var slow = new LocatorAssertionsToHaveTextOptions { Timeout = 20_000 };
        await Expect(badge).ToHaveTextAsync("QUEUED", slow);

        var held = Assert.Single(
            (await PostAsync<RemoteCarryDto>("api/v1/remote/carry/collect")).Commands, c => c.TowerId == device.Id);
        await Expect(badge).ToHaveTextAsync("ON A PHONE", slow);

        foreach (var frame in held.Certificates.Append(held.Frame)) tower.Receive(Convert.FromHexString(frame));
        await ReportAsync([], new RemoteHandedDto(held.Id, held.Node));
        await Expect(badge).ToHaveTextAsync("DELIVERED", slow);
        await Expect(page.Locator(".remote-controls .not-protected")).ToHaveCountAsync(0);

        tower.Uptime += 5;
        await ReportAsync(tower.Answers);
        await Expect(badge).ToHaveTextAsync("APPLIED", slow);
        await Expect(page.Locator(".remote-controls")).ToContainTextAsync("NOT PROTECTED");
        await browser.AssertHealthyAsync();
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
        await Expect(command.Locator(".badge")).ToHaveTextAsync("QUEUED");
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
