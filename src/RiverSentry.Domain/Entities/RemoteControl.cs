namespace RiverSentry.Domain.Entities;

public enum RemoteCommandStatus : byte
{
    /// <summary>Saved. No tower or carrier has collected it.</summary>
    Requested = 1,

    /// <summary>Handed to a tower to apply or carry. Not done.</summary>
    Sent = 2,

    /// <summary>The target tower's signed answer says so.</summary>
    Confirmed = 3,

    /// <summary>The target tower's signed answer says no.</summary>
    Refused = 4,

    /// <summary>No signed answer within its window. If it was sent, the tower may still have applied it.</summary>
    Expired = 5,

    Cancelled = 6
}

/// <summary>One command to one tower. A family action makes one for each tower, under one batch.</summary>
public class RemoteCommand
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public Guid DeviceId { get; set; }

    /// <summary>The family at the time, or the tower itself: what the mass-disable limit counts.</summary>
    public Guid ScopeId { get; set; }

    public byte Action { get; set; }

    /// <summary>1, or 2 for the part of a permanent disable that needs the second signature.</summary>
    public byte Stage { get; set; } = 1;

    public byte ReasonCode { get; set; }
    public string Reason { get; set; } = string.Empty;
    public byte Parameter { get; set; }

    /// <summary>"origin:sequence" pairs, comma separated; alarm off only.</summary>
    public string? Incidents { get; set; }

    /// <summary>Only drills were running: not counted against the daily limit of silences.</summary>
    public bool Drill { get; set; }

    public Guid RequestedByUserId { get; set; }
    public DateTime RequestedAt { get; set; }

    /// <summary>Null: kept until delivered or cancelled.</summary>
    public DateTime? ExpiresAt { get; set; }

    public long Node { get; set; }
    public byte[] KeyId { get; set; } = [];
    public long Number { get; set; }

    public byte[]? PermanentSignature { get; set; }
    public byte[]? PermanentCertificate { get; set; }

    /// <summary>The newest signed frame, sent until it is answered or its deadline passes.</summary>
    public byte[]? Frame { get; set; }

    public long FrameBoot { get; set; }
    public long FrameDeadline { get; set; }

    public RemoteCommandStatus Status { get; set; }
    public DateTime? SentAt { get; set; }

    /// <summary>The tower that last collected it: the target, or one carrying it over radio.</summary>
    public Guid? SentViaDeviceId { get; set; }

    /// <summary>The person whose phone last collected it to carry it to a tower.</summary>
    public Guid? CarriedByUserId { get; set; }

    /// <summary>When a phone first collected it. Null when no phone holds it.</summary>
    public DateTime? CarriedAt { get; set; }

    /// <summary>When a phone said it gave it to a tower. The phone's word, not the tower's.</summary>
    public DateTime? HandedAt { get; set; }

    public byte? Result { get; set; }
    public DateTime? AnsweredAt { get; set; }
    public string? Note { get; set; }
    public byte[] Version { get; set; } = [];

    public Device Device { get; set; } = null!;
}

/// <summary>What a tower's signed answers have last said about itself.</summary>
public class RemoteTowerState
{
    public Guid DeviceId { get; set; }
    public byte[] KeyId { get; set; } = [];
    public long Boot { get; set; }
    public long Uptime { get; set; }

    /// <summary>When the newest answer that moved this on arrived.</summary>
    public DateTime ReportedAt { get; set; }

    public long DisableMark { get; set; }
    public long AlarmMark { get; set; }
    public int CommandSerial { get; set; }
    public int PermanentSerial { get; set; }
    public bool PermanentPending { get; set; }
    public bool StoreFault { get; set; }
    public int BadSignatures { get; set; }

    /// <summary>When this tower last asked for commands itself. A tower that does not is reached by radio.</summary>
    public DateTime? PolledAt { get; set; }

    public byte[] Version { get; set; } = [];
    public Device Device { get; set; } = null!;
}

/// <summary>One line of a tower's remote-control history. Never changed.</summary>
public class RemoteEvent
{
    public Guid Id { get; set; }
    public Guid DeviceId { get; set; }
    public Guid? CommandId { get; set; }
    public DateTime At { get; set; }
    public string What { get; set; } = string.Empty;
    public string? Detail { get; set; }
    public Guid? ByUserId { get; set; }
    public Device Device { get; set; } = null!;
}

/// <summary>One row: whether an administrator has stopped all signing except enable.</summary>
public class RemoteFreeze
{
    public int Id { get; set; }
    public bool Frozen { get; set; }
    public Guid? ByUserId { get; set; }
    public DateTime? At { get; set; }
    public string? Reason { get; set; }
}
