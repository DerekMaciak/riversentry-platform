using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Infrastructure.Ingest;

/// <summary>Checks records against the identity keys of the tower they are about.</summary>
public sealed class RecordChecker(IReadOnlyList<TowerIdentityKey> keys, uint node)
{
    public Verification Check(SignedMessage type, long logId, byte[] body, byte[]? keyId, byte[]? signature)
    {
        if (keyId is null || signature is null) return Verification.Unsigned;
        var key = keys.FirstOrDefault(k => k.KeyId.AsSpan().SequenceEqual(keyId));
        if (key is null) return Verification.UnknownKey;
        if (!TowerSigning.Verify(key.PublicKey, TowerSigning.Preimage(type, keyId, node, (uint)logId, body), signature))
            return Verification.BadSignature;
        // A replaced or revoked key vouches for nothing that arrives now.
        return key.Status == IdentityKeyStatus.Active ? Verification.Verified : Verification.RevokedKey;
    }

    /// <summary>A repeat only replaces the stored signature when it says more than the stored one did.</summary>
    public static bool Better(Verification incoming, byte stored) => Rank(incoming) > Rank((Verification)stored);

    private static int Rank(Verification v) => v switch
    {
        Verification.Verified => 4,
        Verification.RevokedKey => 3,
        Verification.UnknownKey => 2,
        Verification.BadSignature => 1,
        _ => 0
    };
}

/// <summary>
/// Which report may stand for a tower's current state: the newest verified one, unless something unverified and
/// newer says there is an alarm. Unverified reports may raise, never lower.
/// </summary>
public static class ReportTrust
{
    public const byte Verified = (byte)Verification.Verified;

    public static bool IsTrusted(TowerReport r) => r.Verification == Verified && !r.NeedsReview;

    public static bool Alarming(TowerState state) =>
        state is >= TowerState.AlarmWater and <= TowerState.AlarmShooter;

    public static TowerReport? Pick(TowerReport? verified, TowerReport? any) =>
        verified is null ? any
        : any is null || IsTrusted(any) ? verified
        : Alarming((TowerState)any.State) && any.MeasuredAt > verified.MeasuredAt ? any
        : verified;

    /// <summary>Whether the tower itself signed the time, not only the relays that carried the report.</summary>
    public static bool HasSignedTime(TowerReport r) => IsTrusted(r) && r.SignedStatus is { Length: > 48 } s && s[48] > 0;

    public sealed record Latest(TowerReport Shown, TowerReport? Verified, TowerReport Any);

    public static async Task<Dictionary<Guid, Latest>> LatestAsync(
        RiverSentryDbContext db, List<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var any = await db.TowerReports.AsNoTracking()
            .Where(r => ids.Contains(r.DeviceId)
                && r.MeasuredAt == db.TowerReports.Where(o => o.DeviceId == r.DeviceId).Max(o => o.MeasuredAt))
            .ToListAsync(ct);
        var verified = await db.TowerReports.AsNoTracking()
            .Where(r => ids.Contains(r.DeviceId) && r.Verification == Verified && !r.NeedsReview
                && r.MeasuredAt == db.TowerReports
                    .Where(o => o.DeviceId == r.DeviceId && o.Verification == Verified && !o.NeedsReview)
                    .Max(o => o.MeasuredAt))
            .ToListAsync(ct);
        static Dictionary<Guid, TowerReport> Newest(List<TowerReport> rows) => rows.GroupBy(r => r.DeviceId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.UptimeSeconds)
                // A signed time is whole seconds, so two reports can share one: the later in the log wins.
                .ThenByDescending(r => r.NewestSequence).ThenByDescending(r => r.ReceivedAt).First());
        var trusted = Newest(verified);
        return Newest(any).ToDictionary(p => p.Key,
            p => new Latest(Pick(trusted.GetValueOrDefault(p.Key), p.Value)!, trusted.GetValueOrDefault(p.Key), p.Value));
    }
}
