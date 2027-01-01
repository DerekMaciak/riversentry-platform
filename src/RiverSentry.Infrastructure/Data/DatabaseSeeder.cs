using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RiverSentry.Application.Interfaces;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Infrastructure.Data;

/// <summary>
/// Brings the database in line with <see cref="SeedData"/> at startup, for records nobody else has
/// changed. A record a person edited or deleted is left as they left it, including on retirement.
/// Changes are audited as the seed, and saved in one transaction.
/// <para>
/// The names, positions and heights in <see cref="SeedData"/> are invented sample values. Only a development system
/// renames families and towers, or changes the position or heights of towers, that it already has; anywhere else
/// they may be real customer sites and keep what they have.
/// </para>
/// </summary>
public static class DatabaseSeeder
{
    public static async Task SeedAsync(
        RiverSentryDbContext db, ILogger logger, bool developmentSystem = false, CancellationToken ct = default)
    {
        db.ActorOverride = new Actor(ActorType.Seed, null, "startup seed");
        try
        {
            var run = new Run(db, logger,
                await db.SeedBaselines.ToDictionaryAsync(b => (b.EntityType, b.EntityKey), ct));

            var types = await db.ProductTypes.ToDictionaryAsync(t => t.Code, ct);
            foreach (var seed in SeedData.GetProductTypes())
            {
                var existing = types.GetValueOrDefault(seed.Code);
                if (existing is null)
                {
                    seed.Id = 0; // the database assigns it
                    run.AddUnlessDeleted(seed, seed.Code);
                }
                else
                {
                    // Types made by the old migrations have no capabilities and no baseline: filling those
                    // in overwrites nobody's work.
                    run.Update(existing, seed, seed.Code, trustWithoutBaseline:
                        !run.HasBaseline<ProductType>(seed.Code) && OnlyAddsCapabilities(existing, seed));
                }
            }

            var families = await db.Families.ToDictionaryAsync(f => f.Id, ct);
            var familyIds = families.Keys.ToHashSet();
            foreach (var seed in SeedData.GetFamilies())
            {
                if (!families.TryGetValue(seed.Id, out var existing))
                {
                    if (run.AddUnlessDeleted(seed, seed.Id.ToString())) familyIds.Add(seed.Id);
                    continue;
                }

                // Optional details the seed does not give are kept, not cleared.
                seed.ContactEmail ??= existing.ContactEmail;
                seed.ContactPhone ??= existing.ContactPhone;
                seed.Address ??= existing.Address;
                seed.WebsiteUrl ??= existing.WebsiteUrl;
                seed.LogoUrl ??= existing.LogoUrl;
                if (!developmentSystem) (seed.Name, seed.Description) = (existing.Name, existing.Description);
                run.Update(existing, seed, seed.Id.ToString());
            }

            await SeedDevicesAsync(db, run, familyIds, developmentSystem, ct);

            await db.SaveChangesAsync(ct);
        }
        finally
        {
            db.ActorOverride = null;
        }
    }

    private static bool OnlyAddsCapabilities(ProductType existing, ProductType seed) =>
        SeedFields.For(typeof(ProductType)).All(field =>
        {
            var property = typeof(ProductType).GetProperty(field)!;
            var current = property.GetValue(existing);
            return Equals(current, property.GetValue(seed)) || (current is null && property.PropertyType == typeof(bool?));
        });

