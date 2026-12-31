using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Security;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1.Admin;

[Route("api/v1/admin/device-types")]
public sealed class AdminDeviceTypesController(RiverSentryDbContext db, PermissionService permissions)
    : AdminController(db, permissions)
{
    [HttpGet]
    public async Task<ActionResult<PageDto<AdminDeviceTypeDto>>> List(
        int page, int pageSize, string? sort, bool desc, string? search, bool? active, CancellationToken ct)
    {
        if (await RequireAdminAsync("ProductType", null) is { } refused) return refused;

        var types = Db.ProductTypes.AsNoTracking();
        if (Blank(search) is { } text)
            types = types.Where(t => t.Code.Contains(text) || t.Name.Contains(text) || t.Description!.Contains(text));
        if (active is not null) types = types.Where(t => t.IsActive == active);

        var ordered = sort switch
        {
            "code" => types.By(t => t.Code, desc),
            "name" => types.By(t => t.Name, desc),
            "active" => types.By(t => t.IsActive, desc),
            "towers" => types.By(t => t.Devices.Count, desc),
            _ => types.By(t => t.DisplayOrder, desc)
        };
        var total = await types.CountAsync(ct);
        var rows = await ordered.ThenBy(t => t.Code).Skip(Skip(page, pageSize)).Take(Size(pageSize))
            .Select(t => new { Type = t, Towers = t.Devices.Count }).ToListAsync(ct);
        return new PageDto<AdminDeviceTypeDto>(rows.Select(r => ToDto(r.Type, r.Towers)).ToList(), total);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<AdminDeviceTypeDto>> Get(int id, CancellationToken ct)
    {
        if (await RequireAdminAsync("ProductType", id) is { } refused) return refused;
        var type = await Db.ProductTypes.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, ct);
        return type is null ? NotFound() : ToDto(type, await TowersAsync(id, ct));
    }

    [HttpPost]
    public async Task<ActionResult<AdminDeviceTypeDto>> Create(AdminDeviceTypeRequest request, CancellationToken ct)
    {
        if (await RequireAdminAsync("ProductType", null) is { } refused) return refused;
        if (Blank(request.Code) is not { } code) return Invalid("A code and a name are required.");
        if (await Db.ProductTypes.AnyAsync(t => t.Code == code, ct)) return Clash("A device type with that code exists.");

        var type = new ProductType { Code = code };
        if (DeviceTypesController.Apply(type, Change(request)) is { } error) return Invalid(error);
        Db.ProductTypes.Add(type);
        await Db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, ToDto(type, 0));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<AdminDeviceTypeDto>> Update(
        int id, AdminDeviceTypeRequest request, CancellationToken ct)
    {
        if (await RequireAdminAsync("ProductType", id) is { } refused) return refused;

        return await InTransactionAsync<ActionResult<AdminDeviceTypeDto>>(async () =>
        {
            await Db.Database
                .SqlQuery<int>($"SELECT Id AS Value FROM ProductTypes WITH (UPDLOCK, HOLDLOCK) WHERE Id = {id}")
                .ToListAsync(ct);
            var type = await Db.ProductTypes.SingleOrDefaultAsync(t => t.Id == id, ct);
            if (type is null) return NotFound();
            if (ToDto(type, 0).Version != request.Version) return Stale();
            if (request.Code is not null && request.Code != type.Code) return Invalid("A type's code cannot be changed.");

            if (DeviceTypesController.LostSafetyFunction(type, request.Capabilities) is { } lost)
            {
                await Refusals.RecordAsync(HttpContext, "ProductType", type.Code, $"Would take the {lost} away");
                return Clash($"The {lost} is a safety function of this type and cannot be turned off.");
            }
            if (DeviceTypesController.Apply(type, Change(request)) is { } error) return Invalid(error);

            await Db.SaveChangesAsync(ct);
            return ToDto(type, await TowersAsync(id, ct));
        }, ct);
    }

    private Task<int> TowersAsync(int id, CancellationToken ct) => Db.Devices.CountAsync(d => d.ProductTypeId == id, ct);

    private static DeviceTypeRequest Change(AdminDeviceTypeRequest r) => new()
    {
        Name = r.Name ?? "", Description = r.Description ?? "", IsActive = r.IsActive, DisplayOrder = r.DisplayOrder,
        ImageRef = r.ImageRef ?? "", IsPublicByDefault = r.IsPublicByDefault, Capabilities = r.Capabilities
    };

    private static AdminDeviceTypeDto ToDto(ProductType t, int towers) => new(t.Id, t.Code, t.Name, t.Description,
        t.IsActive, t.DisplayOrder, t.ImageRef, t.IsPublicByDefault, Capabilities(t), towers,
        VersionOf(t.Name, t.Description, t.IsActive, t.DisplayOrder, t.ImageRef, t.IsPublicByDefault, Capabilities(t)));
}
