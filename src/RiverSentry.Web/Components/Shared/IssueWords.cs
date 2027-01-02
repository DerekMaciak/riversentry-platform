using RiverSentry.Domain.Enums;

namespace RiverSentry.Web.Components.Shared;

/// <summary>How issues and reports are called on screen.</summary>
public static class IssueWords
{
    public static string Status(IssueStatus status) => status == IssueStatus.NotPlanned ? "Not planned" : status.ToString();

    public static string Status(ReportStatus status) => status == ReportStatus.NotPlanned ? "Not planned" : status.ToString();

    public static string Kind(ReportKind kind) => kind == ReportKind.Problem ? "Problem" : "Suggestion";

    public static string Badge(IssueSeverity severity) => severity switch
    {
        IssueSeverity.Critical => "alarm",
        IssueSeverity.High => "fault",
        _ => "plain"
    };
}
