using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Contracts.Remote;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Infrastructure.Ingest;

namespace RiverSentry.Api.Remote;

/// <summary>
/// One tower's poll: takes the signed answers it brings, and hands it the commands for itself and for family
/// towers that cannot ask for themselves. Only a tower's own signature changes what is said about it.
/// </summary>
public sealed partial class RemoteDelivery(
    RiverSentryDbContext db, RemoteSigner signer, RemoteJournal journal, RemoteCommandService commands,
    ILogger<RemoteDelivery> logger)
{
    public const int MaxRequest = 4096;
    public const int MaxReply = 1024;
    private const int AlarmWindow = 600;
    private const int OtherWindow = 3600;
    private static readonly TimeSpan PollsItself = TimeSpan.FromSeconds(90);

    /// <param name="Reply">Null when nothing could be saved: the tower must send it all again.</param>
    public sealed record Outcome(byte[]? Reply, bool Changed, int Unverified);

    public async Task<Outcome> PollAsync(Device gateway, IReadOnlyList<byte[]> frames, CancellationToken ct)
    {
        await commands.ExpireAsync(ct);
        var gatewayId = gateway.Id;
        var familyId = gateway.FamilyId;
        var now = DateTime.UtcNow;
        var receipts = new List<byte[]>();

        var taken = await TakeAnswersAsync(frames.Select(f => (f, now)).ToList(), noteUnverified: true, ct);
        receipts.AddRange(taken.Receipts);
        var changed = taken.Changed;
        var unverified = taken.Unverified;

        var own = await StateAsync(gatewayId, ct);
        own.PolledAt = now;

        var reply = await HandOverAsync(gatewayId, familyId, receipts, now, ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // Two towers brought the same news at once. No receipt, so it comes again.
            logger.LogInformation(ex, "A tower's poll collided with another; it will be repeated.");
            db.ChangeTracker.Clear();
            return new Outcome(null, false, unverified);
        }
        return new Outcome(reply, changed, unverified);
    }

    private sealed record Taken(List<byte[]> Receipts, bool Changed, int Unverified);

    /// <summary>
    /// Counts the answers a tower or a phone brought. Only the tower's own signature changes anything. Each frame
    /// comes with the time it is from: now, or earlier for one a phone has held.
    /// </summary>
    private async Task<Taken> TakeAnswersAsync(
        IReadOnlyList<(byte[] Frame, DateTime Seen)> frames, bool noteUnverified, CancellationToken ct)
    {
        var receipts = new List<byte[]>();
        var changed = false;
        var unverified = 0;
        var answers = frames.Select(f => (Answer: RemoteWire.ParseAnswer(f.Frame), f.Seen))
            .Where(f => f.Answer is not null).ToList();
        if (answers.Count == 0) return new Taken(receipts, false, 0);

        var nodes = (await db.Devices.AsNoTracking().Select(d => new { d.Id, d.MacAddress }).ToListAsync(ct))
            .ToLookup(d => TowerNodeId.FromMac(d.MacAddress), d => d.Id);

        foreach (var (parsed, seen) in answers)
        {
            var answer = parsed!;
            var candidates = nodes[answer.Node].ToList();
            var keys = await db.TowerIdentityKeys.AsNoTracking()
                .Where(k => candidates.Contains(k.DeviceId) && k.KeyId == answer.KeyId
                    && k.Status == IdentityKeyStatus.Active)
                .ToListAsync(ct);
            var key = keys.FirstOrDefault(k => TowerSigning.Verify(k.PublicKey,
                TowerSigning.Preimage(SignedMessage.CommandResult, answer.KeyId, answer.Node, 0, answer.Body),
                answer.Signature));
            if (key is null)
            {
                unverified++;
                if (noteUnverified) changed |= await UnverifiedAsync(candidates, answer, ct);
                continue;
            }

            changed |= await ApplyAsync(key.DeviceId, answer, seen, ct);
            var receipt = RemoteWire.Receipt(answer.Node, answer.Number, answer.Action);
            if (!receipts.Any(r => r.AsSpan().SequenceEqual(receipt))) receipts.Add(receipt);
        }
        return new Taken(receipts, changed, unverified);
    }

    private async Task<RemoteTowerState> StateAsync(Guid device, CancellationToken ct)
    {
        var state = db.RemoteTowerStates.Local.FirstOrDefault(s => s.DeviceId == device)
            ?? await db.RemoteTowerStates.FirstOrDefaultAsync(s => s.DeviceId == device, ct);
        if (state is null) db.RemoteTowerStates.Add(state = new RemoteTowerState { DeviceId = device });
        return state;
    }

    private async Task<bool> UnverifiedAsync(List<Guid> towers, RemoteAnswer answer, CancellationToken ct)
    {
        const string note = "An answer arrived that could not be verified; it is not counted.";
        if (answer.Number == 0) return false;
        var command = await db.RemoteCommands.Include(c => c.Device).FirstOrDefaultAsync(c =>
            towers.Contains(c.DeviceId) && c.Number == answer.Number && c.Note != note
            && (c.Status == RemoteCommandStatus.Requested || c.Status == RemoteCommandStatus.Sent), ct);
        if (command is null) return false;
        command.Note = note;
        journal.Note(command.Device, "Unverified answer to a remote command", note, command.Id);
        return true;
    }

    private async Task<bool> ApplyAsync(Guid deviceId, RemoteAnswer a, DateTime now, CancellationToken ct)
    {
        var device = await db.Devices.Include(d => d.ProductType).FirstAsync(d => d.Id == deviceId, ct);
        var state = await StateAsync(deviceId, ct);
        var changed = false;

        // An older answer, delayed or replayed, never moves the tower's state back.
        var sameKey = state.KeyId.AsSpan().SequenceEqual(a.KeyId);
        var newer = !sameKey || a.Boot > state.Boot || a.Boot == state.Boot && a.Uptime > state.Uptime;
        // The same second: a status signed after a command's answer may still say more.
        var sameMoment = sameKey && a.Boot == state.Boot && a.Uptime == state.Uptime
            && (a.DisableMark > state.DisableMark || a.AlarmMark > state.AlarmMark
                || (byte)a.Disable != device.RemoteDisable && a.DisableMark >= state.DisableMark
                    && a.Result == RemoteResult.Status);

        if (newer || sameMoment)
        {
            if (newer) state.ReportedAt = now;
            (state.KeyId, state.Boot, state.Uptime) = (a.KeyId, a.Boot, a.Uptime);
            (state.DisableMark, state.AlarmMark) = (a.DisableMark, a.AlarmMark);
            state.PermanentSerial = a.PermanentSerial;
            // In the answer to a refused command this field is the command's signer, not what the tower holds.
            if (a.Result is RemoteResult.Status or RemoteResult.Applied or RemoteResult.Ended
                or RemoteResult.LocalEnable)
                state.CommandSerial = a.SignerSerial;
            state.PermanentPending = a.PermanentPending;
            state.StoreFault = a.StoreFault;
            state.BadSignatures = a.BadSignatures;
            changed |= await DisableAsync(device, a, now, ct);
        }

        if (a.Number != 0 && a.Result != RemoteResult.Status)
            changed |= await AnswerAsync(device, state, a, now, ct);
        else if (newer || sameMoment)
            changed |= await ByStatusAsync(device, a, now, ct);
        return changed;
    }

    private async Task<bool> DisableAsync(Device device, RemoteAnswer a, DateTime now, CancellationToken ct)
    {
        var was = device.RemoteDisable;
        var wasActive = device.IsDisabledAt(now);

        if (a.Disable == RemoteDisableKind.None)
        {
            if (was == 0) return false;
            (device.RemoteDisable, device.RemoteDisabledUntil, device.RemoteDisableConfirmedAt) = (0, null, null);
            var how = a.Result switch
            {
                RemoteResult.LocalEnable => "Enabled again at the tower.",
                RemoteResult.Ended => "The disable time ran out.",
                RemoteResult.Applied => "Enabled by River Sentry, confirmed by the tower.",
                _ => wasActive
                    ? "The tower says it is not disabled, though no enable was confirmed. Check it."
                    : "The tower reports it is no longer disabled."
            };
            await journal.NoteAndTellAsync(device,
                wasActive && a.Result == RemoteResult.Status
                    ? NotificationKind.RemoteProblem : NotificationKind.RemoteEnabled,
                "No longer disabled", how, ct);
            return true;
        }

        var kind = (byte)a.Disable;
        device.RemoteDisable = kind;
        device.RemoteDisabledUntil = a.Disable == RemoteDisableKind.Timed ? now.AddSeconds(a.LeftSeconds) : null;
        device.RemoteDisableConfirmedAt = now;
        if (was == kind && wasActive) return false;

        await journal.NoteAndTellAsync(device, NotificationKind.RemoteDisabled,
            a.Disable == RemoteDisableKind.Permanent ? "Permanently disabled" : "Disabled: not protecting",
            a.Disable == RemoteDisableKind.Permanent
                ? "The tower confirmed it is disabled until River Sentry enables it. It does not warn anyone."
                : $"The tower confirmed it is disabled until {device.RemoteDisabledUntil:yyyy-MM-dd HH:mm} UTC. "
                    + "Its own water sensor raises no alarm.",
            ct);
        return true;
    }

    private async Task<bool> AnswerAsync(
        Device device, RemoteTowerState state, RemoteAnswer a, DateTime now, CancellationToken ct)
    {
        var command = await db.RemoteCommands.FirstOrDefaultAsync(
            c => c.DeviceId == device.Id && c.Number == a.Number && c.Action == (byte)a.Action, ct);
        if (command is null || command.Status is RemoteCommandStatus.Confirmed or RemoteCommandStatus.Refused)
            return false;
        var open = command.Status is RemoteCommandStatus.Requested or RemoteCommandStatus.Sent;

        // An alarm off whose own number the tower has used: a second copy of it arrived, by another carrier.
        // Whether the first one was applied is not known from this, so it is not called refused.
        if (a.Result == RemoteResult.OldNumber && a.Action == RemoteAction.AlarmOff && command.Number == a.AlarmMark)
        {
            if (!open) return false;
            command.Note = "The tower had already used this command's number; whether the alarm went off is not known.";
            return true;
        }

        if (a.Result is RemoteResult.Restarted or RemoteResult.Expired or RemoteResult.TooFar)
        {
            // About the frame's date, not the command: sign it again. A refusal of an older frame changes nothing.
            if (!open || command.Frame is null || a.Boot == command.FrameBoot && a.Uptime < command.FrameDeadline
                && a.Result != RemoteResult.TooFar)
                return false;
            command.Frame = null;
            command.Note = "The tower's clock had moved on, so it is being signed again.";
            // The frame a phone or a tower held is no longer good: it is queued again.
            command.Status = RemoteCommandStatus.Requested;
            (command.CarriedAt, command.HandedAt, command.SentViaDeviceId) = (null, null, null);
            return true;
        }

        var confirmed = a.Result == RemoteResult.Applied
            || a.Result == RemoteResult.OldNumber && command.Number == state.DisableMark
                && Matches(command, (RemoteDisableKind)device.RemoteDisable, state.PermanentPending);
        // A tower disabled for 72 hours did not take the permanent part.
        if (!confirmed && !open && command.Status != RemoteCommandStatus.Expired) return false;

        command.Result = (byte)a.Result;
        command.AnsweredAt = now;
        command.Note = null;
        await CloseAsync(device, command, confirmed, ct);
        return true;
    }

    /// <summary>A lost answer is recovered from the signed status: the same number, and the state it asks for.</summary>
    private async Task<bool> ByStatusAsync(Device device, RemoteAnswer a, DateTime now, CancellationToken ct)
    {
        var command = await db.RemoteCommands.FirstOrDefaultAsync(c => c.DeviceId == device.Id
            && c.Number == a.DisableMark && c.Action != (byte)RemoteAction.AlarmOff && c.SentAt != null
            && c.Status != RemoteCommandStatus.Confirmed && c.Status != RemoteCommandStatus.Refused, ct);
        if (command is null || !Matches(command, a.Disable, a.PermanentPending)) return false;

        command.AnsweredAt = now;
        command.Note = null;
        await CloseAsync(device, command, true, ct);
        return true;
    }

    private static bool Matches(RemoteCommand c, RemoteDisableKind kind, bool pending) => (RemoteAction)c.Action switch
    {
        RemoteAction.Enable => kind == RemoteDisableKind.None,
        RemoteAction.Disable => kind == RemoteDisableKind.Timed,
        RemoteAction.Permanent => c.Stage == 2
            ? kind == RemoteDisableKind.Permanent
            : kind == RemoteDisableKind.Timed && pending,
        _ => false
    };

    private async Task CloseAsync(Device device, RemoteCommand command, bool confirmed, CancellationToken ct)
    {
        var action = (RemoteAction)command.Action;
        var words = RemoteJournal.ActionWords(action, command.Stage);
        command.Status = confirmed ? RemoteCommandStatus.Confirmed : RemoteCommandStatus.Refused;
        if (!confirmed)
        {
            await journal.NoteAndTellAsync(device, NotificationKind.RemoteProblem, $"{words} refused",
                $"The tower refused: {RemoteJournal.RefusalWords((RemoteResult)(command.Result ?? 0))}.", ct,
                command.Id);
            return;
        }

        if (action == RemoteAction.AlarmOff)
            await journal.NoteAndTellAsync(device, NotificationKind.RemoteSilenced, "Alarm turned off remotely",
                "Confirmed by the tower. If its sensor is still wet it sounds again after 5 minutes.", ct,
                command.Id);
        else
            journal.Note(device, $"{words} confirmed", "Signed answer from the tower.", command.Id);

        if (command.Stage == 2)
        {
            var first = await db.RemoteCommands.FirstOrDefaultAsync(c => c.BatchId == command.BatchId
                && c.DeviceId == device.Id && c.Stage == 1
                && (c.Status == RemoteCommandStatus.Requested || c.Status == RemoteCommandStatus.Sent), ct);
            if (first is null) return;
            first.Status = RemoteCommandStatus.Cancelled;
            first.Note = "Replaced by the signed permanent disable.";
        }
    }

    /// <summary>The newest verified word on a tower's clock. The estimate runs late, never early.</summary>
    private async Task<(long Boot, long Uptime)?> ClockAsync(
        Guid device, RemoteTowerState state, DateTime now, CancellationToken ct)
    {
        (long Boot, long Uptime)? best = null;
        void Offer(long boot, long uptime, DateTime at)
        {
            if (boot <= 0) return;
            var estimate = (Boot: boot,
                Uptime: uptime + (long)Math.Max(0, (now - ReportedState.AsUtc(at)).TotalSeconds));
            if (best is not { } b || estimate.Boot > b.Boot || estimate.Boot == b.Boot && estimate.Uptime > b.Uptime)
                best = estimate;
        }

        Offer(state.Boot, state.Uptime, state.ReportedAt);
        var latest = (await ReportTrust.LatestAsync(db, [device], ct)).GetValueOrDefault(device)?.Verified;
        if (latest is not null) Offer(latest.BootCounter, latest.UptimeSeconds, latest.ReceivedAt);
        return best;
    }

    private async Task<byte[]> HandOverAsync(
        Guid gatewayId, Guid? familyId, List<byte[]> receipts, DateTime now, CancellationToken ct)
    {
        var certificates = new List<byte[]>();
        var frames = new List<byte[]>();
        var room = MaxReply - receipts.Take(8).Sum(r => r.Length + 2);
        receipts = receipts.Take(8).ToList();

        if (signer.Certificate is { } own)
        {
            var silentSince = now - PollsItself;
            var targets = await db.Devices.Where(d => d.Id == gatewayId
                    || familyId != null && d.FamilyId == familyId
                        && !db.RemoteTowerStates.Any(s => s.DeviceId == d.Id && s.PolledAt > silentSince))
                .Select(d => d.Id).ToListAsync(ct);
            var frozen = (await commands.FreezeAsync(ct)).Frozen;
            var open = InDeliveryOrder(await OpenCommandsAsync(targets, ct), gatewayId);

            foreach (var command in open)
            {
                var action = (RemoteAction)command.Action;
                if (await ReadyAsync(command, frozen, forPhone: false, now, ct) is not { } ready) continue;

                var state = await StateAsync(command.DeviceId, ct);
                var needed = new List<byte[]>();
                if (state.CommandSerial != own.Serial) needed.Add(own.Frame);
                if (command.PermanentCertificate is { } permanent
                    && state.PermanentSerial != RemoteWire.ParseCertificate(permanent)!.Serial)
                    needed.Add(permanent);
                needed.RemoveAll(n => certificates.Any(c => c.AsSpan().SequenceEqual(n)));
                var size = needed.Sum(n => n.Length + 2) + ready.Frame.Length + 2;
                if (size > room) continue;
                room -= size;
                certificates.AddRange(needed);
                frames.Add(ready.Frame);

                if (command.SentViaDeviceId is null)
                {
                    command.SentAt ??= now;
                    journal.Note(command.Device, $"{RemoteJournal.ActionWords(action, command.Stage)} sent",
                        command.DeviceId == gatewayId
                            ? "Delivered to the tower. Not confirmed."
                            : "Handed to a family tower to carry. Not confirmed.", command.Id);
                }
                command.Status = RemoteCommandStatus.Sent;
                command.SentViaDeviceId = gatewayId;
            }
        }

        return RemoteWire.EncodeRecords(certificates.Concat(frames).Concat(receipts));
    }

    private async Task<List<RemoteCommand>> OpenCommandsAsync(List<Guid> towers, CancellationToken ct) =>
        (await db.RemoteCommands.Include(c => c.Device)
            .Where(c => towers.Contains(c.DeviceId)
                && (c.Status == RemoteCommandStatus.Requested || c.Status == RemoteCommandStatus.Sent))
            .ToListAsync(ct))
        // The database entry may have changed above, before it is saved.
        .Where(c => c.Status is RemoteCommandStatus.Requested or RemoteCommandStatus.Sent).ToList();

    private static List<RemoteCommand> InDeliveryOrder(List<RemoteCommand> open, Guid first) => open
        .OrderBy(c => c.Action == (byte)RemoteAction.AlarmOff ? 0 : 1)
        .ThenBy(c => c.DeviceId == first ? 0 : 1).ThenBy(c => c.SentAt ?? DateTime.MinValue)
        .ThenBy(c => c.Number).ToList();

    private sealed record Ready(byte[] Frame, long UsableSeconds);

    /// <summary>
    /// The signed frame to send now, for a tower poll or a phone. Null when it may not or cannot be sent; a
    /// command made for a key that is no longer the tower's is refused here.
    /// </summary>
    private async Task<Ready?> ReadyAsync(
        RemoteCommand command, bool frozen, bool forPhone, DateTime now, CancellationToken ct)
    {
        var action = (RemoteAction)command.Action;
        if (frozen && action != RemoteAction.Enable) return null;
        if (command.Stage == 2 && command.PermanentSignature is null) return null;

        var key = await db.TowerIdentityKeys.AsNoTracking().FirstOrDefaultAsync(
            k => k.DeviceId == command.DeviceId && k.Status == IdentityKeyStatus.Active, ct);
        if (key is null || !key.KeyId.AsSpan().SequenceEqual(command.KeyId))
        {
            command.Status = RemoteCommandStatus.Refused;
            command.Note = "The tower's key was changed or revoked after this was asked. Ask again.";
            journal.Note(command.Device, $"{RemoteJournal.ActionWords(action, command.Stage)} not sent",
                command.Note, command.Id);
            return null;
        }

        var state = await StateAsync(command.DeviceId, ct);
        if (await ClockAsync(command.DeviceId, state, now, ct) is not { } clock) return null;
        Sign(command, clock, forPhone, now);
        if (command.Frame is null || command.FrameBoot != clock.Boot) return null;
        var usable = command.FrameDeadline - clock.Uptime;
        return usable > 0 ? new Ready(command.Frame, usable) : null;
    }

    /// <summary>
    /// Keeps the frame while the tower would still take it; otherwise signs a new date on it. A phone has to
    /// travel with it, so it is given one with at least half its time left.
    /// </summary>
    private void Sign(RemoteCommand command, (long Boot, long Uptime) clock, bool forPhone, DateTime now)
    {
        var action = (RemoteAction)command.Action;
        var window = action == RemoteAction.AlarmOff ? AlarmWindow : OtherWindow;
        // Never good for longer than the platform still says the command is pending.
        if (command.ExpiresAt is { } expires)
            window = (int)Math.Min(window, Math.Max(0, (ReportedState.AsUtc(expires) - now).TotalSeconds));

        if (command.Frame is { } held && command.FrameBoot == clock.Boot
            && command.FrameDeadline - clock.Uptime > Math.Min(60, window)
            && (!forPhone || command.FrameDeadline - clock.Uptime >= window / 2)
            && RemoteWire.ParseCommand(held)?.Fields.SignerSerial == signer.Certificate!.Serial)
            return;
        if (window <= 0) return;

        var incidents = (command.Incidents ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split(':'))
            .Select(p => new RemoteIncident(uint.Parse(p[0]), uint.Parse(p[1]))).ToList();
        var deadline = clock.Uptime + window;
        var body = RemoteWire.CommandBody(new RemoteCommandFields(
            action, command.ReasonCode, signer.Certificate!.Serial, (uint)command.Node, command.KeyId,
            (uint)command.Number, (uint)clock.Boot, (uint)deadline, command.Parameter, incidents),
            command.Stage == 2 ? command.PermanentSignature : null);
        command.Frame = RemoteWire.CommandFrame(body, signer.Sign(RemoteWire.CommandPreimage(body)));
        (command.FrameBoot, command.FrameDeadline) = (clock.Boot, deadline);
    }
}
