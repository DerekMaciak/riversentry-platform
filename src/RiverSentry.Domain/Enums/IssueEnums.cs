using System.Text.Json.Serialization;

namespace RiverSentry.Domain.Enums;

/// <summary>
/// Critical: an alarm not delivered or shown, the site or database down, a wrong tower status.
/// High: commands or sign-in failing. Everything else is normal.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<IssueSeverity>))]
public enum IssueSeverity { Critical, High, Normal }

[JsonConverter(typeof(JsonStringEnumConverter<IssueStatus>))]
public enum IssueStatus { New, Fixing, Fixed, NotPlanned }

[JsonConverter(typeof(JsonStringEnumConverter<ReportKind>))]
public enum ReportKind { Problem, Suggestion }

[JsonConverter(typeof(JsonStringEnumConverter<ReportStatus>))]
public enum ReportStatus { Received, Planned, Fixed, NotPlanned }
