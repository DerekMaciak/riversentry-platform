using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Domain;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Requests;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

[Route("api/v1")]
public sealed class MaintenanceHistoryController(
    RiverSentryDbContext db, PermissionService permissions, MaintenanceService maintenance, PublicListing listing)
    : V1Controller(db, permissions)
{
    /// <summary>The history of publicly visible towers, for anyone, without private details.</summary>
    [HttpGet("public/maintenance")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<PublicMaintenanceDto>>> Public(
        Guid? deviceId, int count = 50, CancellationToken ct = default) =>
        await Db.MaintenanceRecords.AsNoTracking()
            .Where(m => Db.Devices.Where(listing.Listed).Any(d => d.Id == m.DeviceId))
            .Where(m => deviceId == null || m.DeviceId == deviceId)
            .OrderByDescending(m => m.PerformedAt)
            .Take(Math.Clamp(count, 1, 200))
            .Select(m => new PublicMaintenanceDto(m.Id, m.DeviceId, m.Device.Name, m.ServiceType, m.PerformedAt))
            .ToListAsync(ct);

    /// <summary>Full records of the towers the caller has access to.</summary>
    [HttpGet("maintenance")]
    public async Task<ActionResult<IReadOnlyList<MaintenanceRecordDto>>> List(
        Guid? deviceId, int count = 50, CancellationToken ct = default)
    {
        var access = await AccessAsync();
        if (deviceId is { } one
            && await RefuseAsync(PermissionService.Tower(access, one, AccessRole.Viewer), "Device", one) is { } refused)
            return refused;

        var ids = deviceId is { } id ? [id] : access.Devices.Keys.ToList();
        var recent = await Db.MaintenanceRecords.AsNoTracking()
            .Where(m => ids.Contains(m.DeviceId))
            .OrderByDescending(m => m.PerformedAt)
            .Take(Math.Clamp(count, 1, 200))
            .Select(m => m.Id)
            .ToListAsync(ct);

        var records = new List<MaintenanceRecordDto>();
        foreach (var record in recent)
            if (await maintenance.GetByIdAsync(record, ct) is { } dto)
                records.Add(dto);
        return records;
    }

    [HttpPost("maintenance")]
    public async Task<ActionResult<MaintenanceRecordDto>> Create(CreateMaintenanceRequest request, CancellationToken ct)
    {
        var access = await AccessAsync();
        var permit = PermissionService.Tower(access, request.DeviceId, AccessRole.Administrator);
        if (await RefuseAsync(permit, "Device", request.DeviceId) is { } refused) return refused;

        if (!Enum.IsDefined(request.ServiceType)) return Invalid("Unknown service type.");
        // An emptied date box arrives as the year 1.
        if (request.PerformedAt.Year < 2000) return Invalid("Enter the date the work was done.");
        // The history is public, and a day that has not come yet cannot be work done. The margin covers time zones.
        if (request.PerformedAt > DateTime.UtcNow.AddDays(2)) return Invalid("The date cannot be in the future.");
        if (request.NewLatitude is < -90 or > 90 || request.NewLongitude is < -180 or > 180
            || request.NewLatitude is null != request.NewLongitude is null)
            return Invalid("A new position needs a valid latitude and longitude.");
        if (request.Notes?.Length > 2000 || request.PerformedBy?.Length > 200
            || request.FirmwareVersionBefore?.Length > 50 || request.FirmwareVersionAfter?.Length > 50)
            return Invalid("A value is too long.");
        if (!await Db.Devices.AnyAsync(d => d.Id == request.DeviceId, ct)) return NotFound();

        request.PerformedBy = Blank(request.PerformedBy)
            ?? (await Db.Users.AsNoTracking().SingleAsync(u => u.Id == UserId, ct)).DisplayName;

        var record = await maintenance.CreateAsync(request, ct);
        return StatusCode(StatusCodes.Status201Created, record);
    }

    [HttpDelete("maintenance/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var access = await AccessAsync();
        var record = await maintenance.GetByIdAsync(id, ct);
        var permit = record is null
            ? Permit.Hidden
            : PermissionService.Tower(access, record.DeviceId, AccessRole.Administrator);
        if (await RefuseAsync(permit, "MaintenanceRecord", id) is { } refused) return refused;

        await maintenance.DeleteAsync(id, ct);
        return NoContent();
    }
}
