using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RiverSentry.Contracts.DTOs;
using RiverSentry.Contracts.Requests;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Testing;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>Residential devices never appear on an anonymous route. Also: auditing through the running API.</summary>
public sealed class VisibilityTests : IAsyncLifetime
{
    private const string MaintenanceKey = "integration-test-key";
    private readonly TestDatabase _database = new();
    private WebApplicationFactory<Program> _factory = null!;

    private readonly Family _home = new() { Id = Guid.NewGuid(), Name = "Private residence", Address = "1 Hidden Lane" };
    private readonly Family _camp = new() { Id = Guid.NewGuid(), Name = "Camp with a house" };
    private Device _house = null!;
    private Device _caretaker = null!;
    private Device _hiddenTower = null!;
    private Device _sharedHouse = null!;
    private Device _tower = null!;

    public async Task InitializeAsync()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:DefaultConnection", _database.ConnectionString);
            builder.UseSetting("Maintenance:ApiKey", MaintenanceKey);
        });
        await WithDbAsync(async db =>
        {
            var residential = await db.ProductTypes.Where(t => t.Code == "RG-1A").Select(t => t.Id).SingleAsync();
            _house = Database.NewDevice("HOUSE0000001", _home.Id, residential);
            _caretaker = Database.NewDevice("HOUSE0000002", _camp.Id, residential);
            _tower = Database.NewDevice("TOWER0000001", _camp.Id);
            _hiddenTower = Database.NewDevice("TOWER0000002", _camp.Id);
            _hiddenTower.PublicVisibility = false;
            _sharedHouse = Database.NewDevice("SHARED000003", _camp.Id, residential);
            _sharedHouse.PublicVisibility = true;

            db.AddRange(_home, _camp, _house, _caretaker, _tower, _hiddenTower, _sharedHouse);
            foreach (var device in new[] { _house, _tower })
            {
                db.DeviceStatuses.Add(new DeviceStatus { Id = Guid.NewGuid(), DeviceId = device.Id });
                db.AlertEvents.Add(new AlertEvent { Id = Guid.NewGuid(), DeviceId = device.Id });
            }
            return await db.SaveChangesAsync();
        });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _database.DisposeAsync();
    }

    private async Task<T> WithDbAsync<T>(Func<RiverSentryDbContext, Task<T>> work)
    {
        using var scope = _factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<RiverSentryDbContext>());
    }

    private Guid[] Private => [_house.Id, _caretaker.Id, _hiddenTower.Id];

    [Theory]
    [InlineData("/api/devices")]
    [InlineData("/api/devices/markers")]
    [InlineData("/api/alerts")]
    [InlineData("/api/alerts/active")]
    [InlineData("/api/families")]
    public async Task Lists_leave_private_devices_out(string route)
    {
        var body = await _factory.CreateClient().GetStringAsync(route);

        foreach (var id in Private) Assert.DoesNotContain(id.ToString(), body);
        Assert.DoesNotContain("HOUSE000000", body);
        Assert.DoesNotContain("Private residence", body);
        Assert.DoesNotContain("Hidden Lane", body);
    }

    [Fact]
    public async Task Public_devices_are_still_listed_and_the_owner_can_publish_a_house()
    {
        var client = _factory.CreateClient();
        var devices = await client.GetFromJsonAsync<List<DeviceDto>>("/api/devices");
        var alerts = await client.GetFromJsonAsync<List<AlertEventDto>>("/api/alerts/active");

        Assert.Contains(devices!, d => d.Id == _tower.Id);
        Assert.Contains(devices!, d => d.Id == _sharedHouse.Id);
        Assert.Equal(_tower.Id, Assert.Single(alerts!).DeviceId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/detail")]
    [InlineData("/status")]
    public async Task A_private_device_cannot_be_read_by_its_id(string suffix)
    {
        var client = _factory.CreateClient();

        foreach (var id in Private)
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/devices/{id}{suffix}")).StatusCode);
    }

    [Fact]
    public async Task Families_and_counts_cover_public_devices_only()
    {
        var client = _factory.CreateClient();
        var camp = await client.GetFromJsonAsync<DeviceFamilyDto>($"/api/families/{_camp.Id}");
        var stats = await client.GetFromJsonAsync<DashboardStats>("/api/dashboard/stats");
        var devices = await client.GetFromJsonAsync<List<DeviceDto>>("/api/devices");

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/families/{_home.Id}")).StatusCode);
        Assert.Equal(2, camp!.DeviceCount);
        Assert.Equal(devices!.Count, stats!.TotalDevices);
        Assert.Equal(SeedData.GetFamilies().Length + 1, stats.TotalFamilies);
    }

    [Fact]
    public async Task Changes_made_through_the_API_are_audited_with_the_caller_and_the_route()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", MaintenanceKey);

        using var response = await client.PostAsJsonAsync("/api/maintenance?note=ignored", new CreateMaintenanceRequest
        {
            DeviceId = _tower.Id, ServiceType = ServiceType.Relocation, PerformedAt = DateTime.UtcNow,
            NewLatitude = 30.5, NewLongitude = -99.5
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var entries = await WithDbAsync(db => db.AuditEntries
            .Where(a => a.ActorType == ActorType.MaintenanceKey).ToListAsync());
        Assert.All(entries, a => Assert.Equal("POST /api/maintenance", a.Source));
        Assert.Contains(entries, a => a is { EntityType: "MaintenanceRecord", Action: "Created" });
        var moved = Assert.Single(entries, a => a.EntityType == "Device");
        Assert.Contains("30.5", moved.NewValues);
        Assert.NotNull(await WithDbAsync(db => db.Devices
            .Where(d => d.Id == _tower.Id).Select(d => d.ManuallyEditedAt).SingleAsync()));
    }
}
