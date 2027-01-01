using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.Follow;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Demo;

/// <summary>
/// Writes, plays and removes the demo data. Every row it writes belongs to a demo tower, family or area
/// (<see cref="DemoData"/>), and it reads and changes no others. It sends nothing anywhere: it records no
/// licensed event, so no webhook follows.
/// </summary>
public sealed class DemoService(RiverSentryDbContext db)
{
    /// <summary>One writer at a time: the buttons, the flood and the refresher.</summary>
    private static readonly SemaphoreSlim Writing = new(1, 1);

    private static readonly long AllChecks = (1L << TowerChecks.All.Length) - 1;
    private static readonly TimeSpan SilentFor = TimeSpan.FromHours(5);

    public sealed record Status(int Families, int Towers, int Guards, int Sounding);

    public async Task<Status> StatusAsync(CancellationToken ct)
    {
        var towers = await Towers().AsNoTracking().Select(d => d.ProductType.Code).ToListAsync(ct);
        var families = await db.Families.AsNoTracking().Where(f => FamilyIds.Contains(f.Id)).CountAsync(ct);
        var guards = towers.Count(c => c == DemoData.RiverGuardType);
        var sounding = await db.IncidentTowers.AsNoTracking()
            .CountAsync(p => TowerIds.Contains(p.DeviceId) && p.IsActive, ct);
        return new Status(families, towers.Count - guards, guards, sounding);
    }

    private static readonly List<Guid> FamilyIds = DemoPlan.Families.Select(f => f.Id).ToList();
    private static readonly List<Guid> TowerIds = DemoPlan.Towers.Select(t => t.Id).ToList();
    private static readonly List<Guid> AreaIds = DemoPlan.Areas.Select(a => a.Id).ToList();

    private IQueryable<Device> Towers() => db.Devices.Where(d => TowerIds.Contains(d.Id));

    /// <summary>Adds whatever is missing and puts the demo back to calm. Trigger links people set are kept.</summary>
    public Task LoadAsync(Guid userId, CancellationToken ct, Action<string>? stage = null) => WriteAsync(async () =>
    {
        stage?.Invoke("adding families and areas");
        var types = await db.ProductTypes.ToDictionaryAsync(t => t.Code, ct);
        var now = DateTime.UtcNow;

        var families = await db.Families.Where(f => FamilyIds.Contains(f.Id)).Select(f => f.Id).ToListAsync(ct);
        var added = DemoPlan.Families.Where(f => !families.Contains(f.Id)).ToList();
        db.Families.AddRange(added.Select(f => new Family
        {
            Id = f.Id, Name = f.Name, CreatedAt = now, IsActive = true, HiddenWhileEmpty = true,
            Description = $"DEMO data: an invented site on the {f.Reach}. Not a real place or customer."
        }));

        var areas = await db.Areas.Where(a => AreaIds.Contains(a.Id)).Select(a => a.Id).ToListAsync(ct);
        foreach (var area in DemoPlan.Areas.Where(a => !areas.Contains(a.Id)))
        {
            db.Areas.Add(new Area { Id = area.Id, Name = area.Name, Description = "DEMO data", CreatedAt = now });
            db.AreaFamilies.AddRange(area.Families.Select(n => new AreaFamily
            {
                Id = DemoData.Id(6, n), AreaId = area.Id, FamilyId = DemoPlan.Families[n - 1].Id
            }));
        }

        var held = (await Towers().Select(d => d.Id).ToListAsync(ct)).ToHashSet();
        var missing = DemoPlan.Towers.Where(t => !held.Contains(t.Id)).ToList();
        stage?.Invoke($"adding {missing.Count} towers");
        foreach (var t in missing)
        {
            var type = types[t.Type];
            db.Devices.Add(new Device
            {
                Id = t.Id, Name = t.Name, MacAddress = t.Mac, ProductTypeId = type.Id,
                FamilyId = DemoPlan.Families[t.Family - 1].Id, Latitude = t.Latitude, Longitude = t.Longitude,
                LocationDescription = t.Location, Notes = "DEMO data", IsSimulated = true, PublicVisibility = false,
                CreatedAt = now, InstalledAt = now.AddDays(-200), RegisteredAt = t.Senses ? now : null,
                FirmwareVersion = t.Reports ? "1.0.42" : null
            });
            if (t.Senses) db.TowerIdentityKeys.Add(NewKey(t, now));
        }
        await db.SaveChangesAsync(ct);

        stage?.Invoke("adding trigger links");
        await FollowAsync(added.Select(f => f.Number).ToHashSet(), userId, now, ct);
        stage?.Invoke("setting every tower to calm");
        await CalmAsync(ct);
    }, ct);

