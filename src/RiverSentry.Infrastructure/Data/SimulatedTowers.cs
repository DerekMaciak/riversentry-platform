using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RiverSentry.Domain.Entities;

namespace RiverSentry.Infrastructure.Data;

/// <summary>
/// The test family that tools/TowerSimulator drives. It exists only while the setting "Simulation:KeyHashes"
/// holds the hashes of the simulator's keys (never set it in production); without the setting it is deleted,
/// with everything it uploaded. Its towers are private and marked simulated.
/// </summary>
public static class SimulatedTowers
{
    public const string Setting = "Simulation:KeyHashes";
    public static readonly Guid FamilyId = Guid.Parse("51000000-0000-4000-8000-000000000000");
    public const string FamilyName = "SIMULATED towers (test data)";

    public static Guid TowerId(int n) => Guid.Parse($"51000000-0000-4000-8000-0000000001{n:D2}");
    public static Guid KeyId(int n) => Guid.Parse($"51000000-0000-4000-8000-0000000002{n:D2}");
    public static string Mac(int n) => $"0251510000{n:D2}";

    public static async Task ApplyAsync(RiverSentryDbContext db, string? keyHashes, ILogger logger)
    {
        var hashes = (keyHashes ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(h => h.Length == 64 && h.All(Uri.IsHexDigit)).Take(20).Select(h => h.ToUpperInvariant()).ToList();
        var family = await db.Families.SingleOrDefaultAsync(f => f.Id == FamilyId);

        if (hashes.Count == 0)
        {
            if (family is null) return;
            db.Incidents.RemoveRange(await db.Incidents.Where(i => i.ScopeId == FamilyId).ToListAsync());
            db.Devices.RemoveRange(await db.Devices.Where(d => d.FamilyId == FamilyId && d.IsSimulated).ToListAsync());
            db.Families.Remove(family);
            await db.SaveChangesAsync();
            logger.LogInformation("The simulated towers were removed.");
            return;
        }

        var type = await db.ProductTypes.SingleAsync(t => t.Code == "RS-1B");
        if (family is null)
            db.Families.Add(new Family
            {
                Id = FamilyId, Name = FamilyName, Description = "Made-up towers for testing. Not real equipment.",
                CreatedAt = DateTime.UtcNow, HiddenWhileEmpty = true, IsActive = true
            });

        for (var n = 1; n <= hashes.Count; n++)
        {
            var id = TowerId(n);
            var keyId = KeyId(n);
            if (!await db.Devices.AnyAsync(d => d.Id == id))
                db.Devices.Add(new Device
                {
                    Id = id, Name = $"SIMULATED tower {n}", MacAddress = Mac(n), ProductTypeId = type.Id,
                    FamilyId = FamilyId, IsSimulated = true, PublicVisibility = false,
                    Latitude = 30.0 + n * 0.005, Longitude = -99.30 - n * 0.005,
                    LocationDescription = "Test data only", CreatedAt = DateTime.UtcNow
                });
            var key = await db.TowerKeys.SingleOrDefaultAsync(k => k.Id == keyId);
            if (key is null)
                db.TowerKeys.Add(new TowerKey { Id = keyId, DeviceId = id, SecretHash = hashes[n - 1], CreatedAt = DateTime.UtcNow });
            else if (key.SecretHash != hashes[n - 1])
                key.SecretHash = hashes[n - 1];
        }
        await db.SaveChangesAsync();
    }
}
