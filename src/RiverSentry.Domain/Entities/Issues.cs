using RiverSentry.Domain.Enums;

namespace RiverSentry.Domain.Entities;

/// <summary>
/// One software fault, however often it happened. Reported by the website, the API and other services
/// (never by a tower: equipment faults belong to tower monitoring). Holds no personal data or secrets.
/// </summary>
public class Issue
{
    public Guid Id { get; set; }

    /// <summary>What makes two errors the same one.</summary>
    public string Fingerprint { get; set; } = string.Empty;

    public string App { get; set; } = string.Empty;
    public IssueSeverity Severity { get; set; }
    public IssueStatus Status { get; set; }
    public string ExceptionType { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;

    /// <summary>The route or the part of the program.</summary>
    public string Operation { get; set; } = string.Empty;

    public string? Stack { get; set; }
    public long Count { get; set; }
    public DateTime FirstSeenAt { get; set; }
    public DateTime LastSeenAt { get; set; }
    public string FirstVersion { get; set; } = string.Empty;
    public string LastVersion { get; set; } = string.Empty;
}

/// <summary>A recent occurrence, so that a reference shown to a person can be found.</summary>
public class IssueOccurrence
{
    public Guid Id { get; set; }
    public Guid IssueId { get; set; }
    public DateTime At { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
}

/// <summary>The history of an issue, and its notes.</summary>
public class IssueEntry
{
    public const string Created = "created";
    public const string Reopened = "reopened";
    public const string StatusChanged = "status";
    public const string SeverityChanged = "severity";
    public const string Note = "note";

    public Guid Id { get; set; }
    public Guid IssueId { get; set; }
    public DateTime At { get; set; }

    /// <summary>Null for what the system did itself.</summary>
    public Guid? UserId { get; set; }

    public string Kind { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}

/// <summary>A problem or a suggestion a signed-in person sent.</summary>
public class UserReport
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public ReportKind Kind { get; set; }
    public ReportStatus Status { get; set; }
    public string Text { get; set; } = string.Empty;

    /// <summary>The page it was sent from, without its query.</summary>
    public string? Page { get; set; }

    public string? Reference { get; set; }
    public string? Reply { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
