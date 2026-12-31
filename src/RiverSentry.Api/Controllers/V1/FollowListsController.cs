using Microsoft.AspNetCore.Mvc;
using RiverSentry.Api.FollowLists;
using RiverSentry.Api.Remote;
using RiverSentry.Api.Security;
using RiverSentry.Application.Interfaces;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Follow;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>
/// Which towers of other families a family follows. Only River Sentry's administrators and technicians change
/// it, with a second sign-in step; a family's administrators and owners may read theirs.
/// </summary>
[Route("api/v1")]
public sealed class FollowListsController(
    RiverSentryDbContext db, PermissionService permissions, FollowListService lists, FollowDelivery delivery,
    RemoteMfaPolicy mfa) : V1Controller(db, permissions)
{
    private const string Entity = "FollowList";

    private static bool Staff(EffectiveAccess access) => access.IsPlatformAdmin || access.IsPlatformTechnician;

    /// <summary>Every registered tower, for the picker and for the controller to keep for offline use.</summary>
    [HttpGet("follow-lists/directory")]
    public async Task<ActionResult<FollowDirectoryDto>> Directory(bool demo = false, CancellationToken ct = default)
    {
        if (await RefuseStaffAsync("directory") is { } no) return no;
        Response.Headers.CacheControl = "no-store";
        return await lists.DirectoryAsync(demo, ct);
    }

    /// <summary>Which towers set off other families. Staff see all; others see those of their own families.</summary>
    [HttpGet("follow-lists/triggers")]
    public async Task<ActionResult<TriggersDto>> Triggers(CancellationToken ct)
    {
        var access = await AccessAsync();
        Response.Headers.CacheControl = "no-store";
        return await lists.TriggersAsync(
            family => Staff(access) || family is { } id && access.Families.ContainsKey(id), ct);
    }

    [HttpGet("families/{id:guid}/follow-list")]
    public async Task<ActionResult<FollowListViewDto>> Get(Guid id, CancellationToken ct)
    {
        var access = await AccessAsync();
        if (!Staff(access)
            && await RefuseAsync(PermissionService.Family(access, id, AccessRole.Administrator), Entity, id) is { } no)
            return no;
        var view = await lists.ViewAsync(id, Staff(access), Staff(access) && !mfa.Satisfies(User), ct);
        return view is null ? NotFound() : view;
    }

    [HttpPut("families/{id:guid}/follow-list")]
    public async Task<ActionResult<FollowListViewDto>> Save(Guid id, FollowListSaveDto request, CancellationToken ct)
    {
        if (await RefuseChangeAsync(id) is { } no) return no;
        return await AnswerAsync(id, await lists.SaveAsync(UserId, id, request, ct), ct);
    }

    [HttpPost("families/{id:guid}/follow-list/resolve")]
    public async Task<ActionResult<FollowListViewDto>> Resolve(Guid id, FollowResolveDto request, CancellationToken ct)
    {
        if (await RefuseChangeAsync(id) is { } no) return no;
        return await AnswerAsync(id, await lists.ResolveAsync(UserId, id, request, ct), ct);
    }

    /// <summary>A technician's phone says what a tower's list became on site. It never changes the list here.</summary>
    [HttpPost("follow-lists/field-report")]
    [RequestSizeLimit(32 * 1024)]
    public async Task<IActionResult> FieldReport(FollowFieldReportDto report, CancellationToken ct)
    {
        if (await RefuseStaffAsync("field-report") is { } no) return no;
        var outcome = await lists.FieldReportAsync(UserId, report, ct);
        if (outcome.Missing) return NotFound(new { error = "No registered tower has that node number." });
        if (outcome.Stale) return Clash(outcome.Error!);
        return outcome.Error is null ? NoContent() : Invalid(outcome.Error);
    }

    [HttpPost("follow-lists/carry/collect")]
    public async Task<ActionResult<FollowCarryDto>> Collect(CancellationToken ct)
    {
        var access = await AccessAsync();
        if (!RemoteDelivery.MayCarry(access)) return new FollowCarryDto(null, []);
        var carry = await delivery.CollectAsync(Carries(access), ct);
        if (carry is null) return StatusCode(StatusCodes.Status503ServiceUnavailable);
        Response.Headers.CacheControl = "no-store";
        return carry;
    }

    /// <summary>The towers' own signed reports, which alone count, and what the phone gave them.</summary>
    [HttpPost("follow-lists/carry/report")]
    [RequestSizeLimit(256 * 1024)]
    public async Task<ActionResult<FollowCarryResultDto>> Report(FollowCarryReportDto report, CancellationToken ct)
    {
        var access = await AccessAsync();
        if (!RemoteDelivery.MayCarry(access) && await RefuseAsync(Permit.Hidden, Entity, "carry") is { } no)
            return no;

        var sent = report.Reports ?? [];
        var handed = report.Handed ?? [];
        if (sent.Count > 4 * FollowDelivery.MaxReportItems || handed.Count > FollowDelivery.MaxReportItems)
            return Invalid("Too many at once.");
        var frames = new List<(byte[], TimeSpan)>();
        var longest = 2 * FollowWire.ReportFrameLength(FollowWire.MaxReportEntries);
        foreach (var item in sent)
        {
            if (item.Frame is not { } hex || hex.Length > longest) return Invalid("Each report is hex.");
            try
            {
                frames.Add((Convert.FromHexString(hex), TimeSpan.FromSeconds(Math.Max(0, item.AgeSeconds))));
            }
            catch (FormatException)
            {
                return Invalid("Each report is hex.");
            }
        }

        var taken = await delivery.TakeAsync(frames, ct);
        await delivery.HandedAsync(Carries(access), handed, ct);
        if (!await delivery.SaveAsync(ct)) return StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (taken.Unverified > 0)
            await Refusals.RecordAsync(HttpContext, Entity, "carry", "Unverified follow-list report");
        return new FollowCarryResultDto(taken.Accepted, taken.Unverified);
    }

    private static Func<Guid, bool> Carries(EffectiveAccess access) => tower =>
        Staff(access) || access.Devices.TryGetValue(tower, out var d) && d.Role >= AccessRole.Administrator;

    private async Task<ActionResult?> RefuseStaffAsync(object key) =>
        await RefuseAsync(Staff(await AccessAsync()) ? Permit.Allowed : Permit.Denied, Entity, key);

    private async Task<ActionResult?> RefuseChangeAsync(Guid family)
    {
        if (await RefuseStaffAsync(family) is { } no) return no;
        if (mfa.Satisfies(User)) return null;

        await Refusals.RecordAsync(HttpContext, Entity, family.ToString(), "No second sign-in step");
        return StatusCode(StatusCodes.Status403Forbidden, new { error = RemoteMfaPolicy.Refusal });
    }

    private async Task<ActionResult<FollowListViewDto>> AnswerAsync(Guid family, FollowOutcome outcome, CancellationToken ct)
    {
        if (outcome.Missing) return NotFound();
        if (outcome.Stale) return Clash(outcome.Error!);
        if (outcome.Error is not null) return Invalid(outcome.Error);
        return (await lists.ViewAsync(family, true, false, ct))!;
    }
}
