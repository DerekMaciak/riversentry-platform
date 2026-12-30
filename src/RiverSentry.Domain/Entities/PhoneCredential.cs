namespace RiverSentry.Domain.Entities;

public enum PhoneCredentialKind : byte
{
    Technician = 1,
    Owner = 2
}

public enum PhoneCredentialStatus : byte
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Revoked = 4
}

/// <summary>
/// One enrolled phone: its public keys, what an administrator allowed it, and its one certificate serial.
/// Every certificate issued for the entry carries that serial, so revoking it covers all of them and takes one
/// place on the revocation list. Never deleted: the list needs it until the last certificate has expired.
/// </summary>
public class PhoneCredential
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public PhoneCredentialKind Kind { get; set; }
    public PhoneCredentialStatus Status { get; set; }

    /// <summary>The certificate's role byte; null until approved.</summary>
    public byte? Role { get; set; }

    /// <summary>The tower family number: 0 for a technician, 1 to 255 for an owner.</summary>
    public byte? FamilyNumber { get; set; }

    public string DeviceName { get; set; } = string.Empty;
    public string Platform { get; set; } = string.Empty;
    public byte[] PublicKey { get; set; } = [];
    public byte[]? GuardedPublicKey { get; set; }

    /// <summary>Android key attestation as the phone sent it. Kept, not checked.</summary>
    public string? Attestation { get; set; }
    public bool AttestationVerified { get; set; }

    public DateTime RequestedAt { get; set; }

    /// <summary>Unique, not 0; given at approval.</summary>
    public long? Serial { get; set; }

    /// <summary>The administrator's end date: no certificate reaches past it.</summary>
    public DateTime? EndsAt { get; set; }

    public DateTime? DecidedAt { get; set; }
    public Guid? DecidedByUserId { get; set; }

    /// <summary>The latest expiry of any certificate issued for this entry; null when none was.</summary>
    public DateTime? CertificateExpiresAt { get; set; }
    public DateTime? LastIssuedAt { get; set; }

    public DateTime? RevokedAt { get; set; }
    public Guid? RevokedByUserId { get; set; }
    public string? RevokeReason { get; set; }

    /// <summary>
    /// On the signed revocation list. Once on it, it stays until the certificates expire; a revoked entry that
    /// found no room waits, and is reported.
    /// </summary>
    public bool OnRevocationList { get; set; }

    public byte[] Version { get; set; } = [];

    public AppUser User { get; set; } = null!;
}

/// <summary>One row: the newest signed revocation list. Its number only rises.</summary>
public class PhoneRevocationList
{
    public const int RowId = 1;

    public int Id { get; set; }
    public long Number { get; set; }
    public DateTime IssuedAt { get; set; }
    public byte[] Signed { get; set; } = [];
    public byte[] Version { get; set; } = [];
}
