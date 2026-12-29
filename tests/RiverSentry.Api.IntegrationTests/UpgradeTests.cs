using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>A database as origin/main leaves it, with data, brought up to date.</summary>
public sealed class UpgradeTests
{
    /// <summary>The newest migration on origin/main.</summary>
    private const string OnMain = "20260909122010_MergeSeptemberTowerData";

    [Fact]
    public async Task An_existing_database_upgrades_without_losing_anything()
    {
        await using var database = Database.Empty();
        await database.RunAsync(db => db.GetService<IMigrator>().MigrateAsync(OnMain));

        // What main's startup seeding and use of the system leave behind, written with main's columns only.
        var devices = SeedData.GetDevices();
        foreach (var d in devices)
            await database.SqlAsync($"""
                INSERT INTO Devices (Id, Name, MacAddress, ProductTypeId, FamilyId, Latitude, Longitude, Altitude,
                    Elevation, WaterElevation, HeightAboveWater, LocationDescription, InstalledAt, LastServiceAt,
                    CreatedAt, ApiKeyHash, State, IsOnline, WifiConnected, FirmwareVersion, HardwareVersion)
                VALUES ({d.Id}, {d.Name}, {d.MacAddress}, {d.ProductTypeId}, {d.FamilyId}, {d.Latitude},
                    {d.Longitude}, {d.Altitude}, {d.Elevation}, {d.WaterElevation}, {d.HeightAboveWater},
                    {d.LocationDescription}, {d.InstalledAt}, {d.LastServiceAt}, {d.CreatedAt}, '', 1, 1, 0,
                    '1.0.0', '1.0.0')
                """);
        var tower = devices[0];
        var user = Guid.NewGuid();
        var family = SeedData.GetFamilies()[0].Id;
        await database.SqlAsync($"INSERT INTO Users (Id, ExternalId, Email, CreatedAt) VALUES ({user}, 'x', 'x@example.test', SYSUTCDATETIME())");
        await database.SqlAsync($"INSERT INTO Subscriptions (Id, UserId, DeviceId, IsActive, CreatedAt) VALUES (NEWID(), {user}, {tower.Id}, 1, SYSUTCDATETIME())");
        await database.SqlAsync($"INSERT INTO DeviceStatuses (Id, DeviceId, State, MainVolts, BatteryVolts, WaterWitch1, WaterWitch2, WifiConnected, NtpSync, ReceivedAt) VALUES (NEWID(), {tower.Id}, 1, 12.5, 12.2, 0, 0, 1, 1, SYSUTCDATETIME())");
        await database.SqlAsync($"INSERT INTO MaintenanceRecords (Id, DeviceId, ServiceType, PerformedAt, CreatedAt) VALUES (NEWID(), {tower.Id}, 1, SYSUTCDATETIME(), SYSUTCDATETIME())");
        await database.SqlAsync($"UPDATE Families SET WebsiteUrl = 'https://camp.example.test' WHERE Id = {family}");
        var familiesBefore = await database.QueryAsync(db =>
            db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM Families").SingleAsync());

        await database.RunAsync(db => db.Database.MigrateAsync());

        // The migration itself must not touch a row: before seeding, everything is still there.
        await database.RunAsync(async db =>
        {
            Assert.Equal(familiesBefore, await db.Families.CountAsync());
            Assert.Equal(2, await db.ProductTypes.CountAsync(t => t.IsPublicByDefault));
            Assert.Equal(devices.Length, await db.Devices.CountAsync());
        });

        await database.SeedAsync();

        await database.RunAsync(async db =>
        {
            Assert.Equal(devices.Length, await db.Devices.CountAsync());
            Assert.Equal(1, await db.Subscriptions.CountAsync());
            Assert.Equal(1, await db.DeviceStatuses.CountAsync());
            Assert.Equal(1, await db.MaintenanceRecords.CountAsync());
            Assert.False((await db.Users.SingleAsync()).IsPlatformAdmin);
            Assert.Equal("https://camp.example.test", (await db.Families.SingleAsync(f => f.Id == family)).WebsiteUrl);
            Assert.False(await db.Devices.AnyAsync(d => d.ManuallyEditedAt != null));
            Assert.False(await db.Families.AnyAsync(f => f.ManuallyEditedAt != null));
            Assert.False(await db.ProductTypes.AnyAsync(t => t.ManuallyEditedAt != null));
            Assert.True(await db.Devices.AllAsync(d => d.PublicVisibility ?? d.ProductType.IsPublicByDefault));
            Assert.Equal(7, await db.ProductTypes.CountAsync());
        });
    }
}
