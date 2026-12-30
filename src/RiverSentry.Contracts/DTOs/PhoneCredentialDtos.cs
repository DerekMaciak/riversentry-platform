using System.Text.Json;

namespace RiverSentry.Contracts.DTOs.V1;

// Phone certificates: section 9 of docs/certificate-format.md in the firmware repository. Bytes are lower-case hex.

/// <param name="Kind">technician or owner.</param>
/// <param name="Platform">android or ios.</param>
/// <param name="Attestation">Android key attestation, stored as sent. Not checked.</param>
public sealed record PhoneEnrolRequest(
    string? Kind, string? DeviceName, string? Platform, string? PublicKey, string? GuardedPublicKey,
    string? EnrolSignature, string? GuardedEnrolSignature, JsonElement? Attestation);

/// <param name="Role">admin or member; owner phones only.</param>
public sealed record PhoneApproveRequest(int? FamilyNumber, string? Role, DateTime? ExpiresOn);

public sealed record PhoneRevokeRequest(string? Reason);

/// <param name="Time">The phone's clock, Unix seconds, as signed.</param>
public sealed record PhoneRenewRequest(long? Time, string? Signature);

/// <param name="Role">technician, admin or member; null until approved.</param>
/// <param name="Status">pending, approved, rejected or revoked.</param>
/// <param name="Expires">When the newest certificate issued for this phone ends; null when none was.</param>
/// <param name="OnRevocationList">
/// Only for a revoked phone holding a certificate that has not expired: false means towers are not told of it.
/// </param>
public sealed record PhoneCredentialDto(
    Guid Id, string Kind, string? Role, string Status, string DeviceName, string Platform,
    string? PersonName, string? PersonEmail, int? FamilyNumber, long? Serial, DateTime? Expires,
    DateTime Requested, bool AttestationVerified, bool? OnRevocationList);

public sealed record PhoneCertificateDto(string Certificate, long Serial, DateTime Expires);

public sealed record PhoneIssuerDto(string PublicKey);

public sealed record PhoneRevocationsDto(long Number, string List);
