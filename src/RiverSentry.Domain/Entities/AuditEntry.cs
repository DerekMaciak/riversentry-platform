using RiverSentry.Domain.Enums;

namespace RiverSentry.Domain.Entities;

/// <summary>One line of the append-only audit log.</summary>
public class AuditEntry
{
    public Guid Id { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public ActorType ActorType { get; set; }
    public string? ActorId { get; set; }

    /// <summary>"Created", "Updated", "Deleted", or the name of a refused action.</summary>
    public string Action { get; set; } = string.Empty;
    public AuditOutcome Outcome { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public string? EntityKey { get; set; }

    /// <summary>JSON of the changed properties before and after. Secrets are never recorded.</summary>
    public string? OldValues { get; set; }
    public string? NewValues { get; set; }

    /// <summary>Where the change came from, for example "startup seed" or "POST /api/maintenance".</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>Why an attempt was refused.</summary>
    public string? Reason { get; set; }
}
