using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Interfaces;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Contracts.Remote;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Api.Remote;

/// <summary>
/// The same delivery through a person's phone, for towers without internet. The phone carries signed frames and
/// decides nothing: the tower checks them, and only its signature says anything was done.
/// </summary>
public sealed partial class RemoteDelivery
{
    public const int MaxCarried = 200;
    public const int MaxReportItems = 64;
    /// <summary>The most a phone's claim of how long it held an answer is believed (it dates the tower's clock).</summary>
    private static readonly TimeSpan MaxAnswerAge = TimeSpan.FromHours(1);

    /// <summary>Who may carry: River Sentry's own staff, and whoever administers or owns a tower, for it.</summary>
    public static bool MayCarry(EffectiveAccess access) =>
        access.IsPlatformAdmin || access.IsPlatformTechnician
        || access.Devices.Values.Any(d => d.Role >= AccessRole.Administrator);

    private static bool Carries(EffectiveAccess access, Guid tower) =>
        access.IsPlatformAdmin || access.IsPlatformTechnician
        || access.Devices.TryGetValue(tower, out var d) && d.Role >= AccessRole.Administrator;

    /// <summary>Signs what the person may carry and records that their phone has it.</summary>
    public async Task<(RemoteCarryDto? Carry, bool Changed)> CollectAsync(
        EffectiveAccess access, string carrier, CancellationToken ct)
    {
        await commands.ExpireAsync(ct);
        if (signer.Certificate is not { } own) return (new RemoteCarryDto(signer.Unavailable, []), false);
        var now = DateTime.UtcNow;
        var frozen = (await commands.FreezeAsync(ct)).Frozen;
        var waiting = await db.RemoteCommands.AsNoTracking()
            .Where(c => c.Status == RemoteCommandStatus.Requested || c.Status == RemoteCommandStatus.Sent)
            .Select(c => c.DeviceId).Distinct().ToListAsync(ct);
        var towers = waiting.Where(id => Carries(access, id)).ToList();
        var open = InDeliveryOrder(await OpenCommandsAsync(towers, ct), Guid.Empty).Take(MaxCarried).ToList();

        var families = open.Select(c => c.Device.FamilyId).Where(f => f != null).Distinct().ToList();
        var members = (await db.Devices.AsNoTracking().Where(d => families.Contains(d.FamilyId))
                .Select(d => new { d.FamilyId, d.MacAddress }).ToListAsync(ct))
            .ToLookup(d => d.FamilyId, d => TowerNodeId.FromMac(d.MacAddress));

        var carried = new List<RemoteCarryCommandDto>();
        var changed = false;
        foreach (var command in open)
        {
            var before = command.Status;
            if (await ReadyAsync(command, frozen, forPhone: true, now, ct) is not { } ready)
            {
                changed |= command.Status != before;
                continue;
            }

            var certificates = new List<string> { Convert.ToHexStringLower(own.Frame) };
            if (command.PermanentCertificate is { } permanent)
                certificates.Add(Convert.ToHexStringLower(permanent));
            var via = command.Device.FamilyId is { } family
                ? members[family].OfType<uint>().Select(n => (long)n).Where(n => n != command.Node).ToList()
                : [];
            carried.Add(new RemoteCarryCommandDto(command.Id, command.DeviceId, command.Device.Name,
                RemoteCommandService.ActionName((RemoteAction)command.Action), command.Stage, command.Node,
                command.Number, certificates, Convert.ToHexStringLower(ready.Frame), (int)ready.UsableSeconds,
                [command.Node, .. via]));

            if (command.CarriedAt is null || command.CarriedByUserId != access.UserId)
            {
                changed = true;
                command.CarriedAt ??= now;
                command.CarriedByUserId = access.UserId;
                journal.Note(command.Device,
                    $"{RemoteJournal.ActionWords((RemoteAction)command.Action, command.Stage)} on a phone",
                    $"Collected by {carrier}'s phone to take to the tower. Not delivered yet.", command.Id,
                    access.UserId);
            }
            command.SentAt ??= now; // it has left the server: taking it back now needs a newer command
            command.Status = RemoteCommandStatus.Sent;
        }

        return await SaveCarriedAsync(ct) ? (new RemoteCarryDto(null, carried), changed) : (null, false);
    }

    /// <summary>
    /// What a phone brings back: where it gave commands to a tower, and the tower's signed answers. Receipts are
    /// made only for answers that verified. Null when nothing could be saved.
    /// </summary>
    public async Task<(RemoteCarryResultDto? Result, bool Changed)> ReportAsync(
        EffectiveAccess access, string carrier, IReadOnlyList<(byte[] Frame, int AgeSeconds)> answers,
        IReadOnlyList<RemoteHandedDto> handed, CancellationToken ct)
    {
        await commands.ExpireAsync(ct);
        var now = DateTime.UtcNow;
        var changed = false;

        var ids = handed.Select(h => h.CommandId).Distinct().ToList();
        var mine = await db.RemoteCommands.Include(c => c.Device)
            .Where(c => ids.Contains(c.Id) && c.CarriedByUserId != null).ToListAsync(ct);
        var nodes = (await db.Devices.AsNoTracking().Select(d => new { d.Id, d.Name, d.FamilyId, d.MacAddress })
                .ToListAsync(ct))
            .ToLookup(d => TowerNodeId.FromMac(d.MacAddress));
        foreach (var report in handed)
        {
            var command = mine.FirstOrDefault(c => c.Id == report.CommandId);
            if (command is null || command.HandedAt is not null || !Carries(access, command.DeviceId)
                || command.Status is not (RemoteCommandStatus.Requested or RemoteCommandStatus.Sent))
                continue;
            var via = report.ViaNode == command.Node ? null : nodes[(uint)report.ViaNode]
                .FirstOrDefault(d => d.FamilyId == command.Device.FamilyId);
            if (report.ViaNode != command.Node && via is null) continue;

            command.HandedAt = now;
            command.SentViaDeviceId = via?.Id ?? command.DeviceId;
            changed = true;
            journal.Note(command.Device,
                $"{RemoteJournal.ActionWords((RemoteAction)command.Action, command.Stage)} given to the tower",
                via is null
                    ? $"{carrier}'s phone gave it to the tower. Not confirmed."
                    : $"{carrier}'s phone gave it to {via.Name} to send by radio. Not confirmed.",
                command.Id, access.UserId);
        }

        var frames = answers.Select(a =>
            (a.Frame, now - TimeSpan.FromSeconds(Math.Clamp(a.AgeSeconds, 0, (int)MaxAnswerAge.TotalSeconds))))
            .ToList();
        var taken = await TakeAnswersAsync(frames, noteUnverified: false, ct);

        if (!await SaveCarriedAsync(ct)) return (null, false);
        // A status carries no command, so there is nothing to stop repeating.
        var receipts = taken.Receipts.Where(r => r.AsSpan(6, 4).IndexOfAnyExcept((byte)0) >= 0)
            .Select(r => Convert.ToHexStringLower(r)).ToList();
        return (new RemoteCarryResultDto(receipts, taken.Unverified), changed || taken.Changed);
    }

    private async Task<bool> SaveCarriedAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex)
        {
            logger.LogInformation(ex, "A phone's request collided with another; it will be repeated.");
            db.ChangeTracker.Clear();
            return false;
        }
    }
}
