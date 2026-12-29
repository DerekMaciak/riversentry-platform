using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

[Route("api/v1/areas")]
public sealed class AreasController(RiverSentryDbContext db, PermissionService permissions)
    : V1Controller(db, permissions)
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AreaDto>>> List(CancellationToken ct)
    {
        var access = await AccessAsync();
        var ids = access.Areas.Keys.ToList();
        var areas = await Load().Where(a => ids.Contains(a.Id)).OrderBy(a => a.Name).ToListAsync(ct);

        return areas.Select(a => ToDto(a, access.Areas[a.Id])).ToList();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AreaDto>> Get(Guid id, CancellationToken ct)
    {
        var access = await AccessAsync();
        if (await RefuseAsync(PermissionService.Area(access, id, AccessRole.Viewer), "Area", id) is { } refused)
            return refused;

        var area = await Load().SingleOrDefaultAsync(a => a.Id == id, ct);
        return area is null ? NotFound() : ToDto(area, access.Areas.GetValueOrDefault(id, AccessRole.Owner));
    }

    [HttpPost]
    public async Task<ActionResult<AreaDto>> Create(AreaRequest request, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "Area", null) is { } refused)
            return refused;
        if (Blank(request.Name) is not { } name) return Invalid("A name is required.");

        var area = new Area
        {
            Id = Guid.CreateVersion7(), Name = name, Description = Blank(request.Description),
            IsActive = request.IsActive ?? true
        };
        Db.Areas.Add(area);
        await Db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, ToDto(area, AccessRole.Owner));
    }

    [HttpPatch("{id:guid}")]
    public async Task<ActionResult<AreaDto>> Update(Guid id, AreaRequest request, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "Area", id) is { } refused)
            return refused;

        var area = await Load(tracked: true).SingleOrDefaultAsync(a => a.Id == id, ct);
        if (area is null) return NotFound();

        if (request.Name is not null)
        {
            if (Blank(request.Name) is not { } name) return Invalid("The name cannot be empty.");
            area.Name = name;
        }
        if (request.Description is not null) area.Description = Blank(request.Description);
        if (request.IsActive is { } active) area.IsActive = active;

        await Db.SaveChangesAsync(ct);
        return ToDto(area, AccessRole.Owner);
    }

    [HttpPut("{id:guid}/families/{familyId:guid}")]
    public async Task<IActionResult> AddFamily(Guid id, Guid familyId, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "Area", id) is { } refused)
            return refused;
        if (!await Db.Areas.AnyAsync(a => a.Id == id, ct) || !await Db.Families.AnyAsync(f => f.Id == familyId, ct))
            return NotFound();

        if (!await Db.AreaFamilies.AnyAsync(l => l.AreaId == id && l.FamilyId == familyId, ct))
        {
            Db.AreaFamilies.Add(new AreaFamily { Id = Guid.CreateVersion7(), AreaId = id, FamilyId = familyId });
            await Db.SaveChangesAsync(ct);
        }

        return NoContent();
    }

    [HttpDelete("{id:guid}/families/{familyId:guid}")]
    public async Task<IActionResult> RemoveFamily(Guid id, Guid familyId, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "Area", id) is { } refused)
            return refused;

        var link = await Db.AreaFamilies.SingleOrDefaultAsync(l => l.AreaId == id && l.FamilyId == familyId, ct);
        if (link is null) return NotFound();

        Db.AreaFamilies.Remove(link);
        await Db.SaveChangesAsync(ct);
        return NoContent();
    }

    private IQueryable<Area> Load(bool tracked = false)
    {
        var areas = Db.Areas.Include(a => a.Families).ThenInclude(l => l.Family);
        return tracked ? areas : areas.AsNoTracking();
    }

    private static AreaDto ToDto(Area area, AccessRole role) => new(area.Id, area.Name, area.Description,
        area.IsActive, role,
        area.Families.Where(l => l.Family is not null)
            .Select(l => new AreaFamilyDto(l.FamilyId, l.Family.Name)).OrderBy(f => f.Name).ToList());
}
