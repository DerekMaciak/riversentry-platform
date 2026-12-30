using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Credentials;
using RiverSentry.Api.Security;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Identity;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>
/// Phone certificates (docs/phone-certificates.md). Anyone signed in may ask for one for their own phone;
/// only a River Sentry administrator approves. Towers verify them offline.
/// </summary>
[Route("api/v1/phone-credentials")]
public sealed class PhoneCredentialsController(
    RiverSentryDbContext db, PermissionService permissions, PhoneIssuer issuer, PhoneCredentialService credentials,
    MfaPolicy mfa) : V1Controller(db, permissions)
{
    private const int MaxPendingPerPerson = 5;
    private const int MaxAttestationLength = 64 * 1024;
    private const int RenewToleranceSeconds = 300;
    private const string Changed = "This changed at the same moment. Read it again and retry.";

    [HttpGet("issuer")]
    [AllowAnonymous]
    public ActionResult<PhoneIssuerDto> Issuer() =>
        issuer.PublicKey is { } key ? new PhoneIssuerDto(Hex(key)) : Unconfigured();

    /// <summary>
    /// Takes nothing from the caller. It may write: the list is signed again when certificates on it have expired.
    /// </summary>
    [HttpGet("revocations")]
    [AllowAnonymous]
    public async Task<ActionResult<PhoneRevocationsDto>> Revocations(CancellationToken ct)
    {
        if (!issuer.Configured) return Unconfigured();
        for (var attempt = 1; ; attempt++)
        {
            var list = await credentials.RefreshListAsync(ct);
            try
            {
                await Db.SaveChangesAsync(ct);
                Response.Headers.CacheControl = "no-store";
                return new PhoneRevocationsDto(list!.Number, Hex(list.Signed));
            }
            catch (DbUpdateException) when (attempt < 3)
            {
                Db.ChangeTracker.Clear(); // somebody else signed a list just now: read theirs
            }
        }
    }

    /// <summary>The caller's own phones; administrators see everyone's.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<PhoneCredentialDto>>> List(CancellationToken ct)
    {
        var admin = (await AccessAsync()).IsPlatformAdmin;
        var me = UserId;
        var rows = await Db.PhoneCredentials.AsNoTracking().Include(c => c.User)
            .Where(c => admin || c.UserId == me)
            .OrderByDescending(c => c.RequestedAt)
            .ToListAsync(ct);
        var now = DateTime.UtcNow;
        return rows.Select(c => Dto(c, now)).ToList();
    }

    [HttpPost]
    public async Task<IActionResult> Enrol(PhoneEnrolRequest request, CancellationToken ct)
    {
        var access = await AccessAsync();
        PhoneCredentialKind kind;
        if (request.Kind == "technician") kind = PhoneCredentialKind.Technician;
        else if (request.Kind == "owner") kind = PhoneCredentialKind.Owner;
        else return Invalid("kind must be technician or owner.");

        // Technician certificates are for River Sentry staff: the people who may register tower keys.
        if (kind == PhoneCredentialKind.Technician
            && await RefuseAsync(PermissionService.Identity(access), "PhoneCredential", null) is { } refused)
            return refused;
        if (!issuer.Configured) return Unconfigured();

        if (Blank(request.DeviceName) is not { } name || name.Length > 100)
            return Invalid("A device name of up to 100 characters is required.");
        if (request.Platform is not ("android" or "ios")) return Invalid("platform must be android or ios.");
        if (Bytes(request.PublicKey, PhoneCertificates.KeyLength) is not { } key || !PhoneCertificates.IsPublicKey(key))
            return Invalid("The public key is not valid.");

        byte[]? guarded = null;
        if (!string.IsNullOrEmpty(request.GuardedPublicKey))
        {
            guarded = Bytes(request.GuardedPublicKey, PhoneCertificates.KeyLength);
            if (guarded is null || !PhoneCertificates.IsPublicKey(guarded) || guarded.AsSpan().SequenceEqual(key))
                return Invalid("The guarded public key is not valid. It must differ from the everyday key.");
        }
        if (kind == PhoneCredentialKind.Owner && guarded is null)
            return Invalid("An owner phone needs a guarded key.");

        var message = PhoneCertificates.EnrolMessage(key, guarded);
        if (Bytes(request.EnrolSignature, PhoneCertificates.SignatureLength) is not { } signature
            || !PhoneCertificates.Verify(key, message, signature))
            return Invalid("The enrolment signature does not match the public key.");
        if (guarded is not null
            && (Bytes(request.GuardedEnrolSignature, PhoneCertificates.SignatureLength) is not { } second
                || !PhoneCertificates.Verify(guarded, message, second)))
            return Invalid("The guarded enrolment signature does not match the guarded key.");

        string? attestation = null;
        if (request.Attestation is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } sent)
        {
            if (sent.ValueKind != JsonValueKind.Array) return Invalid("attestation must be a list.");
            attestation = sent.GetRawText();
            if (attestation.Length > MaxAttestationLength) return Invalid("The attestation is too long.");
        }

        var me = UserId;
        if (await Db.PhoneCredentials.CountAsync(
                c => c.UserId == me && c.Status == PhoneCredentialStatus.Pending, ct) >= MaxPendingPerPerson)
            return Clash("You already have several requests waiting.");
        const string taken = "That key is already enrolled or was revoked. The phone needs a new key.";
        if (await Db.PhoneCredentials.AnyAsync(
                c => c.PublicKey == key && c.Status != PhoneCredentialStatus.Rejected, ct))
            return Clash(taken);

        var credential = new PhoneCredential
        {
            Id = Guid.CreateVersion7(), UserId = me, Kind = kind, Status = PhoneCredentialStatus.Pending,
            DeviceName = name, Platform = request.Platform, PublicKey = key, GuardedPublicKey = guarded,
            Attestation = attestation, AttestationVerified = false, RequestedAt = DateTime.UtcNow
        };
        Db.PhoneCredentials.Add(credential);
        try
        {
            await Db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Clash(taken);
        }
        return StatusCode(StatusCodes.Status201Created, await ReadAsync(credential.Id, ct));
    }

    [HttpPost("{id:guid}/approve")]
    public async Task<IActionResult> Approve(Guid id, PhoneApproveRequest request, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "PhoneCredential", id) is { } refused)
            return refused;
        // A certificate opens towers: as strong a sign-in as registering a tower key needs.
        if (!mfa.Satisfies(User))
        {
            await Refusals.RecordAsync(HttpContext, "PhoneCredential", id.ToString(), "No second sign-in step");
            return StatusCode(StatusCodes.Status403Forbidden, new { error = MfaPolicy.Refusal });
        }
        if (!issuer.Configured) return Unconfigured();

        var credential = await Db.PhoneCredentials.Include(c => c.User).SingleOrDefaultAsync(c => c.Id == id, ct);
        if (credential is null) return NotFound();
        if (credential.Status != PhoneCredentialStatus.Pending) return Clash("This request is not waiting for approval.");
        if (credential.User.ExternalId.StartsWith("deleted:", StringComparison.Ordinal))
            return Clash("This person's account was deleted.");

        var now = DateTime.UtcNow;
        var ends = request.ExpiresOn is { } on ? ToUtc(on) : (DateTime?)null;
        if (ends <= now) return Invalid("The end date has passed.");

        if (credential.Kind == PhoneCredentialKind.Technician)
        {
            if (!credential.User.IsPlatformAdmin && !credential.User.IsPlatformTechnician)
                return Clash("This person is not River Sentry staff.");
            if (request.FamilyNumber is not (null or 0) || request.Role is not null)
                return Invalid("A technician certificate has no family number or owner role.");
            (credential.Role, credential.FamilyNumber) = ((byte)PhoneRole.Technician, 0);
        }
        else
        {
            if (request.FamilyNumber is not (>= 1 and <= 255))
                return Invalid("Give the tower family number, 1 to 255.");
            PhoneRole role;
            if (request.Role == "admin") role = PhoneRole.OwnerAdmin;
            else if (request.Role == "member") role = PhoneRole.OwnerMember;
            else return Invalid("role must be admin or member.");
            (credential.Role, credential.FamilyNumber) = ((byte)role, (byte)request.FamilyNumber!.Value);
        }

        credential.Serial = await NewSerialAsync(ct);
        credential.Status = PhoneCredentialStatus.Approved;
        credential.EndsAt = ends;
        credential.DecidedAt = now;
        credential.DecidedByUserId = UserId;
        return await SaveAsync(ct) ?? Ok(await ReadAsync(id, ct));
    }

    [HttpPost("{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "PhoneCredential", id) is { } refused)
            return refused;

        var credential = await Db.PhoneCredentials.SingleOrDefaultAsync(c => c.Id == id, ct);
        if (credential is null) return NotFound();
        if (credential.Status != PhoneCredentialStatus.Pending) return Clash("This request is not waiting for approval.");
        credential.Status = PhoneCredentialStatus.Rejected;
        credential.DecidedAt = DateTime.UtcNow;
        credential.DecidedByUserId = UserId;
        return await SaveAsync(ct) ?? Ok(await ReadAsync(id, ct));
    }

    /// <summary>
    /// Stops renewal at once and puts the serial on the list. 409 with the reason when the list could not take it:
    /// the revocation is still recorded.
    /// </summary>
    [HttpPost("{id:guid}/revoke")]
    public async Task<IActionResult> Revoke(Guid id, PhoneRevokeRequest request, CancellationToken ct)
    {
        var access = await AccessAsync();
        var me = UserId;
        var credential = await Db.PhoneCredentials.SingleOrDefaultAsync(c => c.Id == id, ct);
        var allowed = access.IsPlatformAdmin || credential?.UserId == me ? Permit.Allowed : Permit.Hidden;
        if (await RefuseAsync(allowed, "PhoneCredential", id) is { } refused) return refused;
        if (credential is null) return NotFound();
        if (credential.Status == PhoneCredentialStatus.Rejected) return Clash("This request was rejected.");

        var reason = Blank(request.Reason);
        if (reason?.Length > 500) reason = reason[..500];
        var now = DateTime.UtcNow;
        PhoneCredentialService.Revoke(credential, me, reason, now);
        await credentials.RefreshListAsync(ct);
        if (await SaveAsync(ct) is { } clash) return clash;

        return credentials.Unlisted(credential, now)
            ? Clash(PhoneCredentialService.NotOnListWarning)
            : Ok(await ReadAsync(id, ct));
    }

    /// <summary>A certificate for the caller's own approved phone, the first one included.</summary>
    [HttpPost("{id:guid}/renew")]
    public async Task<IActionResult> Renew(Guid id, PhoneRenewRequest request, CancellationToken ct)
    {
        var access = await AccessAsync();
        var credential = await Db.PhoneCredentials.SingleOrDefaultAsync(c => c.Id == id, ct);
        var allowed = credential?.UserId == UserId ? Permit.Allowed
            : access.IsPlatformAdmin ? Permit.Denied : Permit.Hidden;
        if (await RefuseAsync(allowed, "PhoneCredential", id) is { } refused) return refused;
        if (!issuer.Configured) return Unconfigured();

        var now = DateTime.UtcNow;
        var seconds = new DateTimeOffset(now).ToUnixTimeSeconds();
        if (credential!.Status != PhoneCredentialStatus.Approved)
            return Clash(credential.Status switch
            {
                PhoneCredentialStatus.Pending => "This phone has not been approved yet.",
                PhoneCredentialStatus.Revoked => "This phone has been revoked.",
                _ => "This request was rejected."
            });
        if (credential.Kind == PhoneCredentialKind.Technician
            && await RefuseAsync(PermissionService.Identity(access), "PhoneCredential", id) is { } notStaff)
            return notStaff;
        if (request.Time is not { } time || time < seconds - RenewToleranceSeconds
            || time > seconds + RenewToleranceSeconds)
            return Invalid("The phone's clock is more than 5 minutes from the server's.");
        if (Bytes(request.Signature, PhoneCertificates.SignatureLength) is not { } signature
            || !PhoneCertificates.Verify(credential.PublicKey, PhoneCertificates.RenewMessage(id, time), signature))
            return Invalid("The signature does not match this phone's key.");

        var technician = credential.Kind == PhoneCredentialKind.Technician;
        var expires = seconds + (long)(technician
            ? PhoneCertificates.TechnicianLifetime : PhoneCertificates.OwnerLifetime).TotalSeconds;
        if (credential.EndsAt is { } end)
            expires = Math.Min(expires, new DateTimeOffset(ReportedState.AsUtc(end)).ToUnixTimeSeconds());
        if (expires <= seconds) return Clash("The approval of this phone has ended.");

        var body = PhoneCertificates.CertificateBody(
            (PhoneRole)credential.Role!.Value, (uint)credential.Serial!.Value, credential.UserId,
            credential.FamilyNumber!.Value, (uint)seconds, (uint)expires,
            credential.PublicKey, credential.GuardedPublicKey);
        var certificate = Hex([.. body, .. issuer.Sign(PhoneCertificates.CertificateMessage(body))]);

        var until = DateTimeOffset.FromUnixTimeSeconds(expires).UtcDateTime;
        if (!(credential.CertificateExpiresAt >= until)) credential.CertificateExpiresAt = until;
        // Changes on every issue, so a revocation made meanwhile fails this save and nothing is handed out.
        credential.LastIssuedAt = now;
        if (await SaveAsync(ct) is { } clash) return clash;

        Response.Headers.CacheControl = "no-store";
        return Ok(new PhoneCertificateDto(certificate, credential.Serial.Value, until));
    }

    private async Task<IActionResult?> SaveAsync(CancellationToken ct)
    {
        try
        {
            await Db.SaveChangesAsync(ct);
            return null;
        }
        catch (DbUpdateException)
        {
            return Clash(Changed);
        }
    }

    private async Task<long> NewSerialAsync(CancellationToken ct)
    {
        // Random, so that a database put back from a backup does not give out a serial again.
        while (true)
        {
            var bytes = RandomNumberGenerator.GetBytes(4);
            long serial = BinaryPrimitives.ReadUInt32BigEndian(bytes);
            if (serial != 0 && !await Db.PhoneCredentials.AnyAsync(c => c.Serial == serial, ct)) return serial;
        }
    }

    private async Task<PhoneCredentialDto> ReadAsync(Guid id, CancellationToken ct) => Dto(
        await Db.PhoneCredentials.AsNoTracking().Include(c => c.User).SingleAsync(c => c.Id == id, ct),
        DateTime.UtcNow);

    private PhoneCredentialDto Dto(PhoneCredential c, DateTime now) => new(
        c.Id,
        c.Kind == PhoneCredentialKind.Technician ? "technician" : "owner",
        (PhoneRole?)c.Role switch
        {
            PhoneRole.Technician => "technician",
            PhoneRole.OwnerAdmin => "admin",
            PhoneRole.OwnerMember => "member",
            _ => null
        },
        c.Status.ToString().ToLowerInvariant(),
        c.DeviceName, c.Platform, c.User.DisplayName, SignedInUserMiddleware.RealEmail(c.User.Email),
        c.FamilyNumber, c.Serial,
        c.CertificateExpiresAt is { } expires ? ReportedState.AsUtc(expires) : null,
        ReportedState.AsUtc(c.RequestedAt), c.AttestationVerified,
        c.Status == PhoneCredentialStatus.Revoked && c.CertificateExpiresAt > now ? !credentials.Unlisted(c, now) : null);

    private ObjectResult Unconfigured() =>
        StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = PhoneIssuer.NotConfigured });

    private static DateTime ToUtc(DateTime time) =>
        time.Kind == DateTimeKind.Unspecified ? ReportedState.AsUtc(time) : time.ToUniversalTime();

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);

    private static byte[]? Bytes(string? hex, int length)
    {
        if (hex is null || hex.Length != length * 2) return null;
        try
        {
            return Convert.FromHexString(hex);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