    /// <summary>A key nobody holds the private half of: the tower can be listed to follow, and nothing can sign as it.</summary>
    private static TowerIdentityKey NewKey(DemoPlan.Tower tower, DateTime now)
    {
        using var pair = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var point = pair.ExportParameters(false).Q;
        byte[] publicKey = [.. point.X!, .. point.Y!];
        return new TowerIdentityKey
        {
            Id = DemoData.Id(3, tower.Number), DeviceId = tower.Id, Algorithm = TowerSigning.Algorithm,
            PublicKey = publicKey, SealingPublicKey = publicKey, KeyId = TowerSigning.KeyId(publicKey),
            Protection = (byte)KeyProtection.Software, Provenance = KeyProvenance.Technician,
            Status = IdentityKeyStatus.Active, RegisteredAt = now
        };
    }

    private async Task FollowAsync(HashSet<int> newFamilies, Guid userId, DateTime now, CancellationToken ct)
    {
        var keys = await db.TowerIdentityKeys.AsNoTracking().Where(k => TowerIds.Contains(k.DeviceId))
            .ToDictionaryAsync(k => k.DeviceId, ct);
        foreach (var group in DemoPlan.Follows.Where(f => newFamilies.Contains(f.Family)).GroupBy(f => f.Family))
        {
            var family = DemoPlan.Families[group.Key - 1].Id;
            db.FollowLists.Add(new FollowList { FamilyId = family, ListVersion = 1, UpdatedAt = now, UpdatedByUserId = userId });
            foreach (var (_, name) in group)
            {
                var source = DemoPlan.Towers.Single(t => t.Name == name);
                var key = keys[source.Id];
                db.FollowEntries.Add(new FollowEntry
                {
                    Id = Guid.CreateVersion7(), FamilyId = family, SourceDeviceId = source.Id,
                    Node = TowerNodeId.FromMac(source.Mac)!.Value, PublicKey = key.PublicKey, KeyId = key.KeyId,
                    Name = source.Name, Label = FollowWire.CleanLabel(source.Name), AddedAt = now, AddedByUserId = userId
                });
            }
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Ends the flood: no demo alarm, every demo tower as the plan has it, and heard just now.</summary>
    public Task ResetAsync(CancellationToken ct) => WriteAsync(() => CalmAsync(ct), ct);

    private async Task CalmAsync(CancellationToken ct)
    {
        db.Incidents.RemoveRange(await db.Incidents.Where(i => FamilyIds.Contains(i.ScopeId)).Include(i => i.Towers)
            .ToListAsync(ct));
        var towers = await Towers().ToDictionaryAsync(d => d.Id, ct);
        var reports = await db.TowerReports.Where(r => TowerIds.Contains(r.DeviceId)).ToDictionaryAsync(r => r.DeviceId, ct);
        var now = DateTime.UtcNow;

        foreach (var plan in DemoPlan.Towers)
        {
            if (!towers.TryGetValue(plan.Id, out var tower)) continue;
            var heard = plan.Fault == DemoPlan.Fault.Silent ? now - SilentFor : now;
            tower.State = DeviceState.Armed;
            tower.IsOnline = plan.Fault != DemoPlan.Fault.Silent;
            tower.RemoteDisable = (byte)(plan.Fault == DemoPlan.Fault.Disabled ? 2 : 0);
            tower.RemoteDisableConfirmedAt = plan.Fault == DemoPlan.Fault.Disabled ? tower.RemoteDisableConfirmedAt ?? now : null;
            tower.LastStatusAt = heard;
            if (!plan.Reports) continue;

            tower.LastIngestAt = heard;
            if (!reports.TryGetValue(plan.Id, out var report))
            {
                report = new TowerReport { Id = DemoData.Id(4, plan.Number), DeviceId = plan.Id, GatewayDeviceId = plan.Id };
                db.TowerReports.Add(report);
            }
            Measure(report, plan, heard);
        }
        await db.SaveChangesAsync(ct);
    }

    private static void Measure(TowerReport r, DemoPlan.Tower plan, DateTime at)
    {
        long fault = plan.Fault switch
        {
            DemoPlan.Fault.Battery or DemoPlan.Fault.LowBattery => Check("battery"),
            DemoPlan.Fault.WaterSensor => Check("waterSensor1"),
            DemoPlan.Fault.Speaker => Check("speaker"),
            _ => 0
        };
        r.MeasuredAt = r.ReceivedAt = at;
        r.LogId = 1;
        r.State = (byte)(plan.Fault == DemoPlan.Fault.Disarmed ? TowerState.Disarmed : TowerState.Armed);
        r.WaterInputs = plan.Senses ? (byte)0 : null;
        r.BatteryVolts = plan.Fault switch
        {
            DemoPlan.Fault.LowBattery => 11.3,
            DemoPlan.Fault.Battery => 10.4,
            _ => Math.Round(12.5 + plan.Number % 7 * 0.1, 1)
        };
        r.DcVolts = 13.8;
        r.FirmwareVersion = (1L << 24) | 42;
        r.HealthFormat = 1;
        r.HealthOverall = (byte)(fault == 0 ? 1 : plan.Fault == DemoPlan.Fault.LowBattery ? 3 : 4);
        r.FaultMask = fault;
        r.PassMask = AllChecks & ~fault;
        r.UptimeSeconds = 86_400 + plan.Number;
        r.BootCounter = 3;
        r.Verification = (byte)Verification.Verified;
    }

    private static long Check(string name) => 1L << Array.FindIndex(TowerChecks.All, c => c.Name == name);

    /// <summary>
    /// Marks the demo towers as heard just now, so that they do not turn Unknown in front of people. The silent
    /// ones stay silent. Nothing is done while they are still current.
    /// </summary>
    public Task<bool> KeepCurrentAsync(TimeSpan olderThan, CancellationToken ct) => Writing.CurrentCount == 0
        // Someone is writing, which can take a while: a page being read must not wait for it.
        ? Task.FromResult(false)
        : WriteAsync(async () =>
    {
        var silent = DemoPlan.Towers.Where(t => t.Fault == DemoPlan.Fault.Silent).Select(t => t.Id).ToHashSet();
        var now = DateTime.UtcNow;
        var before = now - olderThan;
        var towers = await Towers().Where(d => d.LastStatusAt < before).ToListAsync(ct);
        towers = towers.Where(d => !silent.Contains(d.Id)).ToList();
        if (towers.Count == 0) return false;

        var ids = towers.Select(t => t.Id).ToList();
        foreach (var report in await db.TowerReports.Where(r => ids.Contains(r.DeviceId)).ToListAsync(ct))
            report.MeasuredAt = report.ReceivedAt = now;
        foreach (var tower in towers)
        {
            tower.LastStatusAt = now;
            if (tower.LastIngestAt != null) tower.LastIngestAt = now;
        }
        await db.SaveChangesAsync(ct);
        return true;
    }, ct);

    /// <summary>
    /// The flood as far as <paramref name="frontKm"/> down the river. A tower at the water's edge that the water
    /// has reached is wet. A family sounds when any one of its own towers is wet, or any one tower it follows is:
    /// only from water, so one family's alarm is never passed on to a third.
    /// </summary>
    public Task<int> FloodAsync(double frontKm, long run, CancellationToken ct) => WriteAsync(async () =>
    {
        var towers = await Towers().ToDictionaryAsync(d => d.Id, ct);
        var reports = await db.TowerReports.Where(r => TowerIds.Contains(r.DeviceId)).ToDictionaryAsync(r => r.DeviceId, ct);
        var follows = await db.FollowEntries.AsNoTracking().Where(e => FamilyIds.Contains(e.FamilyId)).ToListAsync(ct);
        var incidents = await db.Incidents.Include(i => i.Towers).Where(i => FamilyIds.Contains(i.ScopeId))
            .ToDictionaryAsync(i => i.ScopeId, ct);
        var now = DateTime.UtcNow;

        var wet = DemoPlan.Towers
            .Where(t => t.AtWater && t.RiverKm <= frontKm && towers.ContainsKey(t.Id)
                && t.Fault is not (DemoPlan.Fault.Silent or DemoPlan.Fault.Disabled or DemoPlan.Fault.WaterSensor
                    or DemoPlan.Fault.Disarmed))
            .OrderBy(t => t.RiverKm).ToList();
        var wetIds = wet.Select(t => t.Id).ToHashSet();

        foreach (var family in DemoPlan.Families)
        {
            var followed = follows.Where(f => f.FamilyId == family.Id).Select(f => f.SourceDeviceId).ToHashSet();
            var own = wet.Where(t => t.Family == family.Number).ToList();
            var source = own.Concat(wet.Where(t => followed.Contains(t.Id))).FirstOrDefault();
            if (source is null) continue;

            if (!incidents.TryGetValue(family.Id, out var incident))
            {
                incident = new Incident
                {
                    Id = Guid.CreateVersion7(), ScopeId = family.Id, OriginNode = TowerNodeId.FromMac(source.Mac)!.Value,
                    OriginSequence = run, StartedAt = now, UpdatedAt = now
                };
                db.Incidents.Add(incident);
            }

            // Disabled, silent and disarmed towers do not sound, and a model without software reports nothing.
            foreach (var plan in DemoPlan.Towers.Where(t => t.Family == family.Number && t.Reports
                         && t.Fault is not (DemoPlan.Fault.Silent or DemoPlan.Fault.Disabled or DemoPlan.Fault.Disarmed)))
            {
                if (!towers.TryGetValue(plan.Id, out var tower)) continue;
                var isWet = wetIds.Contains(plan.Id);
                var part = incident.Towers.FirstOrDefault(p => p.DeviceId == plan.Id);
                if (part is null)
                {
                    part = new IncidentTower
                    {
                        Id = Guid.CreateVersion7(), IncidentId = incident.Id, DeviceId = plan.Id, LogId = 1,
                        OnSequence = run, AlarmKind = (byte)(isWet ? TowerAlarmKind.Water : TowerAlarmKind.Upstream),
                        Cause = (byte)(isWet ? TowerCause.WaterSensor : TowerCause.Relay),
                        ReceivedFromNode = isWet ? 0 : (source.Family == family.Number ? incident.OriginNode : 0),
                        Reality = (byte)TowerReality.Real, OnAt = now, OnReceivedAt = now, IsActive = true,
                        Verified = true, VerifiedLogId = 1, VerifiedOnSequence = run, VerifiedOnReceivedAt = now
                    };
                    incident.Towers.Add(part);
                    // Its id is already set, so EF would otherwise take it for a row to update.
                    db.IncidentTowers.Add(part);
                    incident.UpdatedAt = now;
                }
                else if (isWet && part.Cause != (byte)TowerCause.WaterSensor)
                {
                    (part.Cause, part.AlarmKind, part.ReceivedFromNode) =
                        ((byte)TowerCause.WaterSensor, (byte)TowerAlarmKind.Water, 0);
                    incident.UpdatedAt = now;
                }

                // Only what changed is written: a step then takes well under its own time, with hundreds of towers.
                var state = isWet ? DeviceState.AlarmWater : DeviceState.AlarmUpstream;
                if (tower.State == state) continue;
                tower.State = state;
                if (reports.TryGetValue(plan.Id, out var report))
                {
                    report.State = (byte)(isWet ? TowerState.AlarmWater : TowerState.AlarmUpstream);
                    if (isWet) report.WaterInputs = 3;
                    report.MeasuredAt = report.ReceivedAt = now;
                    tower.LastStatusAt = tower.LastIngestAt = now;
                }
            }
        }
        await db.SaveChangesAsync(ct);
        return wet.Count;
    }, ct);

    /// <summary>Removes the demo data and what hangs from it. The audit log keeps the record that it was there.</summary>
    public async Task<string?> RemoveAsync(CancellationToken ct, Action<string>? stage = null) => await WriteAsync(async () =>
    {
        // A real tower that found its way into a demo family would be changed by removing the family.
        var strays = await db.Devices.AsNoTracking()
            .Where(d => d.FamilyId != null && FamilyIds.Contains(d.FamilyId.Value) && !TowerIds.Contains(d.Id))
            .Select(d => d.Name).Take(3).ToListAsync(ct);
        if (strays.Count > 0)
            return $"Nothing was removed: {string.Join(", ", strays)} is in a demo family. Move it out first.";

        stage?.Invoke("removing alarms and trigger links");
        db.Incidents.RemoveRange(await db.Incidents.Where(i => FamilyIds.Contains(i.ScopeId)).Include(i => i.Towers)
            .ToListAsync(ct));
        db.FollowEntries.RemoveRange(await db.FollowEntries
            .Where(e => FamilyIds.Contains(e.FamilyId) || TowerIds.Contains(e.SourceDeviceId)).ToListAsync(ct));
        db.FollowLists.RemoveRange(await db.FollowLists.Where(l => FamilyIds.Contains(l.FamilyId)).ToListAsync(ct));
        db.AccessGrants.RemoveRange(await db.AccessGrants
            .Where(g => g.FamilyId != null && FamilyIds.Contains(g.FamilyId.Value)
                || g.AreaId != null && AreaIds.Contains(g.AreaId.Value)).ToListAsync(ct));
        db.ApiClientGrants.RemoveRange(await db.ApiClientGrants
            .Where(g => g.FamilyId != null && FamilyIds.Contains(g.FamilyId.Value)
                || g.AreaId != null && AreaIds.Contains(g.AreaId.Value)).ToListAsync(ct));
        db.AreaFamilies.RemoveRange(await db.AreaFamilies
            .Where(l => FamilyIds.Contains(l.FamilyId) || AreaIds.Contains(l.AreaId)).ToListAsync(ct));
        await db.SaveChangesAsync(ct);

        stage?.Invoke("removing towers");
        db.Devices.RemoveRange(await Towers().ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        stage?.Invoke("removing families and areas");
        db.Areas.RemoveRange(await db.Areas.Where(a => AreaIds.Contains(a.Id)).ToListAsync(ct));
        db.Families.RemoveRange(await db.Families.Where(f => FamilyIds.Contains(f.Id)).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        return null;
    }, ct);

    private Task WriteAsync(Func<Task> work, CancellationToken ct) =>
        WriteAsync(async () => { await work(); return true; }, ct);

    /// <summary>All of one change or none of it.</summary>
    private async Task<T> WriteAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        await Writing.WaitAsync(ct);
        try
        {
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                var result = await work();
                await transaction.CommitAsync(ct);
                db.ChangeTracker.Clear();
                return result;
            });
        }
        finally
        {
            Writing.Release();
        }
    }
}
