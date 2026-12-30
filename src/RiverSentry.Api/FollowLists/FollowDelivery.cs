using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Remote;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Follow;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Remote;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.FollowLists;

/// <summary>
/// Takes towers' signed accounts of the lists they hold, and gives them the platform's, over the routes remote
/// commands use: the tower's own poll (with forwarding to its family) and a technician's phone. A tower is sent
/// a list over the internet only after it has reported, so older firmware is never sent anything.
/// </summary>
public sealed class FollowDelivery(
    RiverSentryDbContext db, RemoteSigner signer, RemoteCommandService commands, ILogger<FollowDelivery> logger)
{
    public const int MaxReportItems = 64;
    private static readonly TimeSpan PollsItself = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan MaxReportAge = TimeSpan.FromDays(365);

    public sealed record Taken(int Accepted, int Unverified, bool Changed);

    /// <summary>Counts signed reports. Each comes with how old the carrier says it is.</summary>
    public async Task<Taken> TakeAsync(IReadOnlyList<(byte[] Frame, TimeSpan Age)> frames, CancellationToken ct)
    {
        var reports = frames.Select(f => (Report: FollowWire.ParseReport(f.Frame), f.Age))
            .Where(f => f.Report is not null).ToList();
        if (reports.Count == 0) return new Taken(0, 0, false);

        var all = await FollowRules.CandidatesAsync(db, ct);
        var byNode = all.Where(c => c.Node is not null && c.Key is not null).ToLookup(c => (uint)c.Node!.Value);
        int accepted = 0, unverified = 0;
        var changed = false;

        foreach (var (parsed, age) in reports)
        {
            var report = parsed!;
            var tower = byNode[report.Node].FirstOrDefault(c =>
                c.Key!.KeyId.AsSpan().SequenceEqual(report.KeyId) && TowerSigning.Verify(c.Key.PublicKey,
                    TowerSigning.Preimage(SignedMessage.FollowReport, report.KeyId, report.Node, 0, report.Body),
                    report.Signature));
            if (tower is null)
            {
                unverified++;
                continue;
            }

            accepted++;
            var clamped = age < TimeSpan.Zero ? TimeSpan.Zero : age > MaxReportAge ? MaxReportAge : age;
            changed |= await ApplyAsync(tower, report, DateTime.UtcNow - clamped, ct);
        }

        return new Taken(accepted, unverified, changed);
    }

    private async Task<FollowTowerState> StateAsync(Guid device, CancellationToken ct)
    {
        var state = db.FollowTowerStates.Local.FirstOrDefault(s => s.DeviceId == device)
            ?? await db.FollowTowerStates.FirstOrDefaultAsync(s => s.DeviceId == device, ct);
        if (state is null) db.FollowTowerStates.Add(state = new FollowTowerState { DeviceId = device });
        return state;
    }

    private async Task<bool> ApplyAsync(FollowCandidate tower, FollowReport r, DateTime seen, CancellationToken ct)
    {
        var state = await StateAsync(tower.Device.Id, ct);
        var sameKey = state.ReportedAt is not null && state.KeyId.AsSpan().SequenceEqual(r.KeyId);
        // An older report, delayed or replayed, never moves the tower's account back.
        if (sameKey && (r.Boot < state.Boot || r.Boot == state.Boot && r.Uptime < state.Uptime)) return false;

        var sameList = sameKey && state.Digest.AsSpan().SequenceEqual(r.Digest);
        var before = (state.Origin, state.Result, Digest: FollowRules.Hex(state.Digest), state.EntriesJson,
            state.StagingNext, state.AcceptedVersion);
        var held = sameList ? FollowRules.Read(state.EntriesJson) : [];
        foreach (var entry in r.Entries)
        {
            var keyId = FollowRules.Hex(entry.KeyId);
            held.RemoveAll(h => h.Node == entry.Node);
            held.Add(new HeldEntry(entry.Node, keyId, entry.Flags));
        }

        (state.KeyId, state.Boot, state.Uptime, state.ReportedAt) = (r.KeyId, r.Boot, r.Uptime, seen);
        (state.Origin, state.Result, state.AcceptedVersion) = ((byte)r.Origin, (byte)r.Result, r.AcceptedVersion);
        (state.Digest, state.Count, state.EntriesJson) = (r.Digest, r.Count, FollowRules.Write(held));
        (state.StagingVersion, state.StagingNext) = (r.StagingVersion, r.StagingNext);

        var changed = before != (state.Origin, state.Result, FollowRules.Hex(state.Digest), state.EntriesJson,
            state.StagingNext, state.AcceptedVersion);

        if (tower.Device.FamilyId is { } family)
        {
            var list = await db.FollowLists.FirstOrDefaultAsync(l => l.FamilyId == family, ct);
            var master = await db.FollowEntries.Where(e => e.FamilyId == family).ToListAsync(ct);
            if (list is not null)
            {
                var digest = FollowRules.Digest(master);
                if (digest.AsSpan().SequenceEqual(r.Digest)) state.ReplaceDigest = null;
                // A tower that has accepted a later version than the platform knows would refuse every list.
                else if (r.Origin != FollowOrigin.Site && r.AcceptedVersion >= list.ListVersion)
                    list.ListVersion = r.AcceptedVersion + 1;
            }

            changed |= Paths(master, r, seen, tower.Device.Id);
        }

        return changed;
    }

    /// <summary>A path is confirmed only by a follower's signed word that it checked the source's signature.</summary>
    private static bool Paths(List<FollowEntry> master, FollowReport r, DateTime seen, Guid by)
    {
        var changed = false;
        foreach (var said in r.Entries)
        {
            var entry = master.FirstOrDefault(m => m.Node == said.Node && m.KeyId.AsSpan().SequenceEqual(said.KeyId));
            if (entry is null) continue;
            var at = seen - TimeSpan.FromSeconds(said.AgeSeconds);
            // The same measurement arrives again with each report: only a clearly newer one is written.
            static bool Newer(DateTime? was, DateTime at) => was is not { } w || at - w > TimeSpan.FromMinutes(1);
            if (said.Flags.HasFlag(FollowPathFlags.Heard) && Newer(entry.PathConfirmedAt, at))
            {
                (entry.PathConfirmedAt, entry.PathConfirmedByDeviceId) = (at, by);
                changed = true;
            }
            else if (said.Flags == FollowPathFlags.NoAnswer && Newer(entry.NoAnswerAt, at))
            {
                entry.NoAnswerAt = at;
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>
    /// The frames that would bring this tower up to the platform's list; null when nothing is to be sent. A list
    /// changed on site is never replaced until a person has said so.
    /// </summary>
    private sealed record Delivery(long Version, byte[] Header, IReadOnlyList<byte[]> Entries);

    private Delivery? Build(FollowList list, IReadOnlyList<FollowEntry> master, FollowCandidate tower,
        FollowTowerState? state)
    {
        if (signer.Certificate is not { } own || tower.Key is null || tower.Node is not { } node
            || tower.Device.ProductType?.ReportsState == false)
            return null;

        var towers = master.OrderBy(m => m.Node).Select(FollowRules.Wire).ToList();
        var wanted = FollowWire.Digest(towers);
        var reported = state?.ReportedAt is not null && state.KeyId.AsSpan().SequenceEqual(tower.Key.KeyId);
        var current = reported ? state!.Digest : FollowWire.Digest([]);
        if (reported && current.AsSpan().SequenceEqual(wanted)) return null;

        var approved = state?.ReplaceDigest;
        var onSite = reported && state!.Origin == (byte)FollowOrigin.Site;
        if (state is not null && FollowRules.Claimed(state))
        {
            // Changed since the tower last signed anything: wait for its own account unless a person has
            // decided about exactly what the phone described.
            if (approved is null) return null;
            (current, onSite) = (approved, true);
        }
        else if (onSite && !(approved?.AsSpan().SequenceEqual(current) ?? false)) return null;

        var header = FollowWire.HeaderBody(own.Serial, (uint)node, tower.Key.KeyId, checked((uint)list.ListVersion),
            onSite ? FollowWire.ReplaceSiteChange : (byte)0, current, towers);
        var entries = towers.Select((t, i) =>
            FollowWire.EntryFrame((uint)node, (uint)list.ListVersion, i, t)).ToList();
        return new Delivery(list.ListVersion,
            FollowWire.HeaderFrame(header, signer.Sign(FollowWire.HeaderPreimage(header))), entries);
    }

    /// <summary>
    /// One tower's poll: its reports and those it carried are counted, and what fits in
    /// <paramref name="room"/> bytes of records for it and its family is returned.
    /// </summary>
    public async Task<(byte[] Reply, Taken Taken)> PollAsync(
        Device gateway, IReadOnlyList<byte[]> frames, int room, CancellationToken ct)
    {
        var taken = await TakeAsync(frames.Select(f => (f, TimeSpan.Zero)).ToList(), ct);
        if (!await SaveAsync(ct)) return ([], taken with { Changed = false });

        if (gateway.FamilyId is not { } family || signer.Certificate is not { } own
            || await db.FollowLists.AsNoTracking().FirstOrDefaultAsync(l => l.FamilyId == family, ct) is not { } list
            || (await commands.FreezeAsync(ct)).Frozen)
            return ([], taken);

        var silentSince = DateTime.UtcNow - PollsItself;
        var targets = await db.Devices.Where(d => d.Id == gateway.Id
                || d.FamilyId == family
                    && !db.RemoteTowerStates.Any(s => s.DeviceId == d.Id && s.PolledAt > silentSince))
            .Select(d => d.Id).ToListAsync(ct);
        var states = await db.FollowTowerStates.AsNoTracking().Where(s => targets.Contains(s.DeviceId))
            .ToDictionaryAsync(s => s.DeviceId, ct);
        var master = await db.FollowEntries.AsNoTracking().Where(e => e.FamilyId == family).ToListAsync(ct);
        var serial = (await db.RemoteTowerStates.AsNoTracking()
            .Where(s => targets.Contains(s.DeviceId)).ToDictionaryAsync(s => s.DeviceId, s => s.CommandSerial, ct));

        var records = new List<byte[]>();
        var certificate = false;
        bool Add(params byte[][] add)
        {
            var size = add.Sum(a => a.Length + 2);
            if (size > room) return false;
            room -= size;
            records.AddRange(add);
            return true;
        }

        foreach (var tower in (await FollowRules.CandidatesAsync(db, ct, targets))
                     .OrderBy(t => t.Device.Id == gateway.Id ? 0 : 1))
        {
            // Over the internet only to a tower that has shown it understands lists.
            if (states.GetValueOrDefault(tower.Device.Id) is not { ReportedAt: not null } state) continue;
            if (Build(list, master, tower, state) is not { } delivery) continue;

            if (!certificate && serial.GetValueOrDefault(tower.Device.Id) != own.Serial)
            {
                if (!Add(own.Frame, delivery.Header)) break;
                certificate = true;
            }
            else if (!Add(delivery.Header)) break;

            var from = state.StagingVersion == delivery.Version && state.StagingNext < delivery.Entries.Count
                ? state.StagingNext : 0;
            foreach (var entry in delivery.Entries.Skip(from))
                if (!Add(entry)) break;
        }

        return (RemoteWire.EncodeRecords(records), taken);
    }

    /// <summary>Signs what the caller's phone may take to towers, and records that it has it.</summary>
    public async Task<FollowCarryDto?> CollectAsync(
        Func<Guid, bool> carries, CancellationToken ct)
    {
        if (signer.Certificate is not { } own) return new FollowCarryDto(signer.Unavailable, []);
        if ((await commands.FreezeAsync(ct)).Frozen)
            return new FollowCarryDto("All signing is stopped by an administrator.", []);

        var lists = await db.FollowLists.AsNoTracking().ToDictionaryAsync(l => l.FamilyId, ct);
        var entries = (await db.FollowEntries.AsNoTracking().ToListAsync(ct)).ToLookup(e => e.FamilyId);
        var states = await db.FollowTowerStates.ToDictionaryAsync(s => s.DeviceId, ct);
        var candidates = await FollowRules.CandidatesAsync(db, ct);
        var members = candidates.Where(c => c.Node is not null && c.Device.FamilyId is not null)
            .ToLookup(c => c.Device.FamilyId!.Value, c => c.Node!.Value);

        var carried = new List<FollowCarryListDto>();
        foreach (var tower in candidates.OrderBy(c => c.Device.Name, StringComparer.Ordinal))
        {
            if (carried.Count == MaxReportItems) break;
            if (tower.Device.FamilyId is not { } family || !lists.TryGetValue(family, out var list)
                || !carries(tower.Device.Id))
                continue;
            var state = states.GetValueOrDefault(tower.Device.Id);
            if (Build(list, entries[family].ToList(), tower, state) is not { } delivery) continue;

            if (state is null)
                db.FollowTowerStates.Add(state = new FollowTowerState { DeviceId = tower.Device.Id });
            if (state.CarriedVersion != delivery.Version)
                (state.CarriedVersion, state.CarriedAt, state.HandedAt) = (delivery.Version, DateTime.UtcNow, null);

            var node = tower.Node!.Value;
            carried.Add(new FollowCarryListDto(tower.Device.Id, tower.Device.Name, node, delivery.Version,
                new[] { own.Frame, delivery.Header }.Concat(delivery.Entries).Select(Convert.ToHexStringLower).ToList(),
                [node, .. members[family].Where(n => n != node)]));
        }

        return await SaveAsync(ct) ? new FollowCarryDto(null, carried) : null;
    }

    /// <summary>A phone's word that it gave towers their lists. Only their signed reports say they applied.</summary>
    public async Task HandedAsync(
        Func<Guid, bool> carries, IReadOnlyList<FollowHandedDto> handed, CancellationToken ct)
    {
        if (handed.Count == 0) return;
        var candidates = await FollowRules.CandidatesAsync(db, ct);
        foreach (var item in handed)
        foreach (var tower in candidates.Where(c => c.Node == item.Node && carries(c.Device.Id)))
        {
            var state = await StateAsync(tower.Device.Id, ct);
            if (state.CarriedVersion == item.ListVersion) state.HandedAt ??= DateTime.UtcNow;
        }
    }

    public async Task<bool> SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex)
        {
            logger.LogInformation(ex, "Follow-list news collided with another request; it will be repeated.");
            db.ChangeTracker.Clear();
            return false;
        }
    }
}
