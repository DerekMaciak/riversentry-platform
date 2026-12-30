namespace RiverSentry.Domain.Entities;

/// <summary>What a follower wants to be told about.</summary>
[Flags]
public enum FollowEvents
{
    None = 0,
    Alarm = 1,
    AlarmEnded = 2,
    Drill = 4,
    Fault = 8,
    Connection = 16,
    Disarmed = 32,
    Default = Alarm | AlarmEnded | Fault | Connection | Disarmed,
    All = Default | Drill
}

/// <summary>One user following exactly one tower, family or area (a database constraint enforces this).</summary>
public class Follow
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? DeviceId { get; set; }
    public Guid? FamilyId { get; set; }
    public Guid? AreaId { get; set; }
    public FollowEvents Events { get; set; } = FollowEvents.Default;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public AppUser User { get; set; } = null!;
    public Device? Device { get; set; }
    public Family? Family { get; set; }
    public Area? Area { get; set; }
}

public enum NotificationKind : byte
{
    Alarm = 1, Drill, AlarmEnded, DrillEnded, NotHeard, HeardAgain, Fault, FaultCleared, Disarmed, Armed,
    RemoteRequested, RemoteDisabled, RemoteEnabled, RemoteSilenced, RemoteProblem
}

/// <summary>One line of a person's inbox. It is written once; only <see cref="ReadAt"/> changes.</summary>
public class UserNotification
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid DeviceId { get; set; }
    public NotificationKind Kind { get; set; }

    /// <summary>The incident or old alert this is about, when it is about one.</summary>
    public Guid? SubjectId { get; set; }

    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;

    /// <summary>False only for someone who is told about verification, when the tower did not sign it.</summary>
    public bool? Verified { get; set; }

    public DateTime OccurredAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ReadAt { get; set; }

    /// <summary>
    /// Not shown: the person did not ask for this kind. Kept so that the next alarm is told as a new one.
    /// </summary>
    public bool Muted { get; set; }

    /// <summary>Unique per user, so that looking twice tells once.</summary>
    public string DedupKey { get; set; } = string.Empty;

    public AppUser User { get; set; } = null!;
    public Device Device { get; set; } = null!;
}

/// <summary>What was last seen of a reporting tower, so that a change can be told from a repeat.</summary>
public class TowerWatch
{
    public Guid DeviceId { get; set; }

    /// <summary>Nothing heard for longer than a report stays current.</summary>
    public bool Silent { get; set; }

    public long FaultMask { get; set; }
    public bool Disarmed { get; set; }

    /// <summary>Counts changes, to name each one once.</summary>
    public int Changes { get; set; }

    public byte[] Version { get; set; } = [];
    public Device Device { get; set; } = null!;
}

public enum TowerHistoryKind : byte { Offline = 1, Online, FaultRaised, FaultCleared }

/// <summary>Things the cloud itself noticed about a tower. Towers do not record these.</summary>
public class TowerHistory
{
    public Guid Id { get; set; }
    public Guid DeviceId { get; set; }
    public TowerHistoryKind Kind { get; set; }
    public DateTime At { get; set; }
    public long FaultMask { get; set; }
    public Device Device { get; set; } = null!;
}
