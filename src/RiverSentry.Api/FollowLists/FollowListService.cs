using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Remote;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Follow;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.FollowLists;

public sealed record FollowOutcome(string? Error = null, bool Stale = false, bool Missing = false);

/// <summary>
/// A family's follow list as people use it: what it should be, what each of its towers says it holds, and the
/// decision a person takes when the two differ. Nothing followed is ever dropped without somebody saying so.
/// </summary>
public sealed partial class FollowListService(RiverSentryDbContext db, RemoteSigner signer, RemoteCommandService commands)
{
    public async Task<FollowDirectoryDto> DirectoryAsync(bool withDemo, CancellationToken ct)
    {
        var areas = (await db.AreaFamilies.AsNoTracking().Where(a => a.Area.IsActive)
            .Select(a => new { a.FamilyId, a.Area.Name }).ToListAsync(ct)).ToLookup(a => a.FamilyId, a => a.Name);
        var towers = (await FollowRules.CandidatesAsync(db, ct))
            // Registered towers only: one with no key was never able to be followed.
            .Where(c => c.Node is not null && (c.Key is not null || c.Device.RegisteredAt is not null))
            // Phones keep this list for use on site, where a demo tower has no business.
            .Where(c => withDemo || !DemoData.IsDemo(c.Device.Id))
            .OrderBy(c => c.Device.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => new FollowDirectoryTowerDto(
                c.Device.Id, c.Node!.Value, PermanentId(c.Device), c.Device.Name, Label(c.Device),
                c.Key is null ? null : FollowRules.Key(c.Key.PublicKey),
                c.Key is null ? null : FollowRules.Hex(c.Key.KeyId),
                c.Device.FamilyId, c.Device.Family?.Name,
                c.Device.FamilyId is { } f ? areas[f].Order().ToList() : [],
                c.Device.Latitude, c.Device.Longitude,
                // Whether it is in the follower's own family depends on who is asking.
                FollowRules.Unfollowable(c, Guid.Empty), FollowRules.Warning(c), Model: FollowRules.Model(c.Device.ProductType)))
            .ToList();
        var triggers = (await TriggersAsync(_ => true, ct)).Towers.ToDictionary(t => t.TowerId);
        return new FollowDirectoryDto(DateTime.UtcNow, towers.Select(t => triggers.TryGetValue(t.TowerId, out var x)
            ? t with { SetsOff = x.Followers.Select(f => f.FamilyName).ToList(), LastSetOffAt = x.LastSetOffAt }
            : t with { SetsOff = [] }).ToList());
    }

    private static string PermanentId(Device d) =>
        "RS_" + d.MacAddress[^Math.Min(10, d.MacAddress.Length)..].ToUpperInvariant();

    /// <summary>A follower's alarm shows it, and followers are strangers: never a private tower's name.</summary>
    private static string Label(Device d) =>
        FollowWire.CleanLabel(d.IsPubliclyVisible ? d.Name : PermanentId(d));

    public async Task<FollowListViewDto?> ViewAsync(
        Guid familyId, bool mayEdit, bool needsSecondStep, CancellationToken ct)
    {
        var family = await db.Families.AsNoTracking().FirstOrDefaultAsync(f => f.Id == familyId, ct);
        if (family is null) return null;

        var list = await db.FollowLists.AsNoTracking().FirstOrDefaultAsync(l => l.FamilyId == familyId, ct);
        var master = await db.FollowEntries.AsNoTracking().Where(e => e.FamilyId == familyId).ToListAsync(ct);
        var candidates = await FollowRules.CandidatesAsync(db, ct);
        var byId = candidates.ToDictionary(c => c.Device.Id);
        var members = Members(candidates, familyId);
        var ids = members.Select(m => m.Device.Id).ToList();
        var states = await db.FollowTowerStates.AsNoTracking().Where(s => ids.Contains(s.DeviceId))
            .ToDictionaryAsync(s => s.DeviceId, ct);
        var people = states.Values.Select(s => s.FieldByUserId).Append(list?.UpdatedByUserId)
            .Where(id => id is not null).Select(id => id!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName ?? u.Email, ct);

        var followed = master.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).Select(e =>
        {
            var tower = byId.GetValueOrDefault(e.SourceDeviceId);
            var problem = FollowRules.Problem(e, tower, familyId);
            var status = problem is not null ? "attention"
                : DemoData.IsDemo(familyId) ? "confirmed"
                : e.NoAnswerAt is { } n && (e.PathConfirmedAt is not { } c || n > c) ? "noAnswer"
                : e.PathConfirmedAt is not null ? "confirmed" : "notConfirmed";
            return new FollowedTowerDto(e.SourceDeviceId, e.Node, tower?.Device.Name ?? e.Name,
                tower?.Device.Family?.Name, status, problem,
                tower is null ? null : FollowRules.Warning(tower), Utc(DemoData.IsDemo(familyId) ? e.PathConfirmedAt ?? e.AddedAt : e.PathConfirmedAt),
                e.PathConfirmedByDeviceId is { } by ? byId.GetValueOrDefault(by)?.Device.Name : null,
                Utc(e.NoAnswerAt), ReportedState.AsUtc(e.AddedAt), FollowRules.Model(tower?.Device.ProductType));
        }).ToList();

