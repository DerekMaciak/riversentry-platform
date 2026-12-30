using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Security;

/// <summary>A tower signing in with its own upload key instead of a person's sign-in.</summary>
public static class TowerAuth
{
    public const string Scheme = "Tower ";

    /// <summary>The key with its tower, or null after recording why it was refused.</summary>
    public static async Task<TowerKey?> KeyAsync(HttpContext http, RiverSentryDbContext db, CancellationToken ct)
    {
        var header = http.Request.Headers.Authorization.ToString();
        var parsed = header.StartsWith(Scheme, StringComparison.Ordinal)
            ? TowerKeyText.Parse(header[Scheme.Length..].Trim())
            : null;
        if (parsed is not { } presented) return await RefuseAsync(http, null, "No tower key");

        var key = await db.TowerKeys.Include(k => k.Device).SingleOrDefaultAsync(k => k.Id == presented.KeyId, ct);
        var matches = key is not null && CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(TowerKeyText.Hash(presented.Secret)), Encoding.ASCII.GetBytes(key.SecretHash));
        if (!matches) return await RefuseAsync(http, presented.KeyId.ToString(), "Wrong tower key");
        if (key!.RevokedAt is not null) return await RefuseAsync(http, key.Id.ToString(), "Revoked tower key");

        http.Items[HttpCurrentActor.TowerItem] = key.DeviceId;
        return key;
    }

    private static async Task<TowerKey?> RefuseAsync(HttpContext http, string? key, string reason)
    {
        await Refusals.RecordAsync(http, nameof(TowerKey), key, reason);
        return null;
    }
}
