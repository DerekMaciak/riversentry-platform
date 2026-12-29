namespace RiverSentry.Domain.Entities;

public enum IdentityKeyStatus : byte { Active = 1, Superseded, Revoked }

/// <summary>How a key was accepted.</summary>
public enum KeyProvenance : byte { Technician = 1, Succession }

/// <summary>A tower's public keys, with who registered and revoked them. Rows are never deleted while the tower exists.</summary>
public class TowerIdentityKey
{
    public Guid Id { get; set; }
    public Guid DeviceId { get; set; }
    public byte Algorithm { get; set; }
    public byte[] PublicKey { get; set; } = [];
    public byte[] SealingPublicKey { get; set; } = [];
    public byte[] KeyId { get; set; } = [];

    /// <summary>A <c>KeyProtection</c> number, as the tower reported it.</summary>
    public byte Protection { get; set; }

    public KeyProvenance Provenance { get; set; }
    public byte[]? PredecessorKeyId { get; set; }
    public IdentityKeyStatus Status { get; set; }

    public DateTime RegisteredAt { get; set; }
    public Guid? RegisteredByUserId { get; set; }

    /// <summary>Chosen by the phone, so that sending a registration again changes nothing.</summary>
    public Guid? ClientRequestId { get; set; }

    /// <summary>When the phone read the key from the tower, by the phone's clock.</summary>
    public DateTime? CapturedAt { get; set; }

    public string? Firmware { get; set; }

    /// <summary>The key this one took over from.</summary>
    public byte[]? ReplacedKeyId { get; set; }

    public DateTime? RevokedAt { get; set; }
    public Guid? RevokedByUserId { get; set; }
    public string? RevokedReason { get; set; }
    public DateTime? CompromisedSince { get; set; }

    public Device Device { get; set; } = null!;
}