        var digest = FollowRules.Digest(master);
        var towers = members.OrderBy(m => m.Device.Name, StringComparer.OrdinalIgnoreCase).Select(m =>
        {
            if (DemoData.IsDemo(familyId))
                return new FollowerTowerDto(m.Device.Id, m.Device.Name, "applied",
                    "Demo: counted as received at once. Real towers must report that they hold the list.",
                    Utc(list?.UpdatedAt), null, null, null, true,
                    master.Select(e => new FollowSiteEntryDto(e.Node, FollowRules.Hex(e.KeyId), e.SourceDeviceId, e.Name))
                        .ToList(),
                    FollowRules.Model(m.Device.ProductType));

            var state = states.GetValueOrDefault(m.Device.Id);
            var (word, text) = StateOf(list, master, digest, m, state);
            var claimed = state is not null && FollowRules.Claimed(state);
            var holds = state is null || !claimed && state.ReportedAt is null ? null
                : FollowRules.Read(claimed ? state.FieldEntriesJson : state.EntriesJson)
                    .Select(h => Named(h, candidates)).ToList();
            return new FollowerTowerDto(m.Device.Id, m.Device.Name, word, text, Utc(state?.ReportedAt),
                word == "onPhone" ? Utc(state?.CarriedAt) : null, claimed ? Utc(state!.FieldChangedAt) : null,
                claimed && state!.FieldByUserId is { } u ? names.GetValueOrDefault(u) : null, !claimed, holds,
                FollowRules.Model(m.Device.ProductType));
        }).ToList();

