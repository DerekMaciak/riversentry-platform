using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Interfaces;
using RiverSentry.Api.Services;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Infrastructure.Ingest;

namespace RiverSentry.Api.Controllers.V1;

[Route("api/v1/towers")]
public sealed class TowersController(
    RiverSentryDbContext db, PermissionService permissions, PublicListing listing)
    : V1Controller(db, permissions)
{
    /// <summary>The towers the caller has been given access to (all of them for River Sentry).</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TowerDto>>> List(Guid? familyId, CancellationToken ct)
    {
        var access = await AccessAsync();
        var ids = access.Devices.Keys.ToList();
        var towers = Db.Devices.AsNoTracking().Include(d => d.ProductType).Include(d => d.Family)
            .Where(d => ids.Contains(d.Id));
        if (familyId is not null) towers = towers.Where(d => d.FamilyId == familyId);

        return (await towers.OrderBy(d => d.Name).ToListAsync(ct)).Select(d => ToDto(d, access)).ToList();
    }

    /// <summary>
    /// Alarm history of the caller's towers that are not registered yet: the public lists leave those out.
    /// Active alarms come first, so that the count never drops one.
    /// </summary>
    [HttpGet("unregistered-alerts")]
    public async Task<ActionResult<IReadOnlyList<AlertEventDto>>> UnregisteredAlerts(
        int count = 50, CancellationToken ct = default)
    {
        var ids = (await AccessAsync()).Devices.Keys.ToList();
        var towers = Db.Devices.Where(listing.Unregistered).Where(d => ids.Contains(d.Id));
        var alerts = await Db.AlertEvents.AsNoTracking().Include(a => a.Device)
            .Where(a => towers.Any(d => d.Id == a.DeviceId))
            .OrderByDescending(a => a.ResolvedAt == null).ThenByDescending(a => a.TriggeredAt)
            .Take(Math.Clamp(count, 1, 200))
            .ToListAsync(ct);
        return alerts.Select(a => new AlertEventDto
        {
            Id = a.Id, DeviceId = a.DeviceId, DeviceName = a.Device.Name, AlarmType = a.AlarmType,
            Severity = a.Severity, Description = a.Description, TriggeredAt = ReportedState.AsUtc(a.TriggeredAt),
            ResolvedAt = a.ResolvedAt is { } at ? ReportedState.AsUtc(at) : null, IsActive = a.IsActive
        }).ToList();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<TowerDto>> Get(Guid id, CancellationToken ct)
    {
        var access = await AccessAsync();
        if (await RefuseAsync(PermissionService.Tower(access, id, AccessRole.Viewer), "Device", id) is { } refused)
            return refused;

        var tower = await FindAsync(id, ct);
        return tower is null ? NotFound() : ToDto(tower, access);
    }

    /// <summary>The newest report of a tower the caller may see, private ones too. 204 when there is none.</summary>
    [HttpGet("{id:guid}/status")]
    public async Task<ActionResult<DeviceStatusDto>> Status(Guid id, CancellationToken ct)
    {
        var access = await AccessAsync();
        if (await RefuseAsync(PermissionService.Tower(access, id, AccessRole.Viewer), "Device", id) is { } refused)
            return refused;

        var latest = await Db.DeviceStatuses.AsNoTracking().Where(s => s.DeviceId == id)
            .OrderByDescending(s => s.ReceivedAt).FirstOrDefaultAsync(ct);
        if (latest is null) return NoContent();

        return new DeviceStatusDto
        {
            DeviceId = latest.DeviceId, State = latest.State, MainVolts = latest.MainVolts,
            BatteryVolts = latest.BatteryVolts, WaterWitch1 = latest.WaterWitch1, WaterWitch2 = latest.WaterWitch2,
            WifiConnected = latest.WifiConnected,
            ReceivedAt = DateTime.SpecifyKind(latest.ReceivedAt, DateTimeKind.Utc)
        };
    }

    /// <summary>What the tower has reported over time, newest first. Each row is what was measured then.</summary>
    [HttpGet("{id:guid}/reports")]
    public async Task<ActionResult<IReadOnlyList<TowerReportRowDto>>> Reports(
        Guid id, int take = 50, CancellationToken ct = default)
    {
        var access = await AccessAsync();
        if (await RefuseAsync(PermissionService.Tower(access, id, AccessRole.Viewer), "Device", id) is { } refused)
            return refused;

        var told = access.IsPlatformAdmin || access.IsPlatformTechnician
            || access.Devices.TryGetValue(id, out var held) && held.Role >= AccessRole.Administrator;
        var rows = await Db.TowerReports.AsNoTracking().Where(r => r.DeviceId == id)
            .OrderByDescending(r => r.MeasuredAt).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        var gateways = rows.Select(r => r.GatewayDeviceId).Distinct().ToList();
        var names = await Db.Devices.AsNoTracking().Where(d => gateways.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        string? Carried(Guid gateway) => gateway == id ? "its own connection"
            : access.IsPlatformAdmin || access.Devices.ContainsKey(gateway) ? names.GetValueOrDefault(gateway)
            : "another tower";

        return rows.Select(r => new TowerReportRowDto(
            ReportedState.AsUtc(r.MeasuredAt), ReportedState.AsUtc(r.ReceivedAt), StateText(r.State), Verdict(r),
            r.BatteryVolts, r.DcVolts,
            r.WaterInputs is { } w ? (w & 1) != 0 : null, r.WaterInputs is { } x ? (x & 2) != 0 : null,
            TowerChecks.All.Where((_, bit) => (r.FaultMask & (1L << bit)) != 0).Select(c => c.Label).ToList(),
            LiveViews.FirmwareText(r.FirmwareVersion), r.UptimeSeconds, r.BootCounter, Carried(r.GatewayDeviceId),
            told ? ReportTrust.IsTrusted(r) : null)).ToList();
    }

    /// <summary>The verdict the report carried, as of when it was measured.</summary>
    private static string Verdict(TowerReport r) =>
        r.HealthFormat != 1 ? "unknown"
        : r.FaultMask != 0 || r.HealthOverall is 3 or 4 ? r.HealthOverall == 3 ? "warning" : "fault"
        : r.HealthOverall == 1 && r.UnknownMask == 0 && r.PassMask != 0 ? "ok" : "incomplete";

    private static string StateText(byte state) => (TowerState)state switch
    {
        TowerState.Init => "Starting up",
        TowerState.Armed => "Armed",
        TowerState.Disarmed => "Disarmed",
        TowerState.AlarmWater => "Water alarm",
        TowerState.AlarmMessage or TowerState.AlarmUpstream => "Upstream alarm",
        TowerState.AlarmDrill => "Drill",
        TowerState.AlarmFire => "Fire alarm",
        TowerState.AlarmTornado => "Tornado alarm",
        TowerState.AlarmStorm => "Storm alarm",
        TowerState.AlarmShooter => "Active shooter alarm",
        _ => "Unknown"
    };

    [HttpGet("{id:guid}/record")]
    public async Task<ActionResult<TowerRecordDto>> Record(Guid id, CancellationToken ct)
    {
        var access = await AccessAsync();
        if (await RefuseAsync(PermissionService.Tower(access, id, AccessRole.Administrator), "Device", id) is { } refused)
            return refused;

        var d = await Db.Devices.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (d is null) return NotFound();
        var address = string.Join(", ", new[] { d.OwnerAddress1, d.OwnerAddress2, d.OwnerCity, d.OwnerState, d.OwnerZip }
            .Where(p => !string.IsNullOrWhiteSpace(p)));
        static DateTime? Utc(DateTime? at) => at is { } value ? ReportedState.AsUtc(value) : null;
        return new TowerRecordDto(d.MacAddress, d.HardwareVersion, d.FirmwareVersion, d.WifiSsid, d.WifiIpAddress,
            d.WifiRssi, d.Elevation, d.Altitude, d.WaterElevation, d.HeightAboveWater, Utc(d.InstalledAt),
            Utc(d.LastServiceAt), Utc(d.RegisteredAt), Utc(d.LastIngestAt), ReportedState.AsUtc(d.CreatedAt),
            Utc(d.UpdatedAt), address.Length == 0 ? null : address);
    }

    [HttpPatch("{id:guid}")]
    public async Task<ActionResult<TowerDto>> Update(Guid id, UpdateTowerRequest request, CancellationToken ct)
    {
        var access = await AccessAsync();
        if (await RefuseAsync(PermissionService.Tower(access, id, AccessRole.Administrator), "Device", id) is { } refused)
            return refused;

        var tower = await FindAsync(id, ct);
        if (tower is null) return NotFound();

        if ((request.FamilyId is not null || request.TypeCode is not null)
            && await RefuseAsync(PermissionService.Platform(access), "Device", id) is { } moveRefused)
            return moveRefused;
        if (request.IsPublic is { } wanted && wanted != tower.IsPubliclyVisible
            && await RefuseAsync(PermissionService.Visibility(access, id), "Device", id) is { } hideRefused)
            return hideRefused;

        if (tower.IsSimulated && (request.IsPublic == true || request.FamilyId is not null))
            return Invalid("A simulated tower stays private and in its own family.");

        if (request.FamilyId is { } into && DemoData.IsDemo(into) != DemoData.IsDemo(id))
            return Invalid("Demo towers and demo families only go with each other.");

        if (request.Name is not null)
        {
            if (Blank(request.Name) is not { } name) return Invalid("The name cannot be empty.");
            tower.Name = name;
        }
        if (request.LocationDescription is not null) tower.LocationDescription = Blank(request.LocationDescription);
        if (request.Notes is not null) tower.Notes = Blank(request.Notes);
        if (request.IsPublic is { } isPublic && isPublic != tower.IsPubliclyVisible) tower.PublicVisibility = isPublic;

        if (request.FamilyId is { } familyId)
        {
            var family = await Db.Families.SingleOrDefaultAsync(f => f.Id == familyId, ct);
            if (family is null) return Invalid("No such family.");
            tower.Family = family;
            tower.FamilyId = familyId;
        }

        if (request.TypeCode is { } code)
        {
            var type = await Db.ProductTypes.SingleOrDefaultAsync(t => t.Code == code, ct);
            if (type is null) return Invalid("No such device type.");
            tower.ChangeType(type, listing.Lists(tower), DateTime.UtcNow);
        }

        tower.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync(ct);
        return ToDto(tower, access);
    }

    private Task<Device?> FindAsync(Guid id, CancellationToken ct) =>
        Db.Devices.Include(d => d.ProductType).Include(d => d.Family).SingleOrDefaultAsync(d => d.Id == id, ct);

    private TowerDto ToDto(Device d, EffectiveAccess access)
    {
        var role = access.Devices.TryGetValue(d.Id, out var tower) ? tower.Role : AccessRole.Owner;

        return new TowerDto(d.Id, d.Name, d.FamilyId, d.Family?.Name, d.ProductType.Code, d.ProductType.Name,
            Capabilities(d.ProductType), d.Latitude, d.Longitude, d.LocationDescription, d.Notes,
            d.ShownState, d.LastStatusAt, d.IsPubliclyVisible, role,
            role >= AccessRole.Administrator ? new TowerOwnerDto(d.OwnerName, d.OwnerPhone, d.OwnerEmail) : null,
            d.IsSimulated, d.ReportsState, !d.IsSimulated && !listing.Registered(d),
            d.IsDisabled,
            d.IsDisabled && d.RemoteDisabledUntil is { } until ? ReportedState.AsUtc(until) : null);
    }
}