    private static async Task SeedDevicesAsync(
        RiverSentryDbContext db, Run run, HashSet<Guid> familyIds, bool developmentSystem, CancellationToken ct)
    {
        var devices = await db.Devices.ToDictionaryAsync(d => d.Id, ct);
        var macs = devices.Values.ToDictionary(d => d.MacAddress, d => d.Id, StringComparer.OrdinalIgnoreCase);

        // Before baselines existed, seeding overwrote every device at each start, so a difference is
        // normally a newer seed. The exception is a recorded relocation made since the last start.
        var relocations = (await db.MaintenanceRecords.AsNoTracking()
                .Where(m => m.NewLatitude != null && m.NewLongitude != null)
                .Select(m => new { m.DeviceId, Latitude = m.NewLatitude!.Value, Longitude = m.NewLongitude!.Value })
                .ToListAsync(ct))
            .ToLookup(m => m.DeviceId);

        bool RelocatedByHand(Device d) =>
            relocations[d.Id].Any(m => m.Latitude == d.Latitude && m.Longitude == d.Longitude);

        foreach (var id in SeedData.GetRetiredDeviceIds())
        {
            var key = id.ToString();
            if (!devices.TryGetValue(id, out var device))
            {
                run.Forget<Device>(key);
                continue;
            }

            if (run.IsSomeoneElses(device, key, desired: null) || (!run.HasBaseline<Device>(key) && RelocatedByHand(device)))
            {
                run.Keep(device, "retired in the seed data but edited since it was seeded");
                continue;
            }

            db.Devices.Remove(device);
            macs.Remove(device.MacAddress);
            run.Forget<Device>(key);
        }

        foreach (var seed in SeedData.GetDevices())
        {
            var key = seed.Id.ToString();
            if (seed.FamilyId is { } family && !familyIds.Contains(family)) seed.FamilyId = null;
            var existing = devices.GetValueOrDefault(seed.Id);

            if (macs.TryGetValue(seed.MacAddress, out var holder) && holder != seed.Id)
            {
                run.Logger.LogWarning("Seed device {Device} not applied: its MAC address belongs to device {Other}.",
                    seed.Id, holder);
                continue;
            }

            if (existing is not null && !developmentSystem) seed.Name = existing.Name;

            if (existing is null)
            {
                run.AddUnlessDeleted(seed, key);
            }
            else if (!run.HasBaseline<Device>(key) && RelocatedByHand(existing)
                     && (existing.Latitude != seed.Latitude || existing.Longitude != seed.Longitude))
            {
                run.Keep(existing, "moved by a maintenance record");
            }
            else
            {
                // Outside development the seed keeps giving the position and heights it last wrote, so no tower moves
                // and one changed by hand still counts as edited. Done after the check above, which needs the new
                // position.
                if (!developmentSystem) run.KeepSiteValues(seed, existing, key);
                run.Update(existing, seed, key, trustWithoutBaseline: true);
            }
        }
    }

