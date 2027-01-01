using Microsoft.EntityFrameworkCore;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>Startup seeding updates what nobody has touched and leaves a person's changes alone.</summary>
public sealed class SeedingTests : IAsyncLifetime
{
    private Database _db = null!;
    private static readonly Device[] Seed = SeedData.GetDevices();
    private static readonly Guid Retired = SeedData.GetRetiredDeviceIds()[0];

    public async Task InitializeAsync() => _db = await Database.CreateAsync();
    public async Task DisposeAsync() => await _db.DisposeAsync();

    private Task<Device?> Find(Guid id) =>
        _db.QueryAsync(db => db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id));

    private Task Edit(Guid id, Action<Device> change) => _db.RunAsync(async db =>
    {
        change(await db.Devices.SingleAsync(d => d.Id == id));
        await db.SaveChangesAsync();
    });

    /// <summary>Makes a record look as an older version of the seed data left it, untouched since.</summary>
    private Task PretendOlderSeed(Guid id, string oldName) => _db.RunAsync(async db =>
    {
        var baseline = await db.SeedBaselines.SingleAsync(b => b.EntityKey == id.ToString());
        var current = (await db.Devices.AsNoTracking().SingleAsync(d => d.Id == id)).Name;
        baseline.Values = baseline.Values.Replace($"\"Name\":\"{current}\"", $"\"Name\":\"{oldName}\"");
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlAsync($"UPDATE Devices SET Name = {oldName} WHERE Id = {id}");
    });

    [Fact]
    public async Task A_new_database_has_every_seed_record_and_none_marked_as_edited()
    {
        await _db.RunAsync(async db =>
        {
            Assert.Equal(Seed.Length, await db.Devices.CountAsync());
            Assert.False(await db.Devices.AnyAsync(d => d.ManuallyEditedAt != null));
            Assert.False(await db.Families.AnyAsync(f => f.ManuallyEditedAt != null));
            Assert.False(await db.ProductTypes.AnyAsync(t => t.ManuallyEditedAt != null));
            Assert.Equal(SeedData.GetFamilies().Length, await db.Families.CountAsync());
        });
    }

    [Fact]
    public async Task Restarting_changes_and_audits_nothing()
    {
        var before = await _db.QueryAsync(db => db.AuditEntries.CountAsync());

        await _db.SeedAsync();
        await _db.SeedAsync();

        Assert.Equal(before, await _db.QueryAsync(db => db.AuditEntries.CountAsync()));
    }

    [Fact]
    public async Task The_model_and_the_migrations_agree()
        => Assert.False(await _db.QueryAsync(db => Task.FromResult(db.Database.HasPendingModelChanges())));

    [Fact]
    public async Task A_record_nobody_edited_follows_the_seed_data_and_the_change_is_audited()
    {
        var seed = Seed[0];
        await PretendOlderSeed(seed.Id, "Old name");

        await _db.SeedAsync(developmentSystem: true);

        var device = await Find(seed.Id);
        Assert.Equal(seed.Name, device!.Name);
        Assert.Null(device.ManuallyEditedAt);
        var entry = (await _db.AuditAsync(seed.Id.ToString())).Last(a => a.Action == "Updated");
        Assert.Equal(ActorType.Seed, entry.ActorType);
        Assert.Contains("Old name", entry.OldValues);
        Assert.Contains(seed.Name, entry.NewValues);
    }

    [Fact]
    public async Task Outside_development_existing_names_positions_and_heights_are_kept_and_other_seed_changes_still_apply()
    {
        var seed = Seed[0];
        var family = SeedData.GetFamilies()[0];
        // An older seed gave this tower and family other names; nobody has touched them since.
        await PretendOlderSeed(seed.Id, "Site tower");
        await PretendOlderFamilySeed(family.Id, "Customer site");
        await _db.SqlAsync($"DELETE FROM SeedBaselines WHERE EntityKey = {Seed[1].Id.ToString()}");
        await _db.SqlAsync($"UPDATE Devices SET Name = {"Before baselines"}, Latitude = 31, Elevation = 1 WHERE Id = {Seed[1].Id}");
        // Untouched since an older seed put it somewhere else: the baseline and the row agree.
        await PretendOlderSeedPosition(Seed[2].Id, 31.5, -98.5);
        await PretendOlderSeedHeights(Seed[0].Id, 900, 890);

        await _db.SeedAsync();

        Assert.Equal("Site tower", (await Find(seed.Id))!.Name);
        Assert.Equal("Before baselines", (await Find(Seed[1].Id))!.Name);
        Assert.Equal(31, (await Find(Seed[1].Id))!.Latitude);
        Assert.Equal(1, (await Find(Seed[1].Id))!.Elevation);
        var surveyed = (await Find(Seed[0].Id))!;
        Assert.Equal((900d, 890d, 10d), (surveyed.Elevation!.Value, surveyed.WaterElevation!.Value, surveyed.HeightAboveWater!.Value));
        Assert.Null(surveyed.ManuallyEditedAt);
        var placed = (await Find(Seed[2].Id))!;
        Assert.Equal((31.5, -98.5), (placed.Latitude, placed.Longitude));
        Assert.Null(placed.ManuallyEditedAt);
        var kept = await FindFamily(family.Id);
        Assert.Equal("Customer site", kept.Name);
        Assert.Null(kept.ManuallyEditedAt);
    }

    [Fact]
    public async Task A_development_system_moves_towers_nobody_has_moved()
    {
        var untouched = Seed[1];
        var edited = Seed[2];
        await PretendOlderSeedPosition(untouched.Id, 31.5, -98.5);
        await _db.SqlAsync($"UPDATE Devices SET Latitude = 31.25 WHERE Id = {edited.Id}");

        await _db.SeedAsync(developmentSystem: true);

        var moved = (await Find(untouched.Id))!;
        Assert.Equal((untouched.Latitude, untouched.Longitude), (moved.Latitude, moved.Longitude));
        Assert.Equal(31.25, (await Find(edited.Id))!.Latitude);
    }

    private Task PretendOlderSeedPosition(Guid id, double latitude, double longitude) => _db.RunAsync(async db =>
    {
        await RewriteBaseline(db, id, new() { ["Latitude"] = latitude, ["Longitude"] = longitude });
        await db.Database.ExecuteSqlAsync(
            $"UPDATE Devices SET Latitude = {latitude}, Longitude = {longitude} WHERE Id = {id}");
    });

    [Fact]
    public async Task A_development_system_changes_heights_nobody_has_changed()
    {
        var untouched = Seed[0];
        var edited = Seed[1];
        await PretendOlderSeedHeights(untouched.Id, 900, 890);
        await _db.SqlAsync($"UPDATE Devices SET Elevation = 901 WHERE Id = {edited.Id}");

        await _db.SeedAsync(developmentSystem: true);

        var changed = (await Find(untouched.Id))!;
        Assert.Equal((untouched.Elevation, untouched.WaterElevation, untouched.HeightAboveWater),
            (changed.Elevation, changed.WaterElevation, changed.HeightAboveWater));
        Assert.Equal(901, (await Find(edited.Id))!.Elevation);
    }

    private Task PretendOlderSeedHeights(Guid id, double elevation, double water) => _db.RunAsync(async db =>
    {
        var height = elevation - water;
        var altitude = elevation * 0.3048;
        await RewriteBaseline(db, id, new()
        {
            ["Elevation"] = elevation, ["WaterElevation"] = water, ["HeightAboveWater"] = height, ["Altitude"] = altitude
        });
        await db.Database.ExecuteSqlAsync(
            $"UPDATE Devices SET Elevation = {elevation}, WaterElevation = {water}, HeightAboveWater = {height}, Altitude = {altitude} WHERE Id = {id}");
    });

    private static async Task RewriteBaseline(RiverSentryDbContext db, Guid id, Dictionary<string, double> changes)
    {
        var baseline = await db.SeedBaselines.SingleAsync(b => b.EntityKey == id.ToString());
        var values = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string?>>(baseline.Values)!;
        foreach (var (field, value) in changes)
            values[field] = value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        baseline.Values = System.Text.Json.JsonSerializer.Serialize(
            new SortedDictionary<string, string?>(values, StringComparer.Ordinal));
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_development_system_renames_rows_nobody_has_changed()
    {
        var family = SeedData.GetFamilies()[0];
        var edited = SeedData.GetFamilies()[1];
        await PretendOlderFamilySeed(family.Id, "Older name");
        await _db.SqlAsync($"UPDATE Families SET Name = {"Set by an administrator"} WHERE Id = {edited.Id}");

        await _db.SeedAsync(developmentSystem: true);

        Assert.Equal(family.Name, (await FindFamily(family.Id)).Name);
        Assert.Equal("Set by an administrator", (await FindFamily(edited.Id)).Name);
    }

    private Task<Family> FindFamily(Guid id) =>
        _db.QueryAsync(db => db.Families.AsNoTracking().SingleAsync(f => f.Id == id));

    private Task PretendOlderFamilySeed(Guid id, string oldName) => _db.RunAsync(async db =>
    {
        var baseline = await db.SeedBaselines.SingleAsync(b => b.EntityKey == id.ToString());
        var current = (await db.Families.AsNoTracking().SingleAsync(f => f.Id == id)).Name;
        baseline.Values = baseline.Values.Replace($"\"Name\":\"{current}\"", $"\"Name\":\"{oldName}\"");
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlAsync($"UPDATE Families SET Name = {oldName} WHERE Id = {id}");
    });

    [Fact]
    public async Task An_edit_through_the_application_survives_restarts()
    {
        var seed = Seed[1];
        await Edit(seed.Id, d => { d.Name = "Renamed by owner"; d.FamilyId = null; });
        Assert.NotNull((await Find(seed.Id))!.ManuallyEditedAt);

        await _db.SeedAsync();

        var device = await Find(seed.Id);
        Assert.Equal("Renamed by owner", device!.Name);
        Assert.Null(device.FamilyId);
    }

    [Fact]
    public async Task An_edit_made_directly_in_the_database_survives_restarts()
    {
        var seed = Seed[2];
        await _db.SqlAsync($"UPDATE Devices SET Latitude = 31.5 WHERE Id = {seed.Id}");

        await _db.SeedAsync();

        var device = await Find(seed.Id);
        Assert.Equal(31.5, device!.Latitude);
        Assert.NotNull(device.ManuallyEditedAt);
    }

    [Fact]
    public async Task Runtime_changes_do_not_count_as_edits()
    {
        var seed = Seed[3];
        await Edit(seed.Id, d => { d.State = DeviceState.Offline; d.LastStatusAt = DateTime.UtcNow; });

        Assert.Null((await Find(seed.Id))!.ManuallyEditedAt);
    }

    [Fact]
    public async Task A_device_a_person_deleted_is_not_added_again()
    {
        var seed = Seed[4];
        await _db.RunAsync(async db =>
        {
            db.Devices.Remove(await db.Devices.SingleAsync(d => d.Id == seed.Id));
            await db.SaveChangesAsync();
        });

        await _db.SeedAsync();

        Assert.Null(await Find(seed.Id));
    }

    private static Device Former(Guid id, string mac)
    {
        var device = Database.NewDevice(mac);
        device.Id = id;
        return device;
    }

    [Fact]
    public async Task A_retired_device_nobody_edited_is_removed()
    {
        await _db.SaveAsync(Former(Retired, "RETIRED00001"));

        await _db.SeedAsync();

        Assert.Null(await Find(Retired));
        Assert.Contains(await _db.AuditAsync(Retired.ToString()),
            a => a.Action == "Deleted" && a.ActorType == ActorType.Seed);
    }

    [Fact]
    public async Task A_retired_device_somebody_edited_is_kept()
    {
        await _db.SaveAsync(Former(Retired, "RETIRED00001"));
        await Edit(Retired, d => d.Name = "Still in the field");

        await _db.SeedAsync();

        Assert.Equal("Still in the field", (await Find(Retired))!.Name);
    }

    [Fact]
    public async Task A_first_start_keeps_a_recorded_relocation_but_refreshes_other_devices()
    {
        var moved = Seed[5];
        var stale = Seed[6];
        await _db.SqlAsync($"DELETE FROM SeedBaselines");
        await _db.SqlAsync($"UPDATE Devices SET Latitude = 31.25, Longitude = -98.5 WHERE Id = {moved.Id}");
        await _db.SqlAsync($"UPDATE Devices SET Name = {"Stale"} WHERE Id = {stale.Id}");
        await _db.SaveAsync(new MaintenanceRecord
        {
            Id = Guid.NewGuid(), DeviceId = moved.Id, ServiceType = ServiceType.Relocation,
            PerformedAt = DateTime.UtcNow, NewLatitude = 31.25, NewLongitude = -98.5
        });

        await _db.SeedAsync(developmentSystem: true);

        Assert.Equal(31.25, (await Find(moved.Id))!.Latitude);
        Assert.Equal(stale.Name, (await Find(stale.Id))!.Name);
    }

    [Fact]
    public async Task Edited_families_and_device_types_are_left_alone()
    {
        var familyId = SeedData.GetFamilies()[0].Id;
        await _db.RunAsync(async db =>
        {
            (await db.Families.SingleAsync(f => f.Id == familyId)).Name = "Family's own name";
            (await db.ProductTypes.SingleAsync(t => t.Code == "CT-1A")).HasLights = true;
            await db.SaveChangesAsync();
        });
        await _db.SqlAsync($"UPDATE ProductTypes SET Name = {"Edited by SQL"} WHERE Code = {"CS-1A"}");

        await _db.SeedAsync();

        await _db.RunAsync(async db =>
        {
            Assert.Equal("Family's own name", (await db.Families.SingleAsync(f => f.Id == familyId)).Name);
            Assert.True((await db.ProductTypes.SingleAsync(t => t.Code == "CT-1A")).HasLights);
            Assert.Equal("Edited by SQL", (await db.ProductTypes.SingleAsync(t => t.Code == "CS-1A")).Name);
        });
    }

    [Fact]
    public async Task A_website_a_family_added_is_not_cleared_by_seed_data_without_one()
    {
        var familyId = SeedData.GetFamilies()[1].Id;
        await _db.SqlAsync($"UPDATE Families SET WebsiteUrl = {"https://example.test"} WHERE Id = {familyId}");

        await _db.SeedAsync();

        Assert.Equal("https://example.test", await _db.QueryAsync(db =>
            db.Families.Where(f => f.Id == familyId).Select(f => f.WebsiteUrl).SingleAsync()));
    }

    [Fact]
    public async Task A_seed_device_whose_mac_address_is_taken_is_skipped_without_stopping_startup()
    {
        var seed = Seed[7];
        await _db.SqlAsync($"DELETE FROM SeedBaselines WHERE EntityKey = {seed.Id.ToString()}");
        await _db.SqlAsync($"DELETE FROM Devices WHERE Id = {seed.Id}");
        await _db.SaveAsync(Database.NewDevice(seed.MacAddress));

        await _db.SeedAsync();

        Assert.Null(await Find(seed.Id));
    }

    [Fact]
    public async Task Device_types_carry_only_the_capabilities_the_owner_stated()
    {
        var types = await _db.QueryAsync(db => db.ProductTypes.AsNoTracking().ToDictionaryAsync(t => t.Code));

        Assert.Equal(["CS-1A", "CT-1A", "CT-1B", "EW-1A", "RG-1A", "RS-1A", "RS-1B"], types.Keys.Order());
        Assert.Equal(1, types["RS-1A"].Id);
        Assert.Equal(2, types["RS-1B"].Id);
        var house = types["RG-1A"];
        Assert.False(house.HasWaterSensor);
        Assert.True(house.HasLights);
        Assert.True(house.HasSpeaker);
        Assert.True(house.HasBattery);
        Assert.True(house.HasCharger);
        Assert.True(house.HasWifi);
        Assert.Null(house.HasCellular);
        Assert.False(house.IsPublicByDefault);
        static bool?[] Fitted(ProductType t) =>
            [t.HasWaterSensor, t.HasLights, t.HasSpeaker, t.HasBattery, t.HasCharger, t.HasWifi, t.HasCellular];
        Assert.Equal([true, true, true, true, true, true, true], Fitted(types["RS-1B"]));
        Assert.Equal([false, true, true, true, true, true, true], Fitted(types["CT-1A"]));
        Assert.Equal([false, true, true, true, true, true, true], Fitted(types["CT-1B"]));
        Assert.Equal([true, false, false, true, true, true, true], Fitted(types["EW-1A"]));
        foreach (var code in new[] { "RS-1A", "CS-1A" })
            Assert.All(Fitted(types[code]), Assert.Null);
        Assert.All(types.Values.Where(t => t.Code != "RG-1A"), t => Assert.True(t.IsPublicByDefault));
    }

    [Fact]
    public async Task A_type_seeded_before_its_capabilities_were_known_gains_them_unless_a_person_edited_it()
    {
        // As the previous seed data left them: nothing defined, and the baseline says so.
        await _db.RunAsync(async db =>
        {
            foreach (var code in new[] { "CT-1A", "CT-1B" })
            {
                var baseline = await db.SeedBaselines.SingleAsync(b =>
                    b.EntityType == nameof(ProductType) && b.EntityKey == code);
                var values = System.Text.Json.JsonSerializer
                    .Deserialize<Dictionary<string, string?>>(baseline.Values)!;
                foreach (var field in values.Keys.Where(k => k.StartsWith("Has")).ToList()) values[field] = null;
                baseline.Values = System.Text.Json.JsonSerializer.Serialize(
                    new SortedDictionary<string, string?>(values, StringComparer.Ordinal));
            }

            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE ProductTypes SET HasWaterSensor = NULL, HasLights = NULL, HasSpeaker = NULL, "
                + "HasBattery = NULL, HasCharger = NULL, HasWifi = NULL, HasCellular = NULL "
                + "WHERE Code IN ('CT-1A', 'CT-1B')");
            (await db.ProductTypes.SingleAsync(t => t.Code == "CT-1B")).HasWaterSensor = true; // a person's answer
            await db.SaveChangesAsync();
        });

        await _db.SeedAsync();

        var types = await _db.QueryAsync(db => db.ProductTypes.AsNoTracking().ToDictionaryAsync(t => t.Code));
        Assert.False(types["CT-1A"].HasWaterSensor);
        Assert.True(types["CT-1A"].HasLights);
        Assert.True(types["CT-1B"].HasWaterSensor);
        Assert.Null(types["CT-1B"].HasLights);
    }
}
