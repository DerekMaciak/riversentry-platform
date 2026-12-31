using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Infrastructure.Ingest;

namespace RiverSentry.Api.FollowLists;

public sealed partial class FollowListService
{
    /// <summary>
    /// Every tower some other family follows: by the platform's list, or by what a tower says it holds. A tower
    /// is never left out because the two differ.
    /// </summary>
    public async Task<TriggersDto> TriggersAsync(Func<Guid?, bool> maySee, CancellationToken ct)
    {
        var master = await db.FollowEntries.AsNoTracking().ToListAsync(ct);
        var states = await db.FollowTowerStates.AsNoTracking().ToListAsync(ct);
        // Tower pages ask this often: where nothing is followed, nothing more is read.
        if (master.Count == 0 && states.Count == 0) return new TriggersDto(DateTime.UtcNow, []);
        var candidates = await FollowRules.CandidatesAsync(db, ct);
        var byId = candidates.ToDictionary(c => c.Device.Id);

        // (followed tower, following family) and whether only a tower on site says so.
        var roles = new Dictionary<(Guid Tower, Guid Family), bool>();
        var problems = new Dictionary<Guid, string>();
        foreach (var entry in master)
        {
            if (!byId.TryGetValue(entry.SourceDeviceId, out var source)) continue;
            roles[(source.Device.Id, entry.FamilyId)] = false;
            if (FollowRules.Problem(entry, source, entry.FamilyId) is { } problem) problems[source.Device.Id] = problem;
        }

        foreach (var state in states)
        {
            if (!byId.TryGetValue(state.DeviceId, out var follower) || follower.Device.FamilyId is not { } family)
                continue;
            var json = FollowRules.Claimed(state) ? state.FieldEntriesJson
                : state.ReportedAt is not null ? state.EntriesJson : null;
            if (json is null) continue;
            foreach (var held in FollowRules.Read(json))
                if (Match(held, candidates) is { } source && source.Device.FamilyId != family)
                    roles.TryAdd((source.Device.Id, family), true);
        }

        var sources = roles.Keys.Select(k => k.Tower).Distinct()
            .Where(id => maySee(byId[id].Device.FamilyId)).ToList();
        if (sources.Count == 0) return new TriggersDto(DateTime.UtcNow, []);

        var familyIds = roles.Keys.Where(k => sources.Contains(k.Tower)).Select(k => k.Family).Distinct().ToList();
        var families = await db.Families.AsNoTracking().Where(f => familyIds.Contains(f.Id))
            .ToDictionaryAsync(f => f.Id, f => f.Name, ct);
        var nodes = sources.Select(id => (long)byId[id].Node!.Value).ToList();
        var incidents = await db.Incidents.AsNoTracking().Include(i => i.Towers)
            .Where(i => familyIds.Contains(i.ScopeId) && nodes.Contains(i.OriginNode)).ToListAsync(ct);
        var setOff = incidents
            .Where(i => i.Towers.Any(t => !TowerIngestService.IsDrill(t.AlarmKind, t.Reality)))
            .GroupBy(i => (i.ScopeId, i.OriginNode))
            .ToDictionary(g => g.Key, g => ReportedState.AsUtc(g.Max(i => i.StartedAt)));
        var latest = await ReportTrust.LatestAsync(db, sources, ct);
        var lists = await db.FollowLists.AsNoTracking().Where(l => familyIds.Contains(l.FamilyId))
            .ToDictionaryAsync(l => l.FamilyId, ct);
        var inForce = familyIds.ToDictionary(family => family, family =>
        {
            var list = lists.GetValueOrDefault(family);
            var entries = master.Where(e => e.FamilyId == family).ToList();
            var digest = FollowRules.Digest(entries);
            var members = Members(candidates, family);
            // The demo counts a saved list as held at once.
            if (DemoData.IsDemo(family)) return list is not null;
            return list is not null && members.Count > 0 && members.All(m =>
                StateOf(list, entries, digest, m, states.FirstOrDefault(s => s.DeviceId == m.Device.Id)).Word
                    == "applied");
        });
        string PathOf(Guid tower, Guid family)
        {
            var entry = master.FirstOrDefault(e => e.SourceDeviceId == tower && e.FamilyId == family);
            if (entry is null) return "onSite";
            return FollowRules.Problem(entry, byId[tower], family) is not null ? "attention"
                : DemoData.IsDemo(family) ? "confirmed"
                : entry.NoAnswerAt is { } n && (entry.PathConfirmedAt is not { } c || n > c) ? "noAnswer"
                : entry.PathConfirmedAt is not null ? "confirmed" : "notConfirmed";
        }

        var towers = sources.Select(id =>
        {
            var source = byId[id];
            var followers = roles.Where(r => r.Key.Tower == id).Select(r =>
            {
                var located = candidates.Where(c => c.Device.FamilyId == r.Key.Family
                    && (c.Device.Latitude != 0 || c.Device.Longitude != 0)).ToList();
                return new TriggerFollowerDto(r.Key.Family, families.GetValueOrDefault(r.Key.Family) ?? "A family",
                    located.Count == 0 ? null : located.Average(c => c.Device.Latitude),
                    located.Count == 0 ? null : located.Average(c => c.Device.Longitude), r.Value,
                    setOff.TryGetValue((r.Key.Family, (long)source.Node!.Value), out var at) ? at : null,
                    PathOf(id, r.Key.Family), !r.Value && inForce.GetValueOrDefault(r.Key.Family));
            }).OrderBy(f => f.FamilyName, StringComparer.OrdinalIgnoreCase).ToList();

            var concerns = new List<string>();
            if (problems.TryGetValue(id, out var problem)) concerns.Add(problem);
            var report = latest.GetValueOrDefault(id)?.Shown;
            if (report is null) concerns.Add("Nothing has been heard from it.");
            else
            {
                if (!ReportedState.IsFresh(report.MeasuredAt))
                    concerns.Add("Silent: it has not reported recently, so its health is not known.");
                var faults = LiveViews.Checks(report).Where(c => c.Status == "fault").Select(c => c.Label).ToList();
                if (faults.Count > 0) concerns.Add($"Fault: {string.Join(", ", faults)}.");
                if (report.State == (byte)TowerState.Disarmed) concerns.Add("Disarmed: it is not watching for water.");
            }

            return new TriggerTowerDto(id, source.Node!.Value, source.Device.Name, source.Device.FamilyId,
                source.Device.Family?.Name, source.Device.Latitude, source.Device.Longitude, followers,
                followers.Max(f => f.LastSetOffAt), concerns, FollowRules.Model(source.Device.ProductType));
        }).OrderBy(t => t.FamilyName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();

        return new TriggersDto(DateTime.UtcNow, towers);
    }
}
