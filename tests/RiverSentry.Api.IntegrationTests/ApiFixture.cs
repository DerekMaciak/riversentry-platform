using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Testing;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>
/// The real API on a throwaway SQL Server database, migrated and seeded by its own startup code,
/// plus a few test towers that cover every state and every optional field.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    private readonly TestDatabase _database = new();
    private WebApplicationFactory<Program> _factory = null!;

    /// <summary>A tower with every optional field filled in.</summary>
    public Guid FullDeviceId { get; } = Guid.NewGuid();

    /// <summary>A tower with every optional field empty.</summary>
    public Guid BareDeviceId { get; } = Guid.NewGuid();

    /// <summary>One tower per DeviceState value.</summary>
    public Dictionary<DeviceState, Guid> DeviceByState { get; } = [];

    public string DatabaseName => _database.Name;

    public HttpClient CreateClient() => _factory.CreateClient(
        new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    public async Task<T> WithDbAsync<T>(Func<RiverSentryDbContext, Task<T>> work)
    {
        using var scope = _factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<RiverSentryDbContext>());
    }

    public async Task InitializeAsync()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:DefaultConnection", _database.ConnectionString);
        });
        await WithDbAsync(async db =>
        {
            var family = SeedData.GetFamilies()[0];
            var now = DateTime.UtcNow;

            db.Devices.Add(new Device
            {
                Id = FullDeviceId, Name = "Contract full", MacAddress = "TEST00000001",
                ProductTypeId = 1, FamilyId = family.Id, Notes = "note",
                Latitude = 30.1, Longitude = -99.2, Altitude = 500.5, Elevation = 1700, WaterElevation = 1680,
                HeightAboveWater = 20, LocationDescription = "Bridge", State = DeviceState.Armed, IsOnline = true,
                LastStatusAt = now, LastCommunicationCheckAt = now, InstalledAt = now,
                FirmwareVersion = "1.0.0", HardwareVersion = "V1", CreatedAt = now
            });
            db.Devices.Add(new Device
            {
                Id = BareDeviceId, Name = "Contract bare", MacAddress = "TEST00000002",
                ProductTypeId = 1, Latitude = 30.2, Longitude = -99.3, CreatedAt = now
            });

            var number = 10;
            foreach (var state in Enum.GetValues<DeviceState>())
            {
                var id = Guid.NewGuid();
                DeviceByState[state] = id;
                db.Devices.Add(new Device
                {
                    Id = id, Name = $"Contract state {state}", MacAddress = $"TEST000000{number++}",
                    // Heard just now, from a model that reports: each state is passed on as it is.
                    ProductTypeId = 2, Latitude = 30.3, Longitude = -99.4, State = state, CreatedAt = now,
                    LastStatusAt = now, GrandfatheredAt = now
                });
            }

            db.DeviceStatuses.Add(new DeviceStatus
            {
                Id = Guid.NewGuid(), DeviceId = FullDeviceId, State = DeviceState.Armed,
                MainVolts = 12.6, BatteryVolts = 12.3, WaterWitch1 = true, WifiConnected = true, ReceivedAt = now
            });

            return await db.SaveChangesAsync();
        });
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null) await _factory.DisposeAsync();
        await _database.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "api";
}
