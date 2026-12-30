using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Interfaces;
using RiverSentry.Domain;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Monitoring;

/// <summary>
/// The towers one caller may see at all: those granted to them (every tower for River Sentry) and those anyone
/// may see. Null access is the public.
/// </summary>
public sealed record TowerVisibility(EffectiveAccess? Access, IReadOnlySet<Guid> Listed, IReadOnlySet<Guid> All)
{
    public AccessRole? Role(Guid tower) => Access is null ? null
        : Access.Devices.TryGetValue(tower, out var d) ? d.Role
        : Access.IsPlatformAdmin ? AccessRole.Owner : null;

    public bool Sees(Guid tower) => All.Contains(tower);

    /// <summary>Granted to the caller, not merely public.</summary>
    public bool Mine(Guid tower) => Role(tower) is not null;

    /// <summary>River Sentry staff and those who manage a tower are told whether records were verified.</summary>
    public bool Told(Guid tower) => Access is not null && (Access.IsPlatformAdmin || Access.IsPlatformTechnician
        || Role(tower) >= AccessRole.Administrator);

    public bool Staff => Access is { IsPlatformAdmin: true } or { IsPlatformTechnician: true };

    public static async Task<HashSet<Guid>> ListedAsync(
        RiverSentryDbContext db, PublicListing listing, CancellationToken ct) =>
        (await db.Devices.Where(listing.Listed).Where(d => !d.IsSimulated).Select(d => d.Id).ToListAsync(ct)).ToHashSet();

    public static TowerVisibility For(EffectiveAccess? access, IReadOnlySet<Guid> listed)
    {
        var all = new HashSet<Guid>(listed);
        if (access is not null) all.UnionWith(access.Devices.Keys);
        return new TowerVisibility(access, listed, all);
    }

    public static async Task<TowerVisibility> ReadAsync(
        RiverSentryDbContext db, PublicListing listing, EffectiveAccess? access, CancellationToken ct) =>
        For(access, await ListedAsync(db, listing, ct));
}
