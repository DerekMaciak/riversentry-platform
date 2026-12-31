using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1.Admin;

[Route("api/v1/admin/families")]
public sealed class AdminFamiliesController(RiverSentryDbContext db, PermissionService permissions)
    : AdminController(db, permissions)
{
    [HttpGet]
    public async Task<ActionResult<PageDto<AdminFamilyDto>>> List(
        int page, int pageSize, string? sort, bool desc, string? search, bool? active, CancellationToken ct)
    {
        if (await RequireAdminAsync("Family", null) is { } refused) return refused;

        var families = Db.Families.AsNoTracking();
        if (Blank(search) is { } text)
            families = families.Where(f => f.Name.Contains(text) || f.Description!.Contains(text)
                || f.ContactEmail!.Contains(text) || f.Address!.Contains(text));
        if (active is not null) families = families.Where(f => f.IsActive == active);

        var ordered = sort switch
        {
            "towers" => families.By(f => f.Devices.Count, desc),
            "active" => families.By(f => f.IsActive, desc),
            "contact" => families.By(f => f.ContactEmail, desc),
            "created" => families.By(f => f.CreatedAt, desc),
            _ => families.By(f => f.Name, desc)
        };
        var total = await families.CountAsync(ct);
        var rows = await ordered.ThenBy(f => f.Id).Skip(Skip(page, pageSize)).Take(Size(pageSize))
            .Select(f => new { Family = f, Towers = f.Devices.Count }).ToListAsync(ct);
        return new PageDto<AdminFamilyDto>(rows.Select(r => ToDto(r.Family, r.Towers)).ToList(), total);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AdminFamilyDto>> Get(Guid id, CancellationToken ct)
    {
        if (await RequireAdminAsync("Family", id) is { } refused) return refused;
        var family = await Db.Families.AsNoTracking().SingleOrDefaultAsync(f => f.Id == id, ct);
        return family is null ? NotFound() : ToDto(family, await TowersAsync(id, ct));
    }

    [HttpPost]
    public async Task<ActionResult<AdminFamilyDto>> Create(AdminFamilyRequest request, CancellationToken ct)
    {
        if (await RequireAdminAsync("Family", null) is { } refused) return refused;

        var family = new Family { Id = Guid.CreateVersion7(), CreatedAt = DateTime.UtcNow, HiddenWhileEmpty = true };
        if (Apply(family, request) is { } error) return Invalid(error);
        Db.Families.Add(family);
        await Db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, ToDto(family, 0));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<AdminFamilyDto>> Update(Guid id, AdminFamilyRequest request, CancellationToken ct)
    {
        if (await RequireAdminAsync("Family", id) is { } refused) return refused;

        return await InTransactionAsync<ActionResult<AdminFamilyDto>>(async () =>
        {
            await Db.Database.SqlQuery<Guid>($"SELECT Id AS Value FROM Families WITH (UPDLOCK, HOLDLOCK) WHERE Id = {id}")
                .ToListAsync(ct);
            var family = await Db.Families.SingleOrDefaultAsync(f => f.Id == id, ct);
            if (family is null) return NotFound();
            if (ToDto(family, 0).Version != request.Version) return Stale();
            if (Apply(family, request) is { } error) return Invalid(error);

            await Db.SaveChangesAsync(ct);
            return ToDto(family, await TowersAsync(id, ct));
        }, ct);
    }

    private Task<int> TowersAsync(Guid id, CancellationToken ct) => Db.Devices.CountAsync(d => d.FamilyId == id, ct);

    // The same rules as the family pages; here the whole record is sent, so what is empty is cleared.
    private static string? Apply(Family family, AdminFamilyRequest r) => FamilyAdminController.Apply(family,
        new FamilyRequest
        {
            Name = r.Name ?? "", Description = r.Description ?? "", ContactEmail = r.ContactEmail ?? "",
            ContactPhone = r.ContactPhone ?? "", Address = r.Address ?? "", WebsiteUrl = r.WebsiteUrl ?? "",
            LogoUrl = r.LogoUrl ?? "", IsActive = r.IsActive
        });

    private static AdminFamilyDto ToDto(Family f, int towers) => new(f.Id, f.Name, f.Description, f.ContactEmail,
        f.ContactPhone, f.Address, f.WebsiteUrl, f.LogoUrl, f.IsActive, towers, ReportedState.AsUtc(f.CreatedAt),
        VersionOf(f.Name, f.Description, f.ContactEmail, f.ContactPhone, f.Address, f.WebsiteUrl, f.LogoUrl, f.IsActive));
}
