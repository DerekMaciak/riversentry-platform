using System.Buffers.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Follow;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.FollowLists;

/// <summary>A tower's entry as it says (or a phone says) it holds it.</summary>
public sealed record HeldEntry(long Node, string KeyId, FollowPathFlags Flags = FollowPathFlags.None);

/// <summary>A tower as the follow lists need it: its record and the key it signs with now.</summary>
public sealed record FollowCandidate(Device Device, long? Node, TowerIdentityKey? Key);

/// <summary>The rules both the screens and the delivery use.</summary>
public static class FollowRules
{
    public static DeviceModelDto? Model(ProductType? type) =>
        type is null ? null : new DeviceModelDto(type.Code, type.Name, type.ImageRef, type.HasWaterSensor);

    public static async Task<List<FollowCandidate>> CandidatesAsync(
        RiverSentryDbContext db, CancellationToken ct, IReadOnlyCollection<Guid>? only = null)
    {
        var devices = db.Devices.AsNoTracking().Include(d => d.ProductType).Include(d => d.Family).AsQueryable();
        var keys = db.TowerIdentityKeys.AsNoTracking().Where(k => k.Status == IdentityKeyStatus.Active);
        if (only is not null)
        {
            devices = devices.Where(d => only.Contains(d.Id));
            keys = keys.Where(k => only.Contains(k.DeviceId));
        }

        var active = await keys.ToDictionaryAsync(k => k.DeviceId, ct);
        return (await devices.ToListAsync(ct))
            .Select(d => new FollowCandidate(d, TowerNodeId.FromMac(d.MacAddress), active.GetValueOrDefault(d.Id)))
            .ToList();
    }

    /// <summary>Why this tower can never set a family off; null when it can be followed.</summary>
    public static string? Unfollowable(FollowCandidate tower, Guid follower)
    {
        if (tower.Device.FamilyId == follower) return "It is in this family; a family cannot follow its own tower.";
        if (follower != Guid.Empty && DemoData.IsDemo(tower.Device.Id) != DemoData.IsDemo(follower))
            return "Demo families and demo towers only follow one another.";
        if (tower.Device.ProductType?.HasWaterSensor == false)
            return "This type has no water sensor, so it can never set another family off.";
        if (tower.Key is null || tower.Node is null) return "It has no identity key, so its warnings cannot be checked.";
        return null;
    }

    public static string? Warning(FollowCandidate tower) =>
        tower.Device.ProductType is { HasWaterSensor: null }
            ? "Not confirmed that this type has a water sensor."
            : tower.Device.IsDisabled ? "Disabled by River Sentry: it raises no warning now." : null;

    /// <summary>Why a followed tower needs somebody to look; null when nothing is wrong with it.</summary>
    public static string? Problem(FollowEntry entry, FollowCandidate? tower, Guid follower)
    {
        if (tower is null) return "This tower is no longer listed on the platform.";
        if (tower.Device.FamilyId == follower) return "It is now in this family; a family cannot follow its own tower.";
        if (tower.Device.ProductType?.HasWaterSensor == false)
            return "This type has no water sensor, so it can never set this family off.";
        if (tower.Key is null) return "Its identity key was revoked: its warnings are not to be trusted.";
        if (!tower.Key.PublicKey.AsSpan().SequenceEqual(entry.PublicKey) || tower.Node != entry.Node)
            return "It was replaced or given a new key. Save the list again to follow the new one.";
        return tower.Device.IsDisabled ? "Disabled by River Sentry: it raises no warning." : null;
    }

    public static FollowedTower Wire(FollowEntry e) => new((uint)e.Node, e.PublicKey, e.Label);

    public static byte[] Digest(IEnumerable<FollowEntry> entries) => FollowWire.Digest(entries.Select(Wire));

    public static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(bytes);

    public static List<HeldEntry> Read(string? json) =>
        json is null ? [] : JsonSerializer.Deserialize<List<HeldEntry>>(json) ?? [];

    public static string Write(IEnumerable<HeldEntry> entries) =>
        JsonSerializer.Serialize(entries.OrderBy(e => e.Node).ToList());

    /// <summary>Base64url without padding, as the tower's own commands write keys.</summary>
    public static string Key(byte[] publicKey) => Base64Url.EncodeToString(publicKey);

    /// <summary>A phone's account of a change on site is newer than anything the tower has signed.</summary>
    public static bool Claimed(FollowTowerState state) =>
        state.FieldEntriesJson is not null && state.FieldChangedAt is { } at
        && (state.ReportedAt is not { } reported || at > reported);

    public static bool SameTowers(IEnumerable<HeldEntry> held, IEnumerable<FollowEntry> master) =>
        held.Select(h => (h.Node, h.KeyId)).Order()
            .SequenceEqual(master.Select(m => (m.Node, Hex(m.KeyId))).Order());
}
