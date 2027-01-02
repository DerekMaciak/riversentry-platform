using System.ComponentModel.DataAnnotations;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Contracts.DTOs.V1;

/// <summary>Errors a service sends to be grouped into issues. The API scrubs them again.</summary>
public sealed record ErrorBatchDto(IReadOnlyList<ErrorItemDto> Errors);

public sealed record ErrorItemDto(
    string App, string ExceptionType, string Message, string? Stack, string Operation, string Version,
    string Reference, int Count, DateTime FirstAt, DateTime LastAt);

public sealed record IssueDto(
    Guid Id, string App, IssueSeverity Severity, IssueStatus Status, string ExceptionType, string Message,
    string Operation, long Count, DateTime FirstSeenAt, DateTime LastSeenAt, string FirstVersion, string LastVersion);

public sealed record IssueOccurrenceDto(DateTime At, string Reference, string Version);

public sealed record IssueEntryDto(DateTime At, string? By, string Kind, string Text);

public sealed record IssueDetailDto(
    IssueDto Issue, string? Stack, IReadOnlyList<IssueOccurrenceDto> Occurrences, IReadOnlyList<IssueEntryDto> History);

public sealed record IssueChangeRequest(IssueStatus? Status, IssueSeverity? Severity);

public sealed record IssueNoteRequest([Required, StringLength(2000)] string Text);

/// <summary>A scrubbed description to paste into a coding assistant.</summary>
public sealed record IssueBundleDto(string Text);

public sealed record NewReportRequest(
    ReportKind Kind, [Required, StringLength(ReportLimits.Text, MinimumLength = 3)] string Text,
    [StringLength(ReportLimits.Page)] string? Page, [StringLength(ReportLimits.Reference)] string? Reference);

public static class ReportLimits
{
    public const int Text = 2000;
    public const int Reply = 2000;
    public const int Page = 200;
    public const int Reference = 32;
    public const int PerHour = 5;
    public const int PerDay = 20;
}

/// <summary>A report as its sender sees it.</summary>
public sealed record MyReportDto(
    Guid Id, ReportKind Kind, ReportStatus Status, string Text, string? Page, string? Reference, string? Reply,
    DateTime CreatedAt, DateTime? UpdatedAt);

/// <summary>A report as River Sentry sees it.</summary>
public sealed record ReportDto(
    Guid Id, string? By, ReportKind Kind, ReportStatus Status, string Text, string? Page, string? Reference,
    string? Reply, DateTime CreatedAt, DateTime? UpdatedAt);

public sealed record ReportChangeRequest(ReportStatus Status, [StringLength(ReportLimits.Reply)] string? Reply);
