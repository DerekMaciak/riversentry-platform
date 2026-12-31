using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Interfaces;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Contracts.Remote;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Infrastructure.Ingest;

namespace RiverSentry.Api.Remote;

/// <summary>An outcome the caller can be told: <see cref="Error"/> is null when it was done.</summary>
public sealed record RemoteOutcome<T>(T? Value, string? Error, bool Missing = false)
{
    public static implicit operator RemoteOutcome<T>(T value) => new(value, null);
    public static RemoteOutcome<T> Refused(string why) => new(default, why);
    public static RemoteOutcome<T> NotFound() => new(default, "Not found.", true);
}

/// <summary>What people ask for. Who may ask (and the second sign-in step) is checked by the caller.</summary>
public sealed class RemoteCommandService(
    RiverSentryDbContext db, RemoteSigner signer, RemoteJournal journal, IConfiguration configuration)
{
    public const string TowersPerDaySetting = "RemoteCommands:MaxTowersPerDay";
    public const string FamiliesPerHourSetting = "RemoteCommands:MaxFamiliesPerHour";
    public const string RootKeysSetting = "RemoteCommands:RootPublicKeys";
    public const int SilencesPerDay = 3;

    public static readonly TimeSpan AlarmOffLife = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan DisableLife = TimeSpan.FromHours(24);

    private static readonly string[] ActionNames = ["", "alarmOff", "disable", "permanent", "enable"];

    public static string ActionName(RemoteAction action) => ActionNames[(byte)action];

    private static bool IsOpen(RemoteCommandStatus s) => s is RemoteCommandStatus.Requested or RemoteCommandStatus.Sent;

    /// <summary>Closes what has run out of time. A signed answer that arrives later still counts.</summary>
    public async Task ExpireAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var due = await db.RemoteCommands.Include(c => c.Device)
            .Where(c => (c.Status == RemoteCommandStatus.Requested || c.Status == RemoteCommandStatus.Sent)
                && c.ExpiresAt != null && c.ExpiresAt <= now)
            .ToListAsync(ct);
        if (due.Count == 0) return;

        foreach (var command in due)
        {
            command.Status = RemoteCommandStatus.Expired;
            var words = RemoteJournal.ActionWords((RemoteAction)command.Action, command.Stage);
            await journal.NoteAndTellAsync(command.Device, NotificationKind.RemoteProblem, $"{words} not confirmed",
                command.SentAt is null
                    ? "Not delivered: its time ran out before any tower or phone collected it."
                    : OnPhoneOnly(command)
                        ? "A phone collected it and never reported giving it to a tower. Its time ran out without "
                            + "a signed answer."
                        : "Its time ran out without a signed answer. The tower may still have applied it.",
                ct, command.Id);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear(); // somebody else closed or answered it at the same moment
        }
    }

    public async Task<RemoteFreeze> FreezeAsync(CancellationToken ct) =>
        await db.RemoteFreezes.AsNoTracking().FirstOrDefaultAsync(ct) ?? new RemoteFreeze { Id = 1 };

    public async Task<RemoteOutcome<bool>> SetFreezeAsync(Guid user, bool frozen, string reason, CancellationToken ct)
    {
        if (reason.Trim().Length is < 5 or > 500)
            return RemoteOutcome<bool>.Refused("Give a reason (5 to 500 characters).");
        var row = await db.RemoteFreezes.FirstOrDefaultAsync(ct);
        if (row is null) db.RemoteFreezes.Add(row = new RemoteFreeze { Id = 1 });
        if (row.Frozen == frozen) return true;

        (row.Frozen, row.ByUserId, row.At, row.Reason) = (frozen, user, DateTime.UtcNow, reason.Trim());
        db.AdminNotices.Add(new AdminNotice
        {
            Id = Guid.CreateVersion7(), At = DateTime.UtcNow,
            Kind = frozen ? "remoteFrozen" : "remoteUnfrozen", ByUserId = user, Reason = reason.Trim()
        });
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<RemoteOutcome<RemoteRequestedDto>> RequestAsync(
        Guid user, RemoteRequestDto request, CancellationToken ct)
    {
        static RemoteOutcome<RemoteRequestedDto> No(string why) => RemoteOutcome<RemoteRequestedDto>.Refused(why);

        var action = (RemoteAction)Math.Max(0, Array.IndexOf(ActionNames, request.Action));
        if (action == RemoteAction.None) return No("Choose alarm off, disable, permanent disable or enable.");
        if (request.TowerId is null == request.FamilyId is null) return No("Choose one tower or one family.");
        var reason = request.Reason?.Trim() ?? "";
        if (reason.Length is < 5 or > 500) return No("Give a reason (5 to 500 characters).");
        if (request.ReasonCode is < 0 or > 255) return No("Unknown reason code.");
        if (action == RemoteAction.Disable && request.Hours is not (>= 1 and <= 72))
            return No("Choose 1 to 72 hours.");
        if (signer.Unavailable is not null) return No(signer.Unavailable);

        await ExpireAsync(ct);
        if (action != RemoteAction.Enable && (await FreezeAsync(ct)).Frozen)
            return No("Signing is stopped by an administrator. Only enable can be sent until the owner lifts it.");

        var towers = await db.Devices.Include(d => d.Family)
            .Where(d => request.TowerId != null ? d.Id == request.TowerId : d.FamilyId == request.FamilyId)
            .OrderBy(d => d.Name).ToListAsync(ct);
        if (towers.Count == 0) return RemoteOutcome<RemoteRequestedDto>.NotFound();
        if (towers.Any(t => DemoData.IsDemo(t.Id))) return No("Demo towers take no commands: there is nothing there.");
        var name = request.TowerId is null ? towers[0].Family!.Name : towers[0].Name;
        if (!string.Equals(request.Confirm?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase))
            return No($"Type the {(request.TowerId is null ? "family" : "tower")} name, {name}, to confirm.");

        var ids = towers.Select(t => t.Id).ToList();
        var keys = (await db.TowerIdentityKeys.AsNoTracking()
                .Where(k => ids.Contains(k.DeviceId) && k.Status == IdentityKeyStatus.Active).ToListAsync(ct))
            .ToDictionary(k => k.DeviceId);
        var now = DateTime.UtcNow;
        var since = now - TimeSpan.FromHours(24);
        var parts = action == RemoteAction.AlarmOff
            ? await db.IncidentTowers.AsNoTracking().Include(p => p.Incident)
                .Where(p => ids.Contains(p.DeviceId) && p.IsActive).ToListAsync(ct)
            : [];
        var silences = action == RemoteAction.AlarmOff
            ? await db.RemoteCommands.AsNoTracking()
                .Where(c => ids.Contains(c.DeviceId) && c.Action == (byte)RemoteAction.AlarmOff && !c.Drill
                    && c.RequestedAt > since
                    && c.Status != RemoteCommandStatus.Refused && c.Status != RemoteCommandStatus.Cancelled
                    && !(c.Status == RemoteCommandStatus.Expired && c.SentAt == null))
                .Select(c => c.DeviceId).ToListAsync(ct)
            : [];

        var skipped = new List<RemoteSkippedDto>();
        var targets = new List<(Device Tower, TowerIdentityKey Key, List<IncidentTower> Active)>();
        foreach (var tower in towers)
        {
            var active = parts.Where(p => p.DeviceId == tower.Id)
                .OrderByDescending(p => p.OnReceivedAt).Take(RemoteWire.MaxIncidents).ToList();
            var why = !keys.ContainsKey(tower.Id) || TowerNodeId.FromMac(tower.MacAddress) is null
                    ? "It has no registered key, so it cannot be commanded."
                : action != RemoteAction.AlarmOff ? null
                : active.Count == 0 ? "No active alarm has been received from it."
                : silences.Count(id => id == tower.Id) >= SilencesPerDay
                    ? $"Already silenced {SilencesPerDay} times in 24 hours." : null;
            if (why is null) targets.Add((tower, keys[tower.Id], active));
            else skipped.Add(new RemoteSkippedDto(tower.Id, tower.Name, why));
        }
        if (targets.Count == 0) return No(string.Join(" ", skipped.Select(s => $"{s.Name}: {s.Why}").Take(3)));

        if (action is RemoteAction.Disable or RemoteAction.Permanent
            && await OverLimitAsync(user, targets.Select(t => t.Tower).ToList(), ct) is { } limit)
        {
            foreach (var target in targets) journal.Note(target.Tower, "Disable refused: limit reached", limit, by: user);
            await db.SaveChangesAsync(ct);
            return No(limit);
        }

        var targetIds = targets.Select(t => t.Tower.Id).ToList();
        var used = await db.RemoteCommands.Where(c => targetIds.Contains(c.DeviceId))
            .GroupBy(c => c.DeviceId).Select(g => new { g.Key, Max = g.Max(c => c.Number) })
            .ToDictionaryAsync(x => x.Key, x => x.Max, ct);
        var states = await db.RemoteTowerStates.AsNoTracking().Where(s => targetIds.Contains(s.DeviceId))
            .ToDictionaryAsync(s => s.DeviceId, ct);
        var older = action == RemoteAction.AlarmOff ? [] : await db.RemoteCommands
            .Where(c => targetIds.Contains(c.DeviceId) && c.Action != (byte)RemoteAction.AlarmOff
                && (c.Status == RemoteCommandStatus.Requested || c.Status == RemoteCommandStatus.Sent))
            .ToListAsync(ct);
        foreach (var command in older)
        {
            command.Status = RemoteCommandStatus.Cancelled;
            command.Note = command.SentAt is null
                ? "Replaced by a newer command before it was sent."
                : "Replaced by a newer command. The tower may already have applied it.";
        }

        var batch = Guid.CreateVersion7();
        var added = new List<RemoteCommand>();
        foreach (var (tower, key, active) in targets)
        {
            var state = states.GetValueOrDefault(tower.Id);
            var number = Math.Max(used.GetValueOrDefault(tower.Id),
                Math.Max(state?.DisableMark ?? 0, state?.AlarmMark ?? 0)) + 1;
            var command = new RemoteCommand
            {
                Id = Guid.CreateVersion7(), BatchId = batch, DeviceId = tower.Id, ScopeId = tower.FamilyId ?? tower.Id,
                Action = (byte)action, ReasonCode = (byte)request.ReasonCode, Reason = reason,
                Parameter = action == RemoteAction.Disable ? (byte)request.Hours!.Value
                    : action == RemoteAction.Permanent ? (byte)1 : (byte)0,
                Incidents = action == RemoteAction.AlarmOff
                    ? string.Join(',', active.Select(p => $"{p.Incident.OriginNode}:{p.Incident.OriginSequence}"))
                    : null,
                Drill = active.Count > 0 && active.All(p => TowerIngestService.IsDrill(p.AlarmKind, p.Reality)),
                RequestedByUserId = user, RequestedAt = now,
                ExpiresAt = action switch
                {
                    RemoteAction.AlarmOff => now + AlarmOffLife,
                    RemoteAction.Enable => null,
                    _ => now + DisableLife
                },
                Node = TowerNodeId.FromMac(tower.MacAddress)!.Value, KeyId = key.KeyId, Number = number,
                Status = RemoteCommandStatus.Requested
            };
            added.Add(command);
            db.RemoteCommands.Add(command);
            if (action == RemoteAction.Permanent)
            {
                // A higher number: the tower marks the first part's number used when it applies it.
                var second = new RemoteCommand
                {
                    Id = Guid.CreateVersion7(), BatchId = batch, DeviceId = tower.Id, ScopeId = command.ScopeId,
                    Action = command.Action, Stage = 2, ReasonCode = 0, Reason = reason, Parameter = 1,
                    RequestedByUserId = user, RequestedAt = now, Node = command.Node, KeyId = command.KeyId,
                    Number = number + 1, Status = RemoteCommandStatus.Requested
                };
                added.Add(second);
                db.RemoteCommands.Add(second);
            }

            var words = action switch
            {
                RemoteAction.AlarmOff => "Remote alarm off requested",
                RemoteAction.Disable => $"Disable for {request.Hours} hours requested",
                RemoteAction.Permanent => "Permanent disable requested",
                _ => "Enable requested"
            };
            await journal.NoteAndTellAsync(tower, NotificationKind.RemoteRequested, words,
                $"Not confirmed by the tower yet. Reason: {reason}", ct, command.Id, user);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return No("Another command was saved for this tower at the same moment. Nothing was saved; try again.");
        }

        var dtos = await DescribeAsync(added.Select(c => c.Id).ToList(), ct);
        return new RemoteRequestedDto(batch, dtos, skipped);
    }

    /// <summary>No single account can quietly disable many towers.</summary>
    private async Task<string?> OverLimitAsync(Guid user, List<Device> targets, CancellationToken ct)
    {
        var day = DateTime.UtcNow - TimeSpan.FromHours(24);
        var hour = DateTime.UtcNow - TimeSpan.FromHours(1);
        var recent = await db.RemoteCommands.AsNoTracking()
            .Where(c => c.RequestedByUserId == user && c.RequestedAt > day
                && (c.Action == (byte)RemoteAction.Disable || c.Action == (byte)RemoteAction.Permanent))
            .Select(c => new { c.DeviceId, c.ScopeId, c.RequestedAt }).ToListAsync(ct);

        var towers = recent.Select(c => c.DeviceId).Union(targets.Select(t => t.Id)).Count();
        var maxTowers = configuration.GetValue(TowersPerDaySetting, 10);
        if (towers > maxTowers)
            return $"Limit reached: at most {maxTowers} towers can be disabled in 24 hours, and this would make {towers}.";

        var families = recent.Where(c => c.RequestedAt > hour).Select(c => c.ScopeId)
            .Union(targets.Select(t => t.FamilyId ?? t.Id)).Count();
        var maxFamilies = configuration.GetValue(FamiliesPerHourSetting, 3);
        return families > maxFamilies
            ? $"Limit reached: at most {maxFamilies} families can be disabled in an hour." : null;
    }

    public async Task<RemoteOutcome<RemoteCommandDto>> CancelAsync(Guid user, Guid id, CancellationToken ct)
    {
        await ExpireAsync(ct);
        var command = await db.RemoteCommands.Include(c => c.Device).FirstOrDefaultAsync(c => c.Id == id, ct);
        if (command is null) return RemoteOutcome<RemoteCommandDto>.NotFound();
        if (!IsOpen(command.Status)) return RemoteOutcome<RemoteCommandDto>.Refused("It is already closed.");
        var action = (RemoteAction)command.Action;

        // Once a disable has left the server, stopping it takes a newer command, never silence.
        if (command.SentAt is not null && action is RemoteAction.Disable or RemoteAction.Permanent)
        {
            var tower = command.Device;
            var enable = await RequestAsync(user, new RemoteRequestDto("enable", tower.Id, null, null,
                command.ReasonCode, $"Cancel: {command.Reason}"[..Math.Min(500, 8 + command.Reason.Length)],
                tower.Name), ct);
            return enable.Value is { } made
                ? made.Commands[0] : RemoteOutcome<RemoteCommandDto>.Refused(enable.Error!);
        }

        command.Status = RemoteCommandStatus.Cancelled;
        command.Note = command.SentAt is null
            ? "Cancelled before anything collected it."
            : command.CarriedAt is not null
                ? "No longer handed out. A phone collected it and may still give it to the tower until it runs out."
                : "No longer sent. The tower may already have applied it.";
        journal.Note(command.Device, $"{RemoteJournal.ActionWords(action, command.Stage)} cancelled", command.Note,
            command.Id, user);
        await db.SaveChangesAsync(ct);
        return (await DescribeAsync([id], ct))[0];
    }

    /// <summary>The second signature of a permanent disable, made away from the server.</summary>
    public async Task<RemoteOutcome<RemoteCommandDto>> AddSignatureAsync(
        Guid user, Guid id, RemoteSignatureDto upload, CancellationToken ct)
    {
        static RemoteOutcome<RemoteCommandDto> No(string why) => RemoteOutcome<RemoteCommandDto>.Refused(why);

        await ExpireAsync(ct);
        var command = await db.RemoteCommands.Include(c => c.Device).FirstOrDefaultAsync(c => c.Id == id, ct);
        if (command is null) return RemoteOutcome<RemoteCommandDto>.NotFound();
        if (command.Stage != 2 || !IsOpen(command.Status)) return No("This command is not waiting for a signature.");
        if ((await FreezeAsync(ct)).Frozen) return No("Signing is stopped by an administrator.");

        byte[] bytes;
        byte[]? given;
        try
        {
            bytes = Convert.FromHexString(upload.Frame.Trim());
            given = string.IsNullOrWhiteSpace(upload.Certificate)
                ? null : Convert.FromHexString(upload.Certificate.Trim());
        }
        catch (FormatException)
        {
            return No("Paste the hex exactly as the script printed it.");
        }

        given ??= await db.RemoteCommands.Where(c => c.PermanentCertificate != null)
            .OrderByDescending(c => c.RequestedAt).Select(c => c.PermanentCertificate).FirstOrDefaultAsync(ct);
        if (given is null) return No("Give the permanent key's certificate as well.");
        if (RemoteWire.ParseCertificate(given) is not { Role: RemoteWire.PermanentRole } certificate)
            return No("That is not a permanent key certificate.");
        var roots = configuration.GetSection(RootKeysSetting).Get<string[]>() ?? [];
        if (roots.Length > 0 && !roots.Any(r => TowerSigning.Verify(Convert.FromHexString(r),
                RemoteWire.CertificatePreimage(certificate.Frame), certificate.Signature)))
            return No("The certificate is not signed by a root key.");

        var signature = bytes;
        var reasonCode = command.ReasonCode;
        if (bytes.Length != RemoteWire.SignatureLength)
        {
            if (RemoteWire.ParseCommand(bytes) is not { PermanentSignature: { } inFrame } parsed)
                return No("That is neither a signature nor a signed permanent command.");
            var f = parsed.Fields;
            if (f.Node != command.Node || f.Number != command.Number || f.Parameter != command.Parameter
                || !f.KeyId.AsSpan().SequenceEqual(command.KeyId))
                return No("It was signed for another tower or another command number. Use the values shown here.");
            (signature, reasonCode) = (inFrame, f.Reason);
        }

        var message = RemoteWire.PermanentPreimage(
            reasonCode, (uint)command.Node, command.KeyId, (uint)command.Number, command.Parameter);
        if (!TowerSigning.Verify(certificate.PublicKey, message, signature))
            return No("The signature does not match this command and that certificate.");

        command.PermanentSignature = signature;
        command.PermanentCertificate = certificate.Frame;
        command.ReasonCode = reasonCode;
        command.Frame = null;
        journal.Note(command.Device, "Permanent disable signed with the security key",
            "Not confirmed by the tower yet.", command.Id, user);
        await db.SaveChangesAsync(ct);
        return (await DescribeAsync([id], ct))[0];
    }

    public async Task<List<RemoteCommandDto>> DescribeAsync(IReadOnlyList<Guid> ids, CancellationToken ct) =>
        await DescribeAsync(db.RemoteCommands.Where(c => ids.Contains(c.Id)), 500, ct);

    public async Task<List<RemoteCommandDto>> DescribeAsync(
        IQueryable<RemoteCommand> query, int take, CancellationToken ct)
    {
        var rows = await query.AsNoTracking().Include(c => c.Device)
            .OrderByDescending(c => c.RequestedAt).ThenBy(c => c.Device.Name).ThenBy(c => c.Number)
            .Take(take).ToListAsync(ct);
        var users = rows.Select(c => c.RequestedByUserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => users.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName ?? u.Email, ct);
        var carriers = rows.Select(c => c.CarriedByUserId).OfType<Guid>().Distinct().ToList();
        var carrierNames = await db.Users.AsNoTracking().Where(u => carriers.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName ?? u.Email, ct);
        var vias = rows.Select(c => c.SentViaDeviceId).Distinct().ToList();
        var towers = await db.Devices.AsNoTracking().Where(d => vias.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var frozen = (await FreezeAsync(ct)).Frozen;
        var certificates = await db.RemoteCommands.AnyAsync(c => c.PermanentCertificate != null, ct);

        return rows.Select(c =>
        {
            var action = (RemoteAction)c.Action;
            var via = c.SentViaDeviceId is { } v && v != c.DeviceId ? towers.GetValueOrDefault(v) : null;
            var unsigned = c.Stage == 2 && c.PermanentSignature is null && IsOpen(c.Status);
            var (status, summary) = c.Status switch
            {
                RemoteCommandStatus.Requested when unsigned =>
                    ("requested", "Waiting for the second signature (security key)."),
                RemoteCommandStatus.Requested => ("requested", frozen && action != RemoteAction.Enable
                    ? "Queued. Held: signing is stopped." : "Queued. No tower or phone holds it yet."),
                RemoteCommandStatus.Sent when OnPhoneOnly(c) => ("onPhone",
                    $"On {carrierNames.GetValueOrDefault(c.CarriedByUserId ?? Guid.Empty) ?? "a person"}'s phone. "
                    + "Not given to the tower yet."),
                RemoteCommandStatus.Sent when c.HandedAt is not null => ("delivered",
                    (via is null ? "A phone gave it to the tower." : $"A phone gave it to {via} to send by radio.")
                    + " Not done until the tower sends a signed answer."),
                RemoteCommandStatus.Sent => ("delivered", via is null
                    ? "Delivered to the tower. Not done until it sends a signed answer."
                    : $"Handed to {via} to carry by radio. Not done until the tower sends a signed answer."),
                RemoteCommandStatus.Confirmed => ("confirmed", "Confirmed by the tower's signed answer."),
                RemoteCommandStatus.Refused => ("refused", c.Result is { } r && r != 0
                    ? $"Refused: {RemoteJournal.RefusalWords((RemoteResult)r)}." : $"Refused: {c.Note}"),
                RemoteCommandStatus.Expired => ("expired", c.SentAt is null
                    ? "Expired: not delivered."
                    : OnPhoneOnly(c)
                        ? "Expired: a phone collected it and never reported giving it to the tower."
                        : "Expired without a signed answer. The tower may have applied it."),
                _ => ("cancelled", c.Note ?? "Cancelled.")
            };
            if (IsOpen(c.Status) && c.Note is not null) summary += " " + c.Note;

            var keyId = Convert.ToHexStringLower(c.KeyId);
            var needed = unsigned
                ? new RemoteSignatureNeededDto($"{c.Node:x8}", keyId, c.Number, c.ReasonCode, !certificates,
                    $"py -3 scripts/remote_commands.py command permanent --node 0x{c.Node:x8} --key-id {keyId} "
                    + $"--number {c.Number} --boot 0 --deadline 0 --sign-permanent")
                : null;
            return new RemoteCommandDto(c.Id, c.BatchId, c.DeviceId, c.Device.Name, ActionNames[c.Action], c.Stage,
                action == RemoteAction.Disable ? c.Parameter : null, c.Reason,
                names.GetValueOrDefault(c.RequestedByUserId), ReportedState.AsUtc(c.RequestedAt), Utc(c.ExpiresAt),
                Utc(c.SentAt), c.SentViaDeviceId is { } s ? towers.GetValueOrDefault(s) : null, Utc(c.AnsweredAt),
                status, summary, IsOpen(c.Status), needed);
        }).ToList();
    }

    /// <summary>A phone has it, and neither the phone nor a tower's poll says it has reached a tower.</summary>
    private static bool OnPhoneOnly(RemoteCommand c) =>
        c.CarriedAt is not null && c.HandedAt is null && c.SentViaDeviceId is null;

    private static DateTime? Utc(DateTime? at) => at is { } t ? ReportedState.AsUtc(t) : null;

    /// <summary>The towers and their command history, for the towers in <paramref name="towers"/>.</summary>
    public async Task<(List<RemoteTowerDto> Towers, List<RemoteCommandDto> Commands)> ViewAsync(
        IReadOnlyCollection<Guid> towers, CancellationToken ct)
    {
        await ExpireAsync(ct);
        var ids = towers.ToList();
        var devices = await db.Devices.AsNoTracking().Include(d => d.Family).Where(d => ids.Contains(d.Id))
            .OrderBy(d => d.Name).ToListAsync(ct);
        var keyed = await db.TowerIdentityKeys.AsNoTracking()
            .Where(k => ids.Contains(k.DeviceId) && k.Status == IdentityKeyStatus.Active)
            .Select(k => k.DeviceId).ToListAsync(ct);
        var states = await db.RemoteTowerStates.AsNoTracking().Where(s => ids.Contains(s.DeviceId))
            .ToDictionaryAsync(s => s.DeviceId, ct);
        var active = await db.IncidentTowers.AsNoTracking().Where(p => ids.Contains(p.DeviceId) && p.IsActive)
            .Select(p => p.DeviceId).ToListAsync(ct);
        var reports = await ReportTrust.LatestAsync(db, ids, ct);
        var now = DateTime.UtcNow;

        var view = devices.Select(d =>
        {
            var state = states.GetValueOrDefault(d.Id);
            var can = keyed.Contains(d.Id);
            var disabled = d.IsDisabledAt(now);
            return new RemoteTowerDto(d.Id, d.Name, d.FamilyId, d.Family?.Name, can,
                can ? null : "It has no registered key.",
                !disabled ? "none" : d.RemoteDisable == 2 ? "permanent" : "timed",
                disabled ? Utc(d.RemoteDisabledUntil) : null, disabled ? Utc(d.RemoteDisableConfirmedAt) : null,
                state?.PermanentPending == true && disabled,
                state is { Boot: > 0 } ? ReportedState.AsUtc(state.ReportedAt) : null,
                reports.GetValueOrDefault(d.Id)?.Shown.WaterInputs is > 0, active.Count(x => x == d.Id));
        }).ToList();

        var commands = await DescribeAsync(db.RemoteCommands.Where(c => ids.Contains(c.DeviceId)), 100, ct);
        return (view, commands);
    }
}