        return new FollowListViewDto(familyId, family.Name, list?.ListVersion ?? 0, Utc(list?.UpdatedAt),
            list is null ? null : names.GetValueOrDefault(list.UpdatedByUserId), mayEdit, needsSecondStep,
            DemoData.IsDemo(familyId) ? null : signer.Unavailable
            ?? ((await commands.FreezeAsync(ct)).Frozen ? "All signing is stopped by an administrator." : null),
            Overall(list, towers), Stamp(list, members, states), followed, towers);
    }

    private static DateTime? Utc(DateTime? at) => at is { } t ? ReportedState.AsUtc(t) : null;

    /// <summary>The towers of a family that run software and so can follow anything.</summary>
    private static List<FollowCandidate> Members(List<FollowCandidate> candidates, Guid family) =>
        candidates.Where(c => c.Device.FamilyId == family && c.Device.ProductType?.ReportsState != false
            // Its software does not exist yet: there is nothing to send a list to.
            && c.Device.ProductType?.Code != DemoData.RiverGuardType).ToList();

    private static FollowSiteEntryDto Named(HeldEntry held, List<FollowCandidate> candidates)
    {
        var tower = Match(held, candidates);
        return new FollowSiteEntryDto(held.Node, held.KeyId, tower?.Device.Id, tower?.Device.Name);
    }

    private static FollowCandidate? Match(HeldEntry held, List<FollowCandidate> candidates) =>
        candidates.FirstOrDefault(c => c.Node == held.Node && c.Key is not null
            && FollowRules.Hex(c.Key.KeyId) == held.KeyId);

    private static (string Word, string Text) StateOf(
        FollowList? list, List<FollowEntry> master, byte[] digest, FollowCandidate tower, FollowTowerState? state)
    {
        if (tower.Key is null)
            return ("notRegistered", "Not registered, so the platform cannot send it a list or check its word.");

        var claimed = state is not null && FollowRules.Claimed(state);
        var reported = state?.ReportedAt is not null && state.KeyId.AsSpan().SequenceEqual(tower.Key.KeyId);
        var same = claimed
            ? FollowRules.SameTowers(FollowRules.Read(state!.FieldEntriesJson), master)
            : reported && state!.Digest.AsSpan().SequenceEqual(digest);

        if (list is null)
        {
            var holds = claimed ? FollowRules.Read(state!.FieldEntriesJson).Count : reported ? state!.Count : 0;
            return holds > 0
                ? ("decide", "Set on site. The platform has no list for this family yet.")
                : ("noList", "The platform has no list for this family.");
        }

        if (same)
            return claimed
                ? ("waiting", "A phone says it holds this list. Waiting for the tower's own signed report.")
                : ("applied", "Applied: the tower's signed report matches.");

        var approved = state?.ReplaceDigest is not null;
        if (claimed && !approved)
            return ("decide", "Changed on site, as a technician's phone reports. It differs from the platform.");
        if (!claimed && reported && state!.Origin == (byte)FollowOrigin.Site
            && !(state.ReplaceDigest?.AsSpan().SequenceEqual(state.Digest) ?? false))
            return ("decide", "Changed on site. It differs from the platform.");

        if (reported && !claimed && Refusal((FollowResult)state!.Result) is { } why) return ("refused", why);
        return state is not null && state.CarriedVersion == list.ListVersion && state.CarriedAt is not null
            ? ("onPhone", state.HandedAt is null
                ? "On a phone, to be taken to the tower." : "A phone gave it to the tower. Not confirmed.")
            : ("waiting", "Waiting for the tower to report that it holds this list.");
    }

    private static string? Refusal(FollowResult result) => result switch
    {
        FollowResult.BadContent => "The tower refused the list: its content did not check out.",
        FollowResult.CannotSave => "The tower could not save the list.",
        FollowResult.Full => "The list is too long for this tower.",
        FollowResult.Refused => "The tower refused the list.",
        _ => null
    };

    private static string Overall(FollowList? list, IReadOnlyList<FollowerTowerDto> towers)
    {
        if (towers.Any(t => t.State == "decide")) return "decide";
        if (list is null) return "noList";
        var sent = towers.Where(t => t.State != "notRegistered").ToList();
        if (sent.Count > 0 && sent.Count == towers.Count && sent.All(t => t.State == "applied")) return "applied";
        return sent.Any(t => t.State == "onPhone") ? "onPhone" : "waiting";
    }

    private static string Stamp(
        FollowList? list, List<FollowCandidate> members, Dictionary<Guid, FollowTowerState> states)
    {
        var text = new StringBuilder().Append(list?.ListVersion ?? 0);
        foreach (var member in members.OrderBy(m => m.Device.Id))
        {
            if (!states.TryGetValue(member.Device.Id, out var s)) continue;
            text.Append('|').Append(member.Device.Id).Append(':').Append(
                FollowRules.Claimed(s) ? s.FieldEntriesJson : s.EntriesJson + FollowRules.Hex(s.Digest));
        }

        return FollowRules.Hex(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))[..16]);
    }

    public async Task<FollowOutcome> SaveAsync(
        Guid userId, Guid familyId, FollowListSaveDto request, CancellationToken ct)
    {
        if (!await db.Families.AnyAsync(f => f.Id == familyId, ct)) return new(Missing: true);
        var list = await db.FollowLists.FirstOrDefaultAsync(l => l.FamilyId == familyId, ct);
        if ((list?.ListVersion ?? 0) != request.ExpectedVersion)
            return new("The list was changed while you were looking at it. Read it again.", Stale: true);

        var ids = (request.TowerIds ?? []).Distinct().ToList();
        if (ids.Count > FollowWire.MaxTowers) return new($"At most {FollowWire.MaxTowers} towers can be followed.");

        var candidates = await FollowRules.CandidatesAsync(db, ct);
        var master = await db.FollowEntries.Where(e => e.FamilyId == familyId).ToListAsync(ct);
        var chosen = new List<FollowCandidate>();
        foreach (var id in ids)
        {
            var tower = candidates.FirstOrDefault(c => c.Device.Id == id);
            // One already followed stays listed even when it has stopped qualifying: only removing it removes it.
            if (tower is null || FollowRules.Unfollowable(tower, familyId) is not null)
            {
                if (master.Any(m => m.SourceDeviceId == id)) continue;
                return new(tower is null
                    ? "One of the chosen towers no longer exists."
                    : $"{tower.Device.Name}: {FollowRules.Unfollowable(tower, familyId)}");
            }

            chosen.Add(tower);
        }

        db.FollowEntries.RemoveRange(master.Where(m => !ids.Contains(m.SourceDeviceId)));
        foreach (var tower in chosen) Put(familyId, userId, tower, master);
        await RaiseAsync(familyId, userId, list, candidates, clearApprovals: true, ct);
        return await CommitAsync(ct);
    }

    private void Put(Guid familyId, Guid userId, FollowCandidate tower, List<FollowEntry> master)
    {
        var entry = master.FirstOrDefault(m => m.SourceDeviceId == tower.Device.Id);
        if (entry is null)
        {
            entry = new FollowEntry
            {
                Id = Guid.CreateVersion7(), FamilyId = familyId, SourceDeviceId = tower.Device.Id,
                AddedAt = DateTime.UtcNow, AddedByUserId = userId
            };
            db.FollowEntries.Add(entry);
        }
        else if (!entry.PublicKey.AsSpan().SequenceEqual(tower.Key!.PublicKey) || entry.Node != tower.Node)
        {
            // A new key is a new tower to hear: what was measured was the old one.
            (entry.PathConfirmedAt, entry.PathConfirmedByDeviceId, entry.NoAnswerAt) = (null, null, null);
        }

        (entry.Node, entry.PublicKey, entry.KeyId) = (tower.Node!.Value, tower.Key!.PublicKey, tower.Key.KeyId);
        (entry.Name, entry.Label) = (tower.Device.Name, Label(tower.Device));
    }

    private async Task RaiseAsync(
        Guid familyId, Guid userId, FollowList? list, List<FollowCandidate> candidates, bool clearApprovals,
        CancellationToken ct)
    {
        var ids = Members(candidates, familyId).Select(m => m.Device.Id).ToList();
        var states = await db.FollowTowerStates.Where(s => ids.Contains(s.DeviceId)).ToListAsync(ct);
        if (list is null) db.FollowLists.Add(list = new FollowList { FamilyId = familyId });
        // Never at or below a version a tower has already accepted: it would refuse the list.
        list.ListVersion = Math.Max(list.ListVersion, states.Select(s => s.AcceptedVersion).DefaultIfEmpty().Max()) + 1;
        (list.UpdatedAt, list.UpdatedByUserId) = (DateTime.UtcNow, userId);
        if (clearApprovals)
            foreach (var state in states) state.ReplaceDigest = null;
    }

    /// <summary>The decision when towers hold something other than the platform's list.</summary>
    public async Task<FollowOutcome> ResolveAsync(
        Guid userId, Guid familyId, FollowResolveDto request, CancellationToken ct)
    {
        var candidates = await FollowRules.CandidatesAsync(db, ct);
        var members = Members(candidates, familyId);
        var ids = members.Select(m => m.Device.Id).ToList();
        var states = await db.FollowTowerStates.Where(s => ids.Contains(s.DeviceId)).ToDictionaryAsync(s => s.DeviceId, ct);
        var list = await db.FollowLists.FirstOrDefaultAsync(l => l.FamilyId == familyId, ct);
        if (Stamp(list, members, states) != request.Stamp)
            return new("A tower has reported since you looked. Read it again before deciding.", Stale: true);

        var master = await db.FollowEntries.Where(e => e.FamilyId == familyId).ToListAsync(ct);
        var holding = new Dictionary<Guid, List<HeldEntry>>();
        foreach (var (id, state) in states)
        {
            var claimed = FollowRules.Claimed(state);
            if (!claimed && state.ReportedAt is null) continue;
            var held = FollowRules.Read(claimed ? state.FieldEntriesJson : state.EntriesJson);
            if (!claimed && held.Count != state.Count)
                return new("A tower's list has not all arrived yet. Try again when it has reported in full.");
            holding[id] = held;
        }

        switch (request.Choice)
        {
            case "platform":
                if (list is null) return new("The platform has no list to send. Choose the towers and save.");
                await RaiseAsync(familyId, userId, list, candidates, clearApprovals: true, ct);
                return Approve(master, holding, states, candidates) ?? await CommitAsync(ct);

            case "tower":
            case "combine":
                List<HeldEntry> take;
                if (request.Choice == "tower")
                {
                    if (request.TowerId is not { } from || !holding.TryGetValue(from, out var theirs))
                        return new("That tower has not said what it holds.");
                    take = theirs;
                }
                else
                {
                    take = holding.Values.SelectMany(h => h).ToList();
                }

                var sources = new Dictionary<Guid, FollowCandidate>();
                foreach (var held in take)
                {
                    var tower = Match(held, candidates);
                    if (tower is null)
                        return new($"A tower follows node {held.Node} (key {held.KeyId}), which is not a registered "
                            + "tower with that key here. The platform cannot keep it, so nothing was changed.");
                    if (tower.Device.FamilyId == familyId)
                        return new($"{tower.Device.Name} is in this family and cannot be on its list.");
                    sources[tower.Device.Id] = tower;
                }

                var keep = request.Choice == "combine"
                    ? master.Select(m => m.SourceDeviceId).Concat(sources.Keys).ToHashSet()
                    : [.. sources.Keys];
                if (keep.Count > FollowWire.MaxTowers)
                    return new($"Together that is more than {FollowWire.MaxTowers} towers.");
                db.FollowEntries.RemoveRange(master.Where(m => !keep.Contains(m.SourceDeviceId)));
                // A followed tower already listed keeps the key the platform has unless the tower showed another.
                foreach (var tower in sources.Values) Put(familyId, userId, tower, master);
                await RaiseAsync(familyId, userId, list, candidates, clearApprovals: true, ct);
                // Combining loses nothing any tower holds, so every one of them may be brought up to it.
                if (request.Choice == "combine") return Approve(master, holding, states, candidates) ?? await CommitAsync(ct);
                return await CommitAsync(ct);

            default:
                return new("Choose what to keep.");
        }
    }

    /// <summary>Lets the platform's list replace exactly what each tower is now known to hold.</summary>
    private static FollowOutcome? Approve(
        List<FollowEntry> master, Dictionary<Guid, List<HeldEntry>> holding,
        Dictionary<Guid, FollowTowerState> states, List<FollowCandidate> candidates)
    {
        foreach (var (id, held) in holding)
        {
            var state = states[id];
            if (!FollowRules.Claimed(state))
            {
                state.ReplaceDigest = state.Digest;
                continue;
            }

            var towers = held.Select(h => Match(h, candidates)).ToList();
            // A phone's account naming a tower the platform does not know cannot be turned into what the
            // tower would check. Its own signed report is waited for instead.
            if (towers.Any(t => t is null)) continue;
            state.ReplaceDigest = FollowWire.Digest(towers.Select(t =>
                new FollowedTower((uint)t!.Node!.Value, t.Key!.PublicKey, "")));
        }

        return null;
    }

    /// <summary>A phone's account of a change made on site. It changes nothing on the platform's list.</summary>
    public async Task<FollowOutcome> FieldReportAsync(Guid userId, FollowFieldReportDto report, CancellationToken ct)
    {
        var towers = (await FollowRules.CandidatesAsync(db, ct)).Where(c => c.Node == report.FollowerNode).ToList();
        if (towers.Count != 1) return new(Missing: true);
        var entries = report.Entries ?? [];
        if (entries.Count > FollowWire.MaxTowers
            || entries.Any(e => e.Node is <= 0 or > uint.MaxValue || e.KeyId is not { Length: 16 }
                || !e.KeyId.All(char.IsAsciiHexDigit)))
            return new("Each entry is a node number and a 16 character key id.");

        var id = towers[0].Device.Id;
        var state = await db.FollowTowerStates.FirstOrDefaultAsync(s => s.DeviceId == id, ct);
        if (state is null) db.FollowTowerStates.Add(state = new FollowTowerState { DeviceId = id });
        var at = ReportedState.AsUtc(report.ChangedAt);
        if (at > DateTime.UtcNow) at = DateTime.UtcNow;
        // A phone that was offline may report late: an older account never replaces a newer one.
        if (state.FieldChangedAt is { } had && ReportedState.AsUtc(had) > at) return new();
        (state.FieldEntriesJson, state.FieldChangedAt, state.FieldByUserId, state.ReplaceDigest) = (
            FollowRules.Write(entries.Select(e => new HeldEntry(e.Node, e.KeyId.ToLowerInvariant()))), at, userId, null);
        return await CommitAsync(ct);
    }

    private async Task<FollowOutcome> CommitAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return new FollowOutcome();
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return new("Something changed at the same moment. Read it again.", Stale: true);
        }
    }
}