    private sealed class Run(
        RiverSentryDbContext db, ILogger logger, Dictionary<(string, string), SeedBaseline> baselines)
    {
        public ILogger Logger => logger;

        public bool HasBaseline<T>(string key) => baselines.ContainsKey((typeof(T).Name, key));

        /// <summary>
        /// Gives the seed record what was last written for where the tower stands, or what the row has where
        /// nothing was.
        /// </summary>
        public void KeepSiteValues(Device seed, Device existing, string key)
        {
            var written = baselines.TryGetValue((nameof(Device), key), out var baseline)
                ? JsonSerializer.Deserialize<Dictionary<string, string?>>(baseline.Values)!
                : [];
            double? Kept(string field, double? current) => !written.TryGetValue(field, out var was)
                ? current
                : was is null ? null : double.Parse(was, CultureInfo.InvariantCulture);

            seed.Latitude = Kept(nameof(Device.Latitude), existing.Latitude) ?? existing.Latitude;
            seed.Longitude = Kept(nameof(Device.Longitude), existing.Longitude) ?? existing.Longitude;
            seed.Altitude = Kept(nameof(Device.Altitude), existing.Altitude);
            seed.Elevation = Kept(nameof(Device.Elevation), existing.Elevation);
            seed.WaterElevation = Kept(nameof(Device.WaterElevation), existing.WaterElevation);
            seed.HeightAboveWater = Kept(nameof(Device.HeightAboveWater), existing.HeightAboveWater);
        }

        public void Forget<T>(string key)
        {
            if (!baselines.Remove((typeof(T).Name, key), out var baseline)) return;
            db.SeedBaselines.Remove(baseline);
        }

        public bool AddUnlessDeleted<T>(T seed, string key) where T : class
        {
            if (HasBaseline<T>(key))
            {
                logger.LogInformation("Seed {Type} {Key} was deleted after seeding; not added again.", typeof(T).Name, key);
                return false;
            }

            db.Add(seed);
            Remember<T>(key, Snapshot(seed));
            return true;
        }

        public void Update<T>(T existing, T seed, string key, bool trustWithoutBaseline = false) where T : class
        {
            var desired = Snapshot(seed);

            if (IsSomeoneElses(existing, key, desired)
                || (!trustWithoutBaseline && !HasBaseline<T>(key) && Differs(Snapshot(existing), desired)))
            {
                if (Differs(Snapshot(existing), desired))
                    Keep(existing, "edited since it was seeded; the seed data differs");
                else
                    Keep(existing, null);
                return;
            }

            var entry = db.Entry(existing);
            foreach (var field in SeedFields.For(typeof(T)))
                entry.Property(field).CurrentValue = typeof(T).GetProperty(field)!.GetValue(seed);
            Remember<T>(key, desired);
        }

        /// <summary>
        /// Marked as edited, or different from what seeding last wrote (and from what it wants to
        /// write now), which catches changes made directly in the database.
        /// </summary>
        public bool IsSomeoneElses<T>(T existing, string key, SortedDictionary<string, string?>? desired) where T : class
        {
            if (db.Entry(existing).Property(nameof(Device.ManuallyEditedAt)).CurrentValue is not null) return true;
            if (!baselines.TryGetValue((typeof(T).Name, key), out var baseline)) return false;

            var written = JsonSerializer.Deserialize<Dictionary<string, string?>>(baseline.Values)!;
            var current = Snapshot(existing);
            return current.Any(c => written.TryGetValue(c.Key, out var was) && was != c.Value
                                    && (desired is null || desired[c.Key] != c.Value));
        }

        /// <summary>Leaves a record alone and marks it, so it stays that way.</summary>
        public void Keep<T>(T existing, string? why) where T : class
        {
            var marker = db.Entry(existing).Property(nameof(Device.ManuallyEditedAt));
            marker.CurrentValue ??= DateTime.UtcNow;
            if (why is not null)
                logger.LogWarning("Seed data not applied to {Type} {Key}: {Why}.",
                    typeof(T).Name, db.Entry(existing).Property("Id").CurrentValue, why);
        }

        private void Remember<T>(string key, SortedDictionary<string, string?> values)
        {
            var json = JsonSerializer.Serialize(values);
            if (baselines.TryGetValue((typeof(T).Name, key), out var baseline))
            {
                if (baseline.Values == json) return;
                baseline.Values = json;
                baseline.UpdatedAt = DateTime.UtcNow;
                return;
            }

            baseline = new SeedBaseline
            {
                Id = Guid.CreateVersion7(), EntityType = typeof(T).Name, EntityKey = key,
                Values = json, UpdatedAt = DateTime.UtcNow
            };
            baselines[(baseline.EntityType, key)] = baseline;
            db.SeedBaselines.Add(baseline);
        }

        private static bool Differs(SortedDictionary<string, string?> a, SortedDictionary<string, string?> b) =>
            a.Any(pair => b[pair.Key] != pair.Value);

        private static SortedDictionary<string, string?> Snapshot<T>(T record)
        {
            var values = new SortedDictionary<string, string?>(StringComparer.Ordinal);
            foreach (var field in SeedFields.For(typeof(T)))
                values[field] = typeof(T).GetProperty(field)!.GetValue(record) switch
                {
                    null => null,
                    // The database does not keep the time zone kind, so it must not count as a difference.
                    DateTime time => time.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture),
                    double number => number.ToString("R", CultureInfo.InvariantCulture),
                    var other => Convert.ToString(other, CultureInfo.InvariantCulture)
                };
            return values;
        }
    }
}
