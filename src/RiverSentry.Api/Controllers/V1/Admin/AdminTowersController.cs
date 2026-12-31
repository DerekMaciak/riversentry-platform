using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1.Admin;

[Route("api/v1/admin/towers")]
public sealed class AdminTowersController(
    RiverSentryDbContext db, PermissionService permissions, PublicListing listing)
    : AdminController(db, permissions)
{
    [HttpGet]
    public async Task<ActionResult<PageDto<AdminTowerDto>>> List(
        int page, int pageSize, string? sort, bool desc, string? search, Guid? familyId, string? typeCode,
        CancellationToken ct)
    {
        if (await RequireAdminAsync("Device", null) is { } refused) return refused;

        var towers = Load().AsNoTracking();
        if (Blank(search) is { } text)
            towers = towers.Where(d => d.Name.Contains(text) || d.MacAddress.Contains(text)
                || d.LocationDescription!.Contains(text) || d.Family!.Name.Contains(text));
        if (familyId is not null) towers = towers.Where(d => d.FamilyId == familyId);
        if (Blank(typeCode) is { } code) towers = towers.Where(d => d.ProductType.Code == code);

        var ordered = sort switch
        {
            "family" => towers.By(d => d.Family!.Name, desc),
            "type" => towers.By(d => d.ProductType.Code, desc),
            "location" => towers.By(d => d.LocationDescription, desc),
            "id" => towers.By(d => d.MacAddress, desc),
            "created" => towers.By(d => d.CreatedAt, desc),
            _ => towers.By(d => d.Name, desc)
        };
        var total = await towers.CountAsync(ct);
        var rows = await ordered.ThenBy(d => d.Id).Skip(Skip(page, pageSize)).Take(Size(pageSize)).ToListAsync(ct);
        return new PageDto<AdminTowerDto>(rows.Select(ToDto).ToList(), total);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AdminTowerDto>> Get(Guid id, CancellationToken ct)
    {
        if (await RequireAdminAsync("Device", id) is { } refused) return refused;
        var tower = await Load().AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, ct);
        return tower is null ? NotFound() : ToDto(tower);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<AdminTowerDto>> Update(Guid id, AdminTowerRequest request, CancellationToken ct)
    {
        if (await RequireAdminAsync("Device", id) is { } refused) return refused;
        if (Blank(request.Name) is not { } name) return Invalid("The name cannot be empty.");

        return await InTransactionAsync<ActionResult<AdminTowerDto>>(async () =>
        {
            await Db.Database.SqlQuery<Guid>($"SELECT Id AS Value FROM Devices WITH (UPDLOCK, HOLDLOCK) WHERE Id = {id}")
                .ToListAsync(ct);
            var tower = await Load().SingleOrDefaultAsync(d => d.Id == id, ct);
            if (tower is null) return NotFound();
            if (ToDto(tower).Version != request.Version) return Stale();

            var isPublic = request.IsPublic!.Value;
            var moving = request.FamilyId != tower.FamilyId;
            if (tower.IsSimulated && (moving || isPublic && !tower.IsPubliclyVisible))
                return Invalid("A simulated tower stays private and in its own family.");

            if (moving && request.FamilyId is { } into && DemoData.IsDemo(into) != DemoData.IsDemo(id))
                return Invalid("Demo towers and demo families only go with each other.");

            Family? family = null;
            if (moving && request.FamilyId is { } familyId
                && (family = await Db.Families.SingleOrDefaultAsync(f => f.Id == familyId, ct)) is null)
                return Invalid("No such family.");
            ProductType? type = null;
            if (request.TypeCode != tower.ProductType.Code
                && (type = await Db.ProductTypes.SingleOrDefaultAsync(t => t.Code == request.TypeCode, ct)) is null)
                return Invalid("No such device type.");

            tower.Name = name;
            tower.LocationDescription = Blank(request.LocationDescription);
            tower.Notes = Blank(request.Notes);
            tower.Latitude = request.Latitude!.Value;
            tower.Longitude = request.Longitude!.Value;
            tower.Altitude = request.Altitude;
            tower.Elevation = request.Elevation;
            tower.WaterElevation = request.WaterElevation;
            tower.HeightAboveWater = request.HeightAboveWater;
            tower.OwnerName = Blank(request.OwnerName);
            tower.OwnerPhone = Blank(request.OwnerPhone);
            tower.OwnerEmail = Blank(request.OwnerEmail);
            tower.OwnerAddress1 = Blank(request.OwnerAddress1);
            tower.OwnerAddress2 = Blank(request.OwnerAddress2);
            tower.OwnerCity = Blank(request.OwnerCity);
            tower.OwnerState = Blank(request.OwnerState);
            tower.OwnerZip = Blank(request.OwnerZip);
            if (isPublic != tower.IsPubliclyVisible) tower.PublicVisibility = isPublic;
            if (moving)
            {
                tower.Family = family;
                tower.FamilyId = request.FamilyId;
            }
            if (type is not null) tower.ChangeType(type, listing.Lists(tower), DateTime.UtcNow);

            // A save that changes nothing must not mark the tower as edited.
            Db.ChangeTracker.DetectChanges();
            if (Db.Entry(tower).State == EntityState.Modified)
            {
                tower.UpdatedAt = DateTime.UtcNow;
                await Db.SaveChangesAsync(ct);
            }
            return ToDto(tower);
        }, ct);
    }

    private IQueryable<Device> Load() => Db.Devices.Include(d => d.ProductType).Include(d => d.Family);

    private static AdminTowerDto ToDto(Device d)
    {
        var dto = new AdminTowerDto(d.Id, d.Name, d.MacAddress, d.FamilyId, d.Family?.Name, d.ProductType.Code,
            d.LocationDescription, d.Notes, d.Latitude, d.Longitude, d.Altitude, d.Elevation, d.WaterElevation,
            d.HeightAboveWater, d.OwnerName, d.OwnerPhone, d.OwnerEmail, d.OwnerAddress1, d.OwnerAddress2,
            d.OwnerCity, d.OwnerState, d.OwnerZip, d.IsPubliclyVisible, d.IsSimulated,
            ReportedState.AsUtc(d.CreatedAt), "");
        // Names looked up from elsewhere are not part of the tower's own record.
        return dto with { Version = VersionOf(dto with { FamilyName = null }) };
    }
}
