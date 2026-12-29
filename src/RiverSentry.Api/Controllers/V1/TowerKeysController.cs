using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>Registering towers and their upload keys: River Sentry administrators only.</summary>
[Route("api/v1/towers")]
public sealed class TowerKeysController(RiverSentryDbContext db, PermissionService permissions)
    : V1Controller(db, permissions)
{
    private const int MaxLiveKeys = 2; // one in use and one being put in its place

    [HttpPost]
    public async Task<IActionResult> Register(RegisterTowerRequest request, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "Device", null) is { } refused)
            return refused;

        var mac = request.MacAddress.ToUpperInvariant();
        if (Blank(request.Name) is not { } name) return Invalid("A name is required.");
        if (TowerNodeId.FromMac(mac) is not { } node) return Invalid("That MAC address cannot be used.");
        if (request.IsSimulated && request.IsPublic) return Invalid("A simulated tower is always private.");

        var type = await Db.ProductTypes.SingleOrDefaultAsync(t => t.Code == request.TypeCode, ct);
        if (type is null) return Invalid("No such device type.");
        if (request.FamilyId is { } family && !await Db.Families.AnyAsync(f => f.Id == family, ct))
            return Invalid("No such family.");
        if ((await Db.Devices.Select(d => d.MacAddress).ToListAsync(ct)).Any(m => TowerNodeId.FromMac(m) == node))
            return Clash("A tower with that MAC address (or tower number) is already registered.");

        var tower = new Device
        {
            Id = Guid.CreateVersion7(), Name = name, MacAddress = mac, ProductTypeId = type.Id,
            FamilyId = request.FamilyId, Latitude = request.Latitude, Longitude = request.Longitude,
            IsSimulated = request.IsSimulated, PublicVisibility = request.IsSimulated ? false : request.IsPublic,
            CreatedAt = DateTime.UtcNow, ManuallyEditedAt = DateTime.UtcNow
        };
        Db.Devices.Add(tower);
        await Db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { id = tower.Id });
    }

    /// <summary>Only a simulated tower can be deleted: a real one's history must be kept.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "Device", id) is { } refused)
            return refused;

        var tower = await Db.Devices.SingleOrDefaultAsync(d => d.Id == id, ct);
        if (tower is null) return NotFound();
        if (!tower.IsSimulated) return Clash("Only a simulated tower can be deleted.");

        Db.Devices.Remove(tower);
        await Db.SaveChangesAsync(ct);
        await Db.Incidents.Where(i => !i.Towers.Any()).ExecuteDeleteAsync(ct);
        return NoContent();
    }

    [HttpGet("{id:guid}/keys")]
    public async Task<ActionResult<IReadOnlyList<TowerKeyDto>>> Keys(Guid id, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "TowerKey", id) is { } refused)
            return refused;

        return await Db.TowerKeys.AsNoTracking().Where(k => k.DeviceId == id).OrderByDescending(k => k.CreatedAt)
            .Select(k => new TowerKeyDto(k.Id, DateTime.SpecifyKind(k.CreatedAt, DateTimeKind.Utc),
                k.RevokedAt == null ? null : DateTime.SpecifyKind(k.RevokedAt.Value, DateTimeKind.Utc),
                k.LastUsedAt == null ? null : DateTime.SpecifyKind(k.LastUsedAt.Value, DateTimeKind.Utc)))
            .ToListAsync(ct);
    }

    [HttpPost("{id:guid}/keys")]
    public async Task<ActionResult<IssuedTowerKeyDto>> Issue(Guid id, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "TowerKey", id) is { } refused)
            return refused;

        var mac = await Db.Devices.Where(d => d.Id == id).Select(d => d.MacAddress).SingleOrDefaultAsync(ct);
        if (mac is null) return NotFound();
        if (TowerNodeId.FromMac(mac) is not { } node) return Clash("This tower's MAC address cannot be used.");
        if (await Db.TowerKeys.CountAsync(k => k.DeviceId == id && k.RevokedAt == null, ct) >= MaxLiveKeys)
            return Clash("This tower already has two keys. Revoke one first.");

        var keyId = Guid.NewGuid();
        var (text, hash) = TowerKeyText.Create(keyId);
        Db.TowerKeys.Add(new TowerKey
        {
            Id = keyId, DeviceId = id, SecretHash = hash, CreatedAt = DateTime.UtcNow, CreatedByUserId = UserId
        });
        await Db.SaveChangesAsync(ct);
        Response.Headers.CacheControl = "no-store";
        return StatusCode(StatusCodes.Status201Created, new IssuedTowerKeyDto(keyId, text, TowerNodeId.Text(node)));
    }

    [HttpDelete("{id:guid}/keys/{keyId:guid}")]
    public async Task<IActionResult> Revoke(Guid id, Guid keyId, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "TowerKey", keyId) is { } refused)
            return refused;

        var key = await Db.TowerKeys.SingleOrDefaultAsync(k => k.Id == keyId && k.DeviceId == id, ct);
        if (key is null) return NotFound();
        if (key.RevokedAt is null)
        {
            key.RevokedAt = DateTime.UtcNow;
            key.RevokedByUserId = UserId;
            await Db.SaveChangesAsync(ct);
        }
        return NoContent();
    }
}
