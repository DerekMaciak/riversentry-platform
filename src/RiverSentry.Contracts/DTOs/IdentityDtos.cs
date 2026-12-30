using System.ComponentModel.DataAnnotations;

namespace RiverSentry.Contracts.DTOs.V1;

// Tower identity keys (docs/tower-identity.md). Bytes are base64url; key IDs are sixteen hex digits.

/// <summary>What a technician's phone read from a tower, sent as it was captured.</summary>
public sealed class TowerRegistrationRequest
{
    /// <summary>Chosen by the phone, so that sending again changes nothing.</summary>
    [Required] public Guid? ClientRequestId { get; set; }

    [Required, RegularExpression("^[0-9A-Fa-f]{12}$")] public string Mac { get; set; } = "";
    public uint Node { get; set; }
    public int Algorithm { get; set; }

    /// <summary>1 = the key is kept in software, 2 = in the HSM; as the tower says.</summary>
    public int Protection { get; set; }

    [Required, MaxLength(100)] public string PublicKey { get; set; } = "";
    [Required, MaxLength(100)] public string SealingKey { get; set; } = "";
    [Required, MaxLength(30)] public string PhoneNonce { get; set; } = "";
    [Required, MaxLength(100)] public string Proof { get; set; } = "";
    public DateTime? CapturedAt { get; set; }
    [MaxLength(50)] public string? Firmware { get; set; }

    /// <summary>Needed when the tower already has a key: its permanent ID, <c>RS_</c> and ten digits.</summary>
    [MaxLength(20)] public string? Confirm { get; set; }

    /// <summary>
    /// The record of a tower of a model without software that this tower takes the place of. Its site and history
    /// are kept and it becomes this tower. Needs <see cref="Confirm"/> and <see cref="TypeCode"/>.
    /// </summary>
    public Guid? ReplacesTowerId { get; set; }

    // For a tower the platform does not know yet, all of these. For one it has an entry for, TypeCode and Name
    // change that entry when given.
    [MaxLength(20)] public string? TypeCode { get; set; }
    [MaxLength(200)] public string? Name { get; set; }
    public Guid? FamilyId { get; set; }
    [Range(-90, 90)] public double? Latitude { get; set; }
    [Range(-180, 180)] public double? Longitude { get; set; }
}

/// <param name="Status">active or refused.</param>
/// <param name="Error">Why it was refused, in words the phone can show.</param>
/// <param name="NeedsConfirmation">Refused only because replacing the tower's key was not confirmed.</param>
public sealed record TowerRegistrationResultDto(
    string Status, string? Error, bool NeedsConfirmation, Guid? TowerId, string? TowerName, string PermanentId,
    string? KeyId, bool Replaced);

/// <param name="Status">active, superseded or revoked.</param>
/// <param name="Protection">software or hsm, as the tower reported it; not attested.</param>
public sealed record TowerIdentityKeyDto(
    string KeyId, string Status, string Protection, string Provenance, DateTime RegisteredAt, string? RegisteredBy,
    string? ReplacedKeyId, DateTime? RevokedAt, string? RevokedBy, string? Reason, DateTime? CompromisedSince,
    string? Firmware);

public sealed record TowerIdentityDto(
    Guid TowerId, string Name, string PermanentId, string TypeCode, bool Simulated,
    IReadOnlyList<TowerIdentityKeyDto> Keys);

/// <param name="Registered">Whether a key is in use now.</param>
public sealed record TowerIdentityRowDto(
    Guid TowerId, string Name, string PermanentId, bool Simulated, bool Registered);

/// <param name="What">registered, replaced or revoked.</param>
public sealed record IdentityChangeDto(
    DateTime At, string What, Guid TowerId, string TowerName, string PermanentId, string KeyId, string? By);

/// <param name="Changes">The newest first; this is how administrators see what technicians have done.</param>
public sealed record TowerIdentityListDto(
    IReadOnlyList<TowerIdentityRowDto> Towers, IReadOnlyList<IdentityChangeDto> Changes);

public sealed class RevokeIdentityKeyRequest
{
    [Required, StringLength(500, MinimumLength = 3)] public string Reason { get; set; } = "";

    /// <summary>Records dated after this are flagged for review.</summary>
    public DateTime? CompromisedSince { get; set; }

    /// <summary>The tower's permanent ID, to show the right tower was chosen.</summary>
    [Required, MaxLength(20)] public string Confirm { get; set; } = "";
}

public sealed class SetPlatformTechnicianRequest
{
    [Required] public bool? IsPlatformTechnician { get; set; }
}
