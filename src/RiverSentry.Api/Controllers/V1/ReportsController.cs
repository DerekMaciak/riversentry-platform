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

/// <summary>
/// Problems and suggestions from signed-in people. Each sees only their own; River Sentry administrators see
/// all and answer. Not a way to ask for help in an emergency.
/// </summary>
[Route("api/v1/reports")]
public sealed class ReportsController(RiverSentryDbContext db, PermissionService permissions)
    : V1Controller(db, permissions)
{
    private const int Listed = 100;

    [HttpPost]
    [RequestSizeLimit(16 * 1024)]
    public async Task<ActionResult<MyReportDto>> Send(NewReportRequest request, CancellationToken ct)
    {
        if (!Enum.IsDefined(request.Kind)) return Invalid("Choose a problem or a suggestion.");
        if (Blank(request.Text) is not { Length: >= 3 } text) return Invalid("Describe it in a few words.");

        var user = UserId;
        var now = DateTime.UtcNow;
        var day = now.AddDays(-1);
        var hour = now.AddHours(-1);
        var recent = await Db.UserReports.AsNoTracking().Where(r => r.UserId == user && r.CreatedAt > day)
            .Select(r => r.CreatedAt).ToListAsync(ct);
        if (recent.Count >= ReportLimits.PerDay || recent.Count(at => at > hour) >= ReportLimits.PerHour)
            return StatusCode(StatusCodes.Status429TooManyRequests,
                new { error = "You have sent several reports. Wait a while before sending another." });

        var page = Blank(Scrubber.Path(Blank(request.Page), ReportLimits.Page - 1));
        var report = new UserReport
        {
            Id = Guid.CreateVersion7(), UserId = user, Kind = request.Kind, Status = ReportStatus.Received,
            Text = text, Page = page, Reference = ErrorReference.Clean(request.Reference), CreatedAt = now
        };
        Db.UserReports.Add(report);
        await Db.SaveChangesAsync(ct);
        return Own(report);
    }

    [HttpGet("mine")]
    public async Task<ActionResult<IReadOnlyList<MyReportDto>>> Mine(CancellationToken ct)
    {
        var user = UserId;
        var rows = await Db.UserReports.AsNoTracking().Where(r => r.UserId == user)
            .OrderByDescending(r => r.CreatedAt).Take(Listed).ToListAsync(ct);
        return rows.Select(Own).ToList();
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ReportDto>>> All([FromQuery] ReportStatus? status, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "UserReport", null) is { } no)
            return no;

        var reports = Db.UserReports.AsNoTracking();
        reports = status is { } asked ? reports.Where(r => r.Status == asked)
            : reports.Where(r => r.Status == ReportStatus.Received || r.Status == ReportStatus.Planned);
        var rows = await reports.OrderByDescending(r => r.CreatedAt).Take(Listed).ToListAsync(ct);
        var by = rows.Select(r => r.UserId).Distinct().ToList();
        var names = await Db.Users.AsNoTracking().Where(u => by.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => Blank(u.DisplayName) ?? SignedInName(u.Email), ct);

        return rows.Select(r => new ReportDto(r.Id, names.GetValueOrDefault(r.UserId), r.Kind, r.Status, r.Text,
            r.Page, r.Reference, r.Reply, ReportedState.AsUtc(r.CreatedAt), Utc(r.UpdatedAt))).ToList();
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Change(Guid id, ReportChangeRequest request, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "UserReport", id) is { } no)
            return no;
        if (!Enum.IsDefined(request.Status)) return Invalid("Unknown status.");

        var report = await Db.UserReports.SingleOrDefaultAsync(r => r.Id == id, ct);
        if (report is null) return NotFound();
        report.Status = request.Status;
        report.Reply = Blank(request.Reply);
        report.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("{id:guid}/bundle")]
    public async Task<ActionResult<IssueBundleDto>> Bundle(Guid id, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "UserReport", id) is { } no)
            return no;
        var report = await Db.UserReports.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct);
        return report is null ? NotFound() : new IssueBundleDto(IssueBundle.For(report));
    }

    private static string? SignedInName(string email) => Security.SignedInUserMiddleware.RealEmail(email);

    private static DateTime? Utc(DateTime? at) => at is { } value ? ReportedState.AsUtc(value) : null;

    private static MyReportDto Own(UserReport r) => new(
        r.Id, r.Kind, r.Status, r.Text, r.Page, r.Reference, r.Reply, ReportedState.AsUtc(r.CreatedAt),
        Utc(r.UpdatedAt));
}
