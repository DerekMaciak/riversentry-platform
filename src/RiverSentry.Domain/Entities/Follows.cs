namespace RiverSentry.Domain.Entities;

// Which towers of other families a family follows (docs/follow-lists.md). Not the person-level Follow, which
// is who is notified.

/// <summary>A family's master follow list. None until somebody saves one.</summary>
public class FollowList
{
    public Guid FamilyId { get; set; }

    /// <summary>Raised by every saved change or decision; towers refuse an older one.</summary>
    public long ListVersion { get; set; }

    public DateTime UpdatedAt { get; set; }
    public Guid UpdatedByUserId { get; set; }
    public byte[] Version { get; set; } = [];
    public Family Family { get; set; } = null!;
}

/// <summary>
/// One followed tower. It keeps its own copy of the node, key and name, and has no foreign key to the tower:
/// a source that is replaced, revoked or removed stays listed and is shown as needing attention.
/// </summary>
public class FollowEntry
{
    public Guid Id { get; set; }
    public Guid FamilyId { get; set; }
    public Guid SourceDeviceId { get; set; }
    public long Node { get; set; }
    public byte[] PublicKey { get; set; } = [];
    public byte[] KeyId { get; set; } = [];
    public string Name { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public DateTime AddedAt { get; set; }
    public Guid AddedByUserId { get; set; }

    /// <summary>When a tower of this family last checked a signed message from the source.</summary>
    public DateTime? PathConfirmedAt { get; set; }

    public Guid? PathConfirmedByDeviceId { get; set; }

    /// <summary>When a tower of this family last asked the source to answer and heard nothing.</summary>
    public DateTime? NoAnswerAt { get; set; }

    public FollowList List { get; set; } = null!;
}

/// <summary>What one following tower has said, and been told, about the list it holds.</summary>
public class FollowTowerState
{
    public Guid DeviceId { get; set; }

    // From the tower's signed reports. ReportedAt is null until one has verified.
    public byte[] KeyId { get; set; } = [];
    public long Boot { get; set; }
    public long Uptime { get; set; }
    public DateTime? ReportedAt { get; set; }
    public byte Origin { get; set; }
    public long AcceptedVersion { get; set; }
    public byte Result { get; set; }
    public byte[] Digest { get; set; } = [];
    public int Count { get; set; }

    /// <summary>The entries of the list with <see cref="Digest"/>, as far as its pages have arrived (JSON).</summary>
    public string EntriesJson { get; set; } = "[]";

    public long StagingVersion { get; set; }
    public int StagingNext { get; set; }

    // Delivery through a phone.
    public long CarriedVersion { get; set; }
    public DateTime? CarriedAt { get; set; }
    public DateTime? HandedAt { get; set; }

    /// <summary>A change made on site, as the technician's phone told it. Not the tower's signature.</summary>
    public string? FieldEntriesJson { get; set; }

    public DateTime? FieldChangedAt { get; set; }
    public Guid? FieldByUserId { get; set; }

    /// <summary>The list on the tower that a person has decided the platform's may replace.</summary>
    public byte[]? ReplaceDigest { get; set; }

    public byte[] Version { get; set; } = [];
    public Device Device { get; set; } = null!;
}
