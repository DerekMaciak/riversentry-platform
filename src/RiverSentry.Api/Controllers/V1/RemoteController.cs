using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using RiverSentry.Api.Hubs;
using RiverSentry.Api.Remote;
using RiverSentry.Api.Security;
using RiverSentry.Application.Interfaces;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Remote;
using RiverSentry.Domain;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>
/// Remote commands as people use them. Only the named owner may command, with a second sign-in step; any
/// River Sentry administrator may stop all signing; those who manage a tower may read what was done to it.
/// </summary>
[Route("api/v1/remote")]
public sealed class RemoteController(
    RiverSentryDbContext db, PermissionService permissions, RemoteCommandService commands, RemoteSigner signer,
    RemoteOwner owner, RemoteMfaPolicy mfa, RemoteDelivery delivery, IHubContext<AlertHub> hub, IMemoryCache cache)
    : V1Controller(db, permissions)
{
    [HttpGet]
    public async Task<ActionResult<RemoteOverviewDto>> Get(Guid? towerId, Guid? familyId, CancellationToken ct)
    {
        var access = await AccessAsync();
        var query = Db.Devices.AsNoTracking();
        if (towerId is { } t) query = query.Where(d => d.Id == t);
        if (familyId is { } f) query = query.Where(d => d.FamilyId == f);
        var ids = (await query.Select(d => d.Id).ToListAsync(ct))
            .Where(id => access.IsPlatformAdmin
                || access.Devices.TryGetValue(id, out var d) && d.Role >= AccessRole.Administrator)
            .ToList();
        if (!access.IsPlatformAdmin && ids.Count == 0
            && await RefuseAsync(Permit.Hidden, "RemoteCommand", towerId ?? familyId) is { } no)
            return no;

        var (towers, list) = await commands.ViewAsync(ids, ct);
        var freeze = await commands.FreezeAsync(ct);
        var mayCommand = await IsOwnerAsync(access, ct);
        var by = freeze.ByUserId is { } u
            ? await Db.Users.AsNoTracking().Where(x => x.Id == u).Select(x => x.DisplayName ?? x.Email)
                .FirstOrDefaultAsync(ct)
            : null;
        return new RemoteOverviewDto(signer.Unavailable, mayCommand, access.IsPlatformAdmin,
            !mfa.Satisfies(User), freeze.Frozen, freeze.Frozen ? by : null,
            freeze.Frozen && freeze.At is { } at ? ReportedState.AsUtc(at) : null,
            freeze.Frozen ? freeze.Reason : null, towers, list);
    }

    [HttpPost("commands")]
    public async Task<ActionResult<RemoteRequestedDto>> Request(RemoteRequestDto request, CancellationToken ct)
    {
        if (await RefuseCommandAsync(request.TowerId ?? request.FamilyId, ct) is { } no) return no;
        return await AnswerAsync(await commands.RequestAsync(UserId, request, ct));
    }

    [HttpPost("commands/{id:guid}/cancel")]
    public async Task<ActionResult<RemoteCommandDto>> Cancel(Guid id, CancellationToken ct)
    {
        if (await RefuseCommandAsync(id, ct) is { } no) return no;
        return await AnswerAsync(await commands.CancelAsync(UserId, id, ct));
    }

    /// <summary>
    /// The signed commands a person's phone may take to towers without internet. Asking records that the phone
    /// has them. Empty for someone who administers no tower.
    /// </summary>
    [HttpPost("carry/collect")]
    public async Task<ActionResult<RemoteCarryDto>> Collect(CancellationToken ct)
    {
        var access = await AccessAsync();
        if (!RemoteDelivery.MayCarry(access)) return new RemoteCarryDto(null, []);
        var (carry, changed) = await delivery.CollectAsync(access, await NameAsync(ct), ct);
        if (carry is null) return StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (changed) await ChangedAsync();
        Response.Headers.CacheControl = "no-store";
        return carry;
    }

    /// <summary>What a phone did with them, and the towers' own signed answers, which alone count.</summary>
    [HttpPost("carry/report")]
    [RequestSizeLimit(64 * 1024)]
    public async Task<ActionResult<RemoteCarryResultDto>> Report(RemoteCarryReportDto report, CancellationToken ct)
    {
        var access = await AccessAsync();
        if (!RemoteDelivery.MayCarry(access)
            && await RefuseAsync(Permit.Hidden, "RemoteCommand", "carry") is { } no)
            return no;

        var sent = report.Answers ?? [];
        var handed = report.Handed ?? [];
        if (sent.Count > RemoteDelivery.MaxReportItems || handed.Count > RemoteDelivery.MaxReportItems)
            return Invalid($"At most {RemoteDelivery.MaxReportItems} of each at once.");
        var answers = new List<(byte[], int)>();
        foreach (var answer in sent)
        {
            if (answer.Frame is not { Length: RemoteWire.AnswerLength * 2 })
                return Invalid("Each answer is a tower's signed answer in hex.");
            try
            {
                answers.Add((Convert.FromHexString(answer.Frame), answer.AgeSeconds));
            }
            catch (FormatException)
            {
                return Invalid("Each answer is a tower's signed answer in hex.");
            }
        }

        var (result, changed) = await delivery.ReportAsync(access, await NameAsync(ct), answers, handed, ct);
        if (result is null) return StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (result.Unverified > 0)
            await Refusals.RecordAsync(HttpContext, "RemoteCommand", "carry", "Unverified answer to a remote command");
        if (changed) await ChangedAsync();
        return result;
    }

    private async Task<string> NameAsync(CancellationToken ct) =>
        await Db.Users.AsNoTracking().Where(u => u.Id == UserId).Select(u => u.DisplayName ?? u.Email)
            .FirstOrDefaultAsync(ct) ?? "Someone";

    [HttpPost("commands/{id:guid}/signature")]
    public async Task<ActionResult<RemoteCommandDto>> Signature(
        Guid id, RemoteSignatureDto upload, CancellationToken ct)
    {
        if (await RefuseCommandAsync(id, ct) is { } no) return no;
        return await AnswerAsync(await commands.AddSignatureAsync(UserId, id, upload, ct));
    }

    /// <summary>Stopping is open to every administrator at once; only the owner lifts it.</summary>
    [HttpPost("freeze")]
    public async Task<IActionResult> Freeze(RemoteFreezeDto request, CancellationToken ct)
    {
        if (request.Frozen)
        {
            if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "RemoteFreeze", null) is { } no)
                return no;
        }
        else if (await RefuseCommandAsync("freeze", ct) is { } refused)
        {
            return refused;
        }

        var outcome = await commands.SetFreezeAsync(UserId, request.Frozen, request.Reason ?? "", ct);
        if (outcome.Error is not null) return Invalid(outcome.Error);
        await ChangedAsync();
        return NoContent();
    }

    private async Task<bool> IsOwnerAsync(EffectiveAccess access, CancellationToken ct) =>
        owner.Is(access, await Db.Users.AsNoTracking().Where(u => u.Id == access.UserId).Select(u => u.Email)
            .FirstOrDefaultAsync(ct));

    private async Task<ActionResult?> RefuseCommandAsync(object? key, CancellationToken ct)
    {
        var access = await AccessAsync();
        if (!await IsOwnerAsync(access, ct))
        {
            await Refusals.RecordAsync(HttpContext, "RemoteCommand", key?.ToString(), "Not the named owner");
            return StatusCode(StatusCodes.Status403Forbidden,
                new { error = "Only River Sentry's named owner may command towers." });
        }
        if (mfa.Satisfies(User)) return null;

        await Refusals.RecordAsync(HttpContext, "RemoteCommand", key?.ToString(), "No second sign-in step");
        return StatusCode(StatusCodes.Status403Forbidden, new { error = RemoteMfaPolicy.Refusal });
    }

    private async Task<ActionResult<T>> AnswerAsync<T>(RemoteOutcome<T> outcome)
    {
        if (outcome.Missing) return NotFound();
        if (outcome.Error is not null) return Invalid(outcome.Error);
        await ChangedAsync();
        return outcome.Value!;
    }

    private async Task ChangedAsync()
    {
        cache.Remove(LiveController.PublicKey);
        cache.Remove(Monitoring.MonitorController.PublicKey);
        await hub.Clients.All.SendAsync(IngestController.ChangedMessage, CancellationToken.None);
    }
}
