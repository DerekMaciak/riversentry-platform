using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1.Admin;

[Route("api/v1/admin/areas")]
public sealed class AdminAreasController(RiverSentryDbContext db, PermissionService permissions)
    : AdminController(db, permissions)
{
    [HttpGet]
    public async Task<ActionResult<PageDto<AdminAreaDto>>> List(
        int page, int pageSize, string? sort, bool desc, string? search, bool? active, CancellationToken ct)
    {
        if (await RequireAdminAsync("Area", null) is { } refused) return refused;

        var areas = Db.Areas.AsNoTracking();
        if (Blank(search) is { } text)
            areas = areas.Where(a => a.Name.Contains(text) || a.Description!.Contains(text));
        if (active is not null) areas = areas.Where(a => a.IsActive == active);

        var ordered = sort switch
        {
            "families" => areas.By(a => a.Families.Count, desc),
            "active" => areas.By(a => a.IsActive, desc),
            "created" => areas.By(a => a.CreatedAt, desc),
            _ => areas.By(a => a.Name, desc)
        };
        var total = await areas.CountAsync(ct);
        var rows = await ordered.ThenBy(a => a.Id).Skip(Skip(page, pageSize)).Take(Size(pageSize))
            .Select(a => new { Area = a, Families = a.Families.Count }).ToListAsync(ct);
        return new PageDto<AdminAreaDto>(rows.Select(r => ToDto(r.Area, r.Families)).ToList(), total);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AdminAreaDto>> Get(Guid id, CancellationToken ct)
    {
        if (await RequireAdminAsync("Area", id) is { } refused) return refused;
        var area = await Db.Areas.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct);
        return area is null ? NotFound() : ToDto(area, await FamiliesAsync(id, ct));
    }

    [HttpPost]
    public async Task<ActionResult<AdminAreaDto>> Create(AdminAreaRequest request, CancellationToken ct)
    {
        if (await RequireAdminAsync("Area", null) is { } refused) return refused;
        if (Blank(request.Name) is not { } name) return Invalid("A name is required.");

        var area = new Area
        {
            Id = Guid.CreateVersion7(), Name = name, Description = Blank(request.Description),
            IsActive = request.IsActive!.Value
        };
        Db.Areas.Add(area);
        await Db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, ToDto(area, 0));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<AdminAreaDto>> Update(Guid id, AdminAreaRequest request, CancellationToken ct)
    {
        if (await RequireAdminAsync("Area", id) is { } refused) return refused;
        if (Blank(request.Name) is not { } name) return Invalid("The name cannot be empty.");

        return await InTransactionAsync<ActionResult<AdminAreaDto>>(async () =>
        {
            await Db.Database.SqlQuery<Guid>($"SELECT Id AS Value FROM Areas WITH (UPDLOCK, HOLDLOCK) WHERE Id = {id}")
                .ToListAsync(ct);
            var area = await Db.Areas.SingleOrDefaultAsync(a => a.Id == id, ct);
            if (area is null) return NotFound();
            if (ToDto(area, 0).Version != request.Version) return Stale();

            area.Name = name;
            area.Description = Blank(request.Description);
            area.IsActive = request.IsActive!.Value;
            await Db.SaveChangesAsync(ct);
            return ToDto(area, await FamiliesAsync(id, ct));
        }, ct);
    }

    private Task<int> FamiliesAsync(Guid id, CancellationToken ct) => Db.AreaFamilies.CountAsync(l => l.AreaId == id, ct);

    private static AdminAreaDto ToDto(Area a, int families) => new(a.Id, a.Name, a.Description, a.IsActive, families,
        ReportedState.AsUtc(a.CreatedAt), VersionOf(a.Name, a.Description, a.IsActive));
}
