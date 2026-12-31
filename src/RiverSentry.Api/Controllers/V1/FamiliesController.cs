using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Interfaces;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

[Route("api/v1/families")]
public sealed class FamilyAdminController(RiverSentryDbContext db, PermissionService permissions)
    : V1Controller(db, permissions)
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<FamilyDetailDto>>> List(CancellationToken ct)
    {
        var access = await AccessAsync();
        var ids = access.Families.Keys.ToList();
        var families = await Db.Families.AsNoTracking().Include(f => f.Devices)
            .Where(f => ids.Contains(f.Id)).OrderBy(f => f.Name).ToListAsync(ct);

        return families.Select(f => ToDto(f, access)).ToList();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<FamilyDetailDto>> Get(Guid id, CancellationToken ct)
    {
        var access = await AccessAsync();
        if (await RefuseAsync(PermissionService.Family(access, id, AccessRole.Viewer), "Family", id) is { } refused)
            return refused;

        var family = await FindAsync(id, ct);
        return family is null ? NotFound() : ToDto(family, access);
    }

    [HttpPost]
    public async Task<ActionResult<FamilyDetailDto>> Create(FamilyRequest request, CancellationToken ct)
    {
        var access = await AccessAsync();
        if (await RefuseAsync(PermissionService.Platform(access), "Family", null) is { } refused) return refused;
        if (Blank(request.Name) is null) return Invalid("A name is required.");

        var family = new Family { Id = Guid.CreateVersion7(), CreatedAt = DateTime.UtcNow, HiddenWhileEmpty = true };
        if (Apply(family, request) is { } error) return Invalid(error);

        Db.Families.Add(family);
        await Db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, ToDto(family, access));
    }

    [HttpPatch("{id:guid}")]
    public async Task<ActionResult<FamilyDetailDto>> Update(Guid id, FamilyRequest request, CancellationToken ct)
    {
        var access = await AccessAsync();
        if (await RefuseAsync(PermissionService.Family(access, id, AccessRole.Administrator), "Family", id) is { } refused)
            return refused;
        if ((request.Name is not null || request.IsActive is not null)
            && await RefuseAsync(PermissionService.Platform(access), "Family", id) is { } nameRefused)
            return nameRefused;

        var family = await FindAsync(id, ct);
        if (family is null) return NotFound();
        if (Apply(family, request) is { } error) return Invalid(error);

        await Db.SaveChangesAsync(ct);
        return ToDto(family, access);
    }

    private Task<Family?> FindAsync(Guid id, CancellationToken ct) =>
        Db.Families.Include(f => f.Devices).SingleOrDefaultAsync(f => f.Id == id, ct);

    internal static string? Apply(Family family, FamilyRequest request)
    {
        foreach (var link in new[] { Blank(request.WebsiteUrl), Blank(request.LogoUrl) })
            if (link is not null && !IsWebAddress(link)) return "Links must be http or https addresses.";

        if (request.Name is not null)
        {
            if (Blank(request.Name) is not { } name) return "The name cannot be empty.";
            family.Name = name;
        }
        if (request.Description is not null) family.Description = Blank(request.Description);
        if (request.ContactEmail is not null) family.ContactEmail = Blank(request.ContactEmail);
        if (request.ContactPhone is not null) family.ContactPhone = Blank(request.ContactPhone);
        if (request.Address is not null) family.Address = Blank(request.Address);
        if (request.WebsiteUrl is not null) family.WebsiteUrl = Blank(request.WebsiteUrl);
        if (request.LogoUrl is not null) family.LogoUrl = Blank(request.LogoUrl);
        if (request.IsActive is { } active) family.IsActive = active;
        return null;
    }

    private static FamilyDetailDto ToDto(Family f, EffectiveAccess access) => new(
        f.Id, f.Name, f.Description, f.ContactEmail, f.ContactPhone, f.Address, f.WebsiteUrl, f.LogoUrl, f.IsActive,
        access.Families.TryGetValue(f.Id, out var held) ? held.Role : AccessRole.Owner,
        f.Devices.Count);
}
