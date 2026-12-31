using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Security;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

[Route("api/v1/device-types")]
public sealed class DeviceTypesController(RiverSentryDbContext db, PermissionService permissions)
    : V1Controller(db, permissions)
{
    /// <summary>Anyone may read the types.</summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<DeviceTypeDto>>> List(CancellationToken ct) =>
        (await Db.ProductTypes.AsNoTracking().OrderBy(t => t.DisplayOrder).ThenBy(t => t.Code).ToListAsync(ct))
        .Select(ToDto).ToList();

    [HttpPost]
    public async Task<ActionResult<DeviceTypeDto>> Create(DeviceTypeRequest request, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "ProductType", null) is { } refused)
            return refused;
        if (Blank(request.Code) is not { } code || Blank(request.Name) is null) return Invalid("A code and a name are required.");
        if (await Db.ProductTypes.AnyAsync(t => t.Code == code, ct)) return Clash("A device type with that code exists.");

        var type = new ProductType { Code = code };
        if (Apply(type, request) is { } error) return Invalid(error);

        Db.ProductTypes.Add(type);
        await Db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, ToDto(type));
    }

    [HttpPatch("{id:int}")]
    public async Task<ActionResult<DeviceTypeDto>> Update(int id, DeviceTypeRequest request, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "ProductType", id) is { } refused)
            return refused;

        var type = await Db.ProductTypes.SingleOrDefaultAsync(t => t.Id == id, ct);
        if (type is null) return NotFound();
        if (request.Code is not null && request.Code != type.Code) return Invalid("A type's code cannot be changed.");

        if (LostSafetyFunction(type, request.Capabilities) is { } lost)
        {
            await Refusals.RecordAsync(HttpContext, "ProductType", type.Code, $"Would take the {lost} away");
            return Clash($"The {lost} is a safety function of this type and cannot be turned off.");
        }

        if (Apply(type, request) is { } error) return Invalid(error);

        await Db.SaveChangesAsync(ct);
        return ToDto(type);
    }

    /// <summary>
    /// Sensing, warning and the power behind them. Once a type is said to have one, an edit cannot say
    /// otherwise, or screens would stop checking it. Given capabilities replace the set as a whole.
    /// </summary>
    internal static string? LostSafetyFunction(ProductType type, CapabilitiesDto? next)
    {
        if (next is null) return null;
        if (type.HasWaterSensor == true && next.WaterSensor != true) return "water sensor";
        if (type.HasLights == true && next.Lights != true) return "lights";
        if (type.HasSpeaker == true && next.Speaker != true) return "speaker";
        if (type.HasBattery == true && next.Battery != true) return "battery";
        if (type.HasCharger == true && next.Charger != true) return "charger";
        return null;
    }

    internal static string? Apply(ProductType type, DeviceTypeRequest request)
    {
        if (Blank(request.ImageRef) is { } image && !IsWebAddress(image)
            && (!image.StartsWith('/') || image.StartsWith("//")))
            return "The image must be a web address or a path on the site.";

        if (request.Name is not null)
        {
            if (Blank(request.Name) is not { } name) return "The name cannot be empty.";
            type.Name = name;
        }
        if (request.Description is not null) type.Description = Blank(request.Description);
        if (request.IsActive is { } active) type.IsActive = active;
        if (request.DisplayOrder is { } order) type.DisplayOrder = order;
        if (request.ImageRef is not null) type.ImageRef = Blank(request.ImageRef);
        if (request.IsPublicByDefault is { } isPublic) type.IsPublicByDefault = isPublic;
        if (request.Capabilities is { } c)
        {
            type.HasWaterSensor = c.WaterSensor;
            type.HasLights = c.Lights;
            type.HasSpeaker = c.Speaker;
            type.HasBattery = c.Battery;
            type.HasCharger = c.Charger;
            type.HasWifi = c.Wifi;
            type.HasCellular = c.Cellular;
        }
        return null;
    }

    private static DeviceTypeDto ToDto(ProductType t) => new(t.Id, t.Code, t.Name, t.Description, t.IsActive,
        t.DisplayOrder, t.ImageRef, t.IsPublicByDefault, Capabilities(t));
}
