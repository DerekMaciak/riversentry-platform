using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Issues;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Diagnostics;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>The software's own errors, for River Sentry administrators.</summary>
[Route("api/v1/issues")]
public sealed class IssuesController(RiverSentryDbContext db, PermissionService permissions)
    : V1Controller(db, permissions)
{
    public const int PageSize = 100;

    private async Task<ActionResult?> AdminOnlyAsync(Guid? id = null) =>
        await RefuseAsync(PermissionService.Platform(await AccessAsync()), "Issue", id);

    /// <summary>Open ones unless a status is asked for; the most serious first, then the most recent.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<IssueDto>>> List(
        [FromQuery] IssueStatus? status, [FromQuery] string? reference, CancellationToken ct)
    {
        if (await AdminOnlyAsync() is { } no) return no;

        var issues = Db.Issues.AsNoTracking();
        if (ErrorReference.Clean(reference) is { } wanted)
            issues = issues.Where(i => Db.IssueOccurrences.Any(o => o.IssueId == i.Id && o.Reference == wanted));
        else if (status is { } asked)
            issues = issues.Where(i => i.Status == asked);
        else
            issues = issues.Where(i => i.Status == IssueStatus.New || i.Status == IssueStatus.Fixing);

        var rows = await issues.OrderBy(i => i.Severity).ThenByDescending(i => i.LastSeenAt)
            .Take(PageSize).ToListAsync(ct);
        return rows.Select(Shown).ToList();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<IssueDetailDto>> Get(Guid id, CancellationToken ct)
    {
        if (await AdminOnlyAsync(id) is { } no) return no;
        var issue = await Db.Issues.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, ct);
        if (issue is null) return NotFound();

        var occurrences = await OccurrencesAsync(id, ct);
        var history = await HistoryAsync(id, ct);
        var users = history.Select(h => h.UserId).OfType<Guid>().Distinct().ToList();
        var names = await Db.Users.AsNoTracking().Where(u => users.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => Blank(u.DisplayName) ?? Blank(u.Email), ct);

        return new IssueDetailDto(Shown(issue), issue.Stack,
            occurrences.Select(o => new IssueOccurrenceDto(ReportedState.AsUtc(o.At), o.Reference, o.Version)).ToList(),
            history.Select(h => new IssueEntryDto(ReportedState.AsUtc(h.At),
                h.UserId is { } user ? names.GetValueOrDefault(user) : null, h.Kind, h.Text)).ToList());
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Change(Guid id, IssueChangeRequest request, CancellationToken ct)
    {
        if (await AdminOnlyAsync(id) is { } no) return no;
        var issue = await Db.Issues.SingleOrDefaultAsync(i => i.Id == id, ct);
        if (issue is null) return NotFound();

        if (request.Status is { } status && status != issue.Status)
        {
            if (!Enum.IsDefined(status)) return Invalid("Unknown status.");
            Add(id, IssueEntry.StatusChanged, $"Status: {issue.Status} to {status}.");
            issue.Status = status;
        }

        if (request.Severity is { } severity && severity != issue.Severity)
        {
            if (!Enum.IsDefined(severity)) return Invalid("Unknown severity.");
            Add(id, IssueEntry.SeverityChanged, $"Severity: {issue.Severity} to {severity}.");
            issue.Severity = severity;
        }

        await Db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/notes")]
    public async Task<IActionResult> AddNote(Guid id, IssueNoteRequest request, CancellationToken ct)
    {
        if (await AdminOnlyAsync(id) is { } no) return no;
        if (Blank(request.Text) is not { } text) return Invalid("Write the note.");
        if (!await Db.Issues.AnyAsync(i => i.Id == id, ct)) return NotFound();

        Add(id, IssueEntry.Note, text);
        await Db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("{id:guid}/bundle")]
    public async Task<ActionResult<IssueBundleDto>> Bundle(Guid id, CancellationToken ct)
    {
        if (await AdminOnlyAsync(id) is { } no) return no;
        var issue = await Db.Issues.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, ct);
        if (issue is null) return NotFound();
        return new IssueBundleDto(IssueBundle.For(issue, await OccurrencesAsync(id, ct), await HistoryAsync(id, ct)));
    }

    private Task<List<IssueOccurrence>> OccurrencesAsync(Guid id, CancellationToken ct) =>
        Db.IssueOccurrences.AsNoTracking().Where(o => o.IssueId == id).OrderByDescending(o => o.At).ToListAsync(ct);

    private Task<List<IssueEntry>> HistoryAsync(Guid id, CancellationToken ct) =>
        Db.IssueEntries.AsNoTracking().Where(h => h.IssueId == id).OrderByDescending(h => h.At).Take(200).ToListAsync(ct);

    private void Add(Guid issue, string kind, string text) => Db.IssueEntries.Add(new IssueEntry
    {
        Id = Guid.CreateVersion7(), IssueId = issue, At = DateTime.UtcNow, UserId = UserId, Kind = kind, Text = text
    });

    private static IssueDto Shown(Issue i) => new(
        i.Id, i.App, i.Severity, i.Status, i.ExceptionType, i.Message, i.Operation, i.Count,
        ReportedState.AsUtc(i.FirstSeenAt), ReportedState.AsUtc(i.LastSeenAt), i.FirstVersion, i.LastVersion);
}
