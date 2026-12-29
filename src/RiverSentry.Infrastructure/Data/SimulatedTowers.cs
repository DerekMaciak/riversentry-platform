using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RiverSentry.Contracts.Identity;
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
        // Each entry is the hash of an upload key, with ":" and an identity public key when the tower signs.
        var entries = (keyHashes ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.Split(':', 2))
            .Where(e => e[0].Length == 64 && e[0].All(Uri.IsHexDigit)).Take(20).ToList();
        var hashes = entries.Select(e => e[0].ToUpperInvariant()).ToList();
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

        for (var n = 1; n <= entries.Count; n++)
        {
            if (entries[n - 1] is not [_, { Length: 128 } hex] || !hex.All(Uri.IsHexDigit)) continue;
            var publicKey = Convert.FromHexString(hex);
            if (!TowerSigning.IsPublicKey(publicKey)) continue;
            var id = TowerId(n);
            var held = await db.TowerIdentityKeys.Where(k => k.DeviceId == id).ToListAsync();
            var wanted = held.FirstOrDefault(k => k.PublicKey.SequenceEqual(publicKey));
            // A revoked key stays revoked, simulated or not.
            if (wanted?.Status is IdentityKeyStatus.Active or IdentityKeyStatus.Revoked) continue;
            foreach (var old in held.Where(k => k.Status == IdentityKeyStatus.Active))
                old.Status = IdentityKeyStatus.Superseded;
            await db.SaveChangesAsync(); // one active key at a time
            if (wanted is null)
                db.TowerIdentityKeys.Add(new TowerIdentityKey
                {
                    Id = Guid.CreateVersion7(), DeviceId = id, Algorithm = TowerSigning.Algorithm, PublicKey = publicKey,
                    SealingPublicKey = publicKey, KeyId = TowerSigning.KeyId(publicKey),
                    Protection = (byte)KeyProtection.Software, Provenance = KeyProvenance.Technician,
                    Status = IdentityKeyStatus.Active, RegisteredAt = DateTime.UtcNow
                });
            else
                wanted.Status = IdentityKeyStatus.Active;
            await db.SaveChangesAsync();
        }
    }
}
