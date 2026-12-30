using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.Identity;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Credentials;

/// <summary>
/// Revoking phones and keeping the signed revocation list. Nothing here saves: the caller saves the revocation
/// and the list in one transaction, and the row versions make a second writer fail rather than overwrite.
/// </summary>
public sealed class PhoneCredentialService(
    RiverSentryDbContext db, PhoneIssuer issuer, ILogger<PhoneCredentialService> logger)
{
    public const string NotOnListWarning =
        "Renewal is stopped, but this phone is NOT on the revocation list, so towers still accept its certificate "
        + "until it expires. Tell River Sentry at once.";

    /// <summary>A revoked phone towers are not told about, though its certificate still runs.</summary>
    public bool Unlisted(PhoneCredential c, DateTime now) =>
        c.Status == PhoneCredentialStatus.Revoked && c.CertificateExpiresAt > now
        && (!c.OnRevocationList || !issuer.Configured);

    public static void Revoke(PhoneCredential credential, Guid by, string? reason, DateTime now)
    {
        if (credential.Status == PhoneCredentialStatus.Revoked) return;
        credential.Status = PhoneCredentialStatus.Revoked;
        credential.RevokedAt = now;
        credential.RevokedByUserId = by;
        credential.RevokeReason = reason;
    }

    /// <summary>
    /// For a person who may no longer hold certificates: approved phones are revoked and requests refused.
    /// Returns the revoked ones, so the caller can tell whether the list took them all.
    /// </summary>
    public async Task<IReadOnlyList<PhoneCredential>> RevokeForUserAsync(
        Guid userId, PhoneCredentialKind? kind, Guid by, string reason, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var theirs = await db.PhoneCredentials
            .Where(c => c.UserId == userId && (c.Status == PhoneCredentialStatus.Pending
                || c.Status == PhoneCredentialStatus.Approved))
            .Where(c => kind == null || c.Kind == kind)
            .ToListAsync(ct);
        foreach (var credential in theirs)
        {
            if (credential.Status == PhoneCredentialStatus.Approved) Revoke(credential, by, reason, now);
            else
            {
                credential.Status = PhoneCredentialStatus.Rejected;
                credential.DecidedAt = now;
                credential.DecidedByUserId = by;
            }
        }
        if (theirs.Count > 0) await RefreshListAsync(ct);
        return theirs.Where(c => c.Status == PhoneCredentialStatus.Revoked).ToList();
    }

    /// <summary>
    /// Brings the list up to date, counting changes not yet saved. It takes a new number only when its serials
    /// change (or the issuer key did). A serial on it stays until its certificates expire; new ones are added
    /// while there is room, oldest revocation first, and the rest are reported, never silently left out.
    /// Returns null when there is no issuer key.
    /// </summary>
    public async Task<PhoneRevocationList?> RefreshListAsync(CancellationToken ct)
    {
        // Places are only given out with a signed list, whose row version stops two writers taking the last one.
        if (!issuer.Configured) return null;

        var now = DateTime.UtcNow;
        var unexpired = await db.PhoneCredentials.Where(c => c.CertificateExpiresAt > now).ToListAsync(ct);
        var revoked = unexpired.Where(c => c.Status == PhoneCredentialStatus.Revoked).ToList();

        var room = PhoneCertificates.MaxRevoked - revoked.Count(c => c.OnRevocationList);
        foreach (var waiting in revoked.Where(c => !c.OnRevocationList)
                     .OrderBy(c => c.RevokedAt).ThenBy(c => c.Id))
        {
            if (room <= 0)
            {
                logger.LogError(
                    "The phone revocation list is full. Revoked certificate serial {Serial} is not on it.", waiting.Serial);
                continue;
            }
            waiting.OnRevocationList = true;
            room--;
        }

        var serials = revoked.Where(c => c.OnRevocationList).Select(c => (uint)c.Serial!.Value).Order().ToArray();
        var list = await db.PhoneRevocationLists.SingleOrDefaultAsync(l => l.Id == PhoneRevocationList.RowId, ct);
        if (list is not null && PhoneCertificates.ListSerials(list.Signed).SequenceEqual(serials)
            && SignedByThisKey(list.Signed))
            return list;

        if (list is null) db.PhoneRevocationLists.Add(list = new PhoneRevocationList { Id = PhoneRevocationList.RowId });
        list.Number++;
        list.IssuedAt = now;
        var body = PhoneCertificates.ListBody(
            checked((uint)list.Number), (uint)new DateTimeOffset(now).ToUnixTimeSeconds(), serials);
        list.Signed = [.. body, .. issuer.Sign(PhoneCertificates.ListMessage(body))];
        return list;
    }

    private bool SignedByThisKey(byte[] list) => PhoneCertificates.Verify(issuer.PublicKey!,
        PhoneCertificates.ListMessage(list.AsSpan(0, list.Length - PhoneCertificates.SignatureLength)),
        list[^PhoneCertificates.SignatureLength..]);
}
