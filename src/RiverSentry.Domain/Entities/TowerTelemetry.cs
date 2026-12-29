namespace RiverSentry.Domain.Entities;

/// <summary>A tower's upload key. Only a hash of the secret is stored; the key itself is shown once.</summary>
public class TowerKey
{
    public Guid Id { get; set; }
    public Guid DeviceId { get; set; }
    public string SecretHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTime? RevokedAt { get; set; }
    public Guid? RevokedByUserId { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public Device Device { get; set; } = null!;
}

/// <summary>
/// One event as the tower wrote it. Never changed. Firmware numbers (tower id, sequence) are unsigned 32-bit,
/// held as long.
/// </summary>
public class TowerEvent
{
    public Guid Id { get; set; }
    public Guid DeviceId { get; set; }
    public long LogId { get; set; }
    public long Sequence { get; set; }

    /// <summary>Hash of the record's content, so a repeat is told from a reused number.</summary>
    public string Fingerprint { get; set; } = string.Empty;

    public byte[] Record { get; set; } = [];
    public byte Type { get; set; }
    public byte AlarmKind { get; set; }
    public byte Cause { get; set; }
    public byte Reality { get; set; }
    public long IncidentNode { get; set; }
    public long IncidentSequence { get; set; }
    public long ReceivedFromNode { get; set; }
    public int Hops { get; set; }
    public int PhoneSession { get; set; }

    /// <summary>The tower's clock; null when it had none that can be believed.</summary>
    public DateTime? OccurredAt { get; set; }

    public DateTime ReceivedAt { get; set; }

    /// <summary>The tower that carried it to the cloud.</summary>
    public Guid GatewayDeviceId { get; set; }

    public byte[]? Signature { get; set; }
    public byte[]? SignatureKeyId { get; set; }

    /// <summary>A <c>Verification</c> number; 0 = unsigned.</summary>
    public byte Verification { get; set; }

    /// <summary>Verified, but dated after the time its key is said to have been compromised.</summary>
    public bool NeedsReview { get; set; }

    public Device Device { get; set; } = null!;
}

/// <summary>How far the cloud has got with one tower's event log: the receipt.</summary>
public class TowerLog
{
    public Guid Id { get; set; }
    public Guid DeviceId { get; set; }
    public long LogId { get; set; }

    /// <summary>Everything up to here is saved, or the tower said it no longer has it.</summary>
    public long SavedUpTo { get; set; }

    /// <summary>Highest number seen or claimed.</summary>
    public long Newest { get; set; }

    /// <summary>Events that were gone before they reached the cloud.</summary>
    public long LostCount { get; set; }

    /// <summary>Numbers that arrived again with different content.</summary>
    public int ReusedCount { get; set; }

    public DateTime UpdatedAt { get; set; }
    public Guid GatewayDeviceId { get; set; }
    public byte[] Version { get; set; } = [];
    public Device Device { get; set; } = null!;
}

/// <summary>A measured state of a tower. A voltage or input that was not measured is null.</summary>
public class TowerReport
{
    public Guid Id { get; set; }
    public Guid DeviceId { get; set; }
    public DateTime MeasuredAt { get; set; }
    public DateTime ReceivedAt { get; set; }
    public Guid GatewayDeviceId { get; set; }
    public long LogId { get; set; }

    /// <summary>The newest event number when this was measured; 0 = not given.</summary>
    public long NewestSequence { get; set; }

    public byte State { get; set; }
    public byte? WaterInputs { get; set; }
    public double? BatteryVolts { get; set; }
    public double? DcVolts { get; set; }
    public long FirmwareVersion { get; set; }
    public byte HealthFormat { get; set; }
    public byte HealthOverall { get; set; }
    public int? FullTestAgeMinutes { get; set; }
    public long FaultMask { get; set; }
    public long PassMask { get; set; }
    public long UnknownMask { get; set; }
    public long FirmwareMask { get; set; }
    public long ConfigMask { get; set; }
    public long UptimeSeconds { get; set; }
    public long BootCounter { get; set; }

    /// <summary>Exactly what the signature covers, so it can be checked again.</summary>
    public byte[]? SignedStatus { get; set; }

    public byte[]? Signature { get; set; }
    public byte[]? SignatureKeyId { get; set; }
    public byte Verification { get; set; }
    public bool NeedsReview { get; set; }

    public Device Device { get; set; } = null!;
}

/// <summary>One cause and everything it set off. Named by the tower that started it and that tower's number.</summary>
public class Incident
{
    public Guid Id { get; set; }

    /// <summary>The family it happened in (the tower itself when it has none).</summary>
    public Guid ScopeId { get; set; }

    public long OriginNode { get; set; }
    public long OriginSequence { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public ICollection<IncidentTower> Towers { get; set; } = new List<IncidentTower>();
}

/// <summary>One tower's part in an incident. Active while its newest "on" is after its newest "off".</summary>
public class IncidentTower
{
    public Guid Id { get; set; }
    public Guid IncidentId { get; set; }
    public Guid DeviceId { get; set; }
    public long LogId { get; set; }
    public long? OnSequence { get; set; }
    public long? OffSequence { get; set; }
    public byte AlarmKind { get; set; }
    public byte Cause { get; set; }
    public byte Reality { get; set; }
    public long ReceivedFromNode { get; set; }
    public int Hops { get; set; }
    public int PhoneSession { get; set; }
    public DateTime? OnAt { get; set; }
    public DateTime? OffAt { get; set; }
    public DateTime? OnReceivedAt { get; set; }
    public DateTime? OffReceivedAt { get; set; }

    /// <summary>Set when a later measured report says the tower is not in alarm and no "off" event came.</summary>
    public DateTime? EndedByReportAt { get; set; }

    public bool IsActive { get; set; }

    /// <summary>
    /// Whether what is shown rests on records signed by the tower. The numbers below are kept from verified
    /// records only, so that nothing unverified can end a verified alarm.
    /// </summary>
    public bool Verified { get; set; }

    public long? VerifiedLogId { get; set; }
    public long? VerifiedOnSequence { get; set; }
    public long? VerifiedOffSequence { get; set; }
    public DateTime? VerifiedOnReceivedAt { get; set; }

    /// <summary>The last <see cref="LicensedEvent"/> written for this part: its type, and the "on" it was about.</summary>
    public byte PublishedState { get; set; }

    public long? PublishedOnSequence { get; set; }

    public Incident Incident { get; set; } = null!;
    public Device Device { get; set; } = null!;
}

/// <summary>A phone session as a tower recorded it. Personal data: shown to the family's administrators only.</summary>
public class TowerPhone
{
    public Guid Id { get; set; }
    public Guid DeviceId { get; set; }
    public long LogId { get; set; }
    public int Session { get; set; }
    public byte Role { get; set; }
    public long BondId { get; set; }
    public DateTime? PhoneTime { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string InstallId { get; set; } = string.Empty;
    public string Manufacturer { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Os { get; set; } = string.Empty;
    public string AppVersion { get; set; } = string.Empty;
    public string Person { get; set; } = string.Empty;
    public DateTime ReceivedAt { get; set; }

    /// <summary>SHA-256 of the record as received: what its signature covers.</summary>
    public byte[]? ContentHash { get; set; }

    public byte[]? Signature { get; set; }
    public byte[]? SignatureKeyId { get; set; }
    public byte Verification { get; set; }
    public bool NeedsReview { get; set; }
    public Device Device { get; set; } = null!;
}
