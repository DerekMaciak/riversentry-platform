namespace RiverSentry.Domain.Entities;

/// <summary>What a licensed client may read. Stored as a number: never renumber.</summary>
[Flags]
public enum LicenceScope
{
    None = 0,
    Status = 1,
    Health = 2,
    Alarms = 4
}

/// <summary>An outside customer's system. Never deleted: revoking keeps the history.</summary>
public class ApiClient
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public LicenceScope Scopes { get; set; }
    public int RequestsPerMinute { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public Guid? RevokedByUserId { get; set; }

    public ICollection<ApiClientKey> Keys { get; set; } = new List<ApiClientKey>();
    public ICollection<ApiClientGrant> Grants { get; set; } = new List<ApiClientGrant>();

    public bool IsActive(DateTime nowUtc) => RevokedAt is null && ExpiresAt > nowUtc;
}

/// <summary>Only a hash of the secret is stored; the key is shown once.</summary>
public class ApiClientKey
{
    public Guid Id { get; set; }
    public Guid ClientId { get; set; }
    public string SecretHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public ApiClient Client { get; set; } = null!;
}

/// <summary>One area or one family the client may read (a database constraint enforces "one").</summary>
public class ApiClientGrant
{
    public Guid Id { get; set; }
    public Guid ClientId { get; set; }
    public Guid? AreaId { get; set; }
    public Guid? FamilyId { get; set; }
    public ApiClient Client { get; set; } = null!;
    public Area? Area { get; set; }
    public Family? Family { get; set; }
}

/// <summary>
/// One change of a tower's alarm, as licensed clients are told of it. Written once, never changed.
/// <see cref="Version"/> is the polling cursor.
/// </summary>
public class LicensedEvent
{
    public const byte Started = 1;
    public const byte Ended = 2;

    public Guid Id { get; set; }
    public byte[] Version { get; set; } = [];
    public byte Type { get; set; }
    public Guid IncidentId { get; set; }
    public Guid DeviceId { get; set; }

    /// <summary>The tower's family and visibility when this was written; both must still allow it.</summary>
    public Guid? FamilyId { get; set; }

    /// <summary>Whether the tower's own signature backed the change.</summary>
    public bool Verified { get; set; }

    public bool WasPublic { get; set; }
    public byte AlarmKind { get; set; }
    public byte Reality { get; set; }
    public byte Cause { get; set; }
    public DateTime StartedAt { get; set; }

    /// <summary>False when the tower had no clock: the time is when the platform heard of it.</summary>
    public bool StartedByTowerClock { get; set; }

    public DateTime? EndedAt { get; set; }

    /// <summary>Ended because a later measured report showed no alarm; no "off" event had arrived.</summary>
    public bool EndedByReport { get; set; }

    public DateTime RecordedAt { get; set; }
    public Device Device { get; set; } = null!;
}

public class Webhook
{
    public Guid Id { get; set; }
    public Guid ClientId { get; set; }
    public string Url { get; set; } = string.Empty;

    /// <summary>The signing secret, encrypted with the server's data protection keys.</summary>
    public string SecretProtected { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    public bool Enabled { get; set; }
    public DateTime? DisabledAt { get; set; }
    public string? DisabledReason { get; set; }
    public int ConsecutiveFailures { get; set; }

    /// <summary>Events up to this cursor have been queued for this webhook.</summary>
    public long QueuedUpTo { get; set; }

    public byte[] Version { get; set; } = [];
    public ApiClient Client { get; set; } = null!;
}

public enum DeliveryStatus : byte
{
    Pending = 0,
    Delivered = 1,
    Failed = 2,
    Cancelled = 3,
    Expired = 4
}

/// <summary>One event to one webhook: the delivery log.</summary>
public class WebhookDelivery
{
    public Guid Id { get; set; }
    public Guid WebhookId { get; set; }
    public Guid EventId { get; set; }
    public DeliveryStatus Status { get; set; }
    public int Attempts { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime NextAttemptAt { get; set; }
    public DateTime? LastAttemptAt { get; set; }
    public int? LastStatusCode { get; set; }
    public string? LastError { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public Webhook Webhook { get; set; } = null!;
    public LicensedEvent Event { get; set; } = null!;
}
