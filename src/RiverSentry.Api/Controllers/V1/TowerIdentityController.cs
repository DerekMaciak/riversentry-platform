using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using RiverSentry.Api.Security;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Infrastructure.Ingest;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>Registering and revoking tower identity keys: River Sentry administrators and technicians only.</summary>
[Route("api/v1")]
public sealed class TowerIdentityController(
    RiverSentryDbContext db, PermissionService permissions, TowerIngestService ingest, IMemoryCache cache,
    PublicListing listing, MfaPolicy mfa,
    ILogger<TowerIdentityController> logger) : V1Controller(db, permissions)
{
    [HttpPost("tower-registrations")]
    public async Task<IActionResult> Register(TowerRegistrationRequest request, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Identity(await AccessAsync()), "TowerIdentityKey", null) is { } no)
            return no;
        if (await RefuseWithoutMfaAsync() is { } unproven) return unproven;

        var mac = request.Mac.ToUpperInvariant();
        var permanent = PermanentId(mac);

        if (request.ClientRequestId is not { } clientId || clientId == Guid.Empty)
            return Invalid("A request number is required.");
        if (request.Algorithm != TowerSigning.Algorithm) return Invalid("That kind of key is not supported.");
        if (request.Protection is not ((int)KeyProtection.Software or (int)KeyProtection.Hsm))
            return Invalid("That key protection level is not recognised.");
        if (Decode(request.PublicKey, 64) is not { } publicKey || !TowerSigning.IsPublicKey(publicKey)
            || Decode(request.SealingKey, 64) is not { } sealingKey || !TowerSigning.IsPublicKey(sealingKey)
            || publicKey.AsSpan().SequenceEqual(sealingKey))
            return Invalid("The public keys are not valid.");
        if (Decode(request.PhoneNonce, 16) is not { } nonce || Decode(request.Proof, 64) is not { } proof)
            return Invalid("The proof or its nonce has the wrong length.");
        if (TowerNodeId.FromMac(mac) is not { } node || request.Node != node)
            return await RefusedAsync(permanent, "The tower number does not match the MAC address.");

        var keyId = TowerSigning.KeyId(publicKey);
        var body = TowerSigning.RegistrationBody(
            Convert.FromHexString(mac), publicKey, sealingKey, (byte)request.Protection, nonce);
        if (!TowerSigning.Verify(publicKey, TowerSigning.Preimage(SignedMessage.Registration, keyId, node, 0, body), proof))
            return await RefusedAsync(permanent, "The tower's proof does not match its key.");

        // A repeat of a request already taken.
        var before = await Db.TowerIdentityKeys.AsNoTracking().Include(k => k.Device)
            .SingleOrDefaultAsync(k => k.ClientRequestId == clientId, ct);
        if (before is not null)
            return before.PublicKey.AsSpan().SequenceEqual(publicKey)
                ? await AnswerAsync(before.Device, before, permanent, ct)
                : await RefusedAsync(permanent, "That request number was already used.");

        var towers = await Db.Devices.Select(d => new { d.Id, d.MacAddress }).ToListAsync(ct);
        var sameNode = towers.Where(t => TowerNodeId.FromMac(t.MacAddress) == node).ToList();
        if (sameNode.Any(t => !string.Equals(t.MacAddress, mac, StringComparison.OrdinalIgnoreCase)) || sameNode.Count > 1)
            return await RefusedAsync(permanent, "Another tower already uses this tower number.");

        var now = DateTime.UtcNow;
        var type = string.IsNullOrWhiteSpace(request.TypeCode) ? null
            : await Db.ProductTypes.SingleOrDefaultAsync(t => t.Code == request.TypeCode, ct);
        var known = await Db.TowerIdentityKeys.AsNoTracking().Include(k => k.Device)
            .SingleOrDefaultAsync(k => k.PublicKey == publicKey, ct);
        if (known is not null)
        {
            if (sameNode.Count == 1 && known.DeviceId == sameNode[0].Id && known.Status == IdentityKeyStatus.Active)
            {
                // Registered again with the key it has: only the entry's type and name can change.
                var id = sameNode[0].Id;
                var same = await Db.Devices.Include(d => d.ProductType).SingleAsync(d => d.Id == id, ct);
                if (Retype(same, request.TypeCode, type, now) is { } why)
                    return await RefusedAsync(permanent, why);
                Rename(same, request.Name, now);
                await Db.SaveChangesAsync(ct);
                return await AnswerAsync(same, known, permanent, ct);
            }
            return await RefusedAsync(permanent, known.Status == IdentityKeyStatus.Revoked
                ? "This key has been revoked and cannot be used again. The tower needs a new key."
                : "This key is already registered and cannot be used again.");
        }

        Device tower;
        if (request.ReplacesTowerId is { } replaced)
        {
            // A tower of a model without software is swapped for one with: the site and its history stay.
            if (sameNode.Count != 0)
                return await RefusedAsync(permanent, "This tower number already has its own record.");
            var old = await Db.Devices.Include(d => d.ProductType).SingleOrDefaultAsync(d => d.Id == replaced, ct);
            if (old is null) return await RefusedAsync(permanent, "No such tower to replace.");
            if (old.IsSimulated || old.ReportsState)
                return await RefusedAsync(permanent, "Only a tower of a model without software can be replaced this way.");
            if (type is null || type.ReportsState == false)
                return await RefusedAsync(permanent, "Give the model of the new tower (one with software).");
            if (!string.Equals(request.Confirm?.Trim(), permanent, StringComparison.OrdinalIgnoreCase))
                return await RefusedAsync(permanent,
                    $"{old.Name} will become this tower ({permanent}). Confirm that you are replacing it.", true);
            tower = old;
            tower.ChangeType(type, listing.Lists(old), now);
            tower.MacAddress = mac;
            tower.ManuallyEditedAt = tower.UpdatedAt = now;
        }
        else if (sameNode.Count == 1)
        {
            var id = sameNode[0].Id;
            tower = await Db.Devices.Include(d => d.ProductType).SingleAsync(d => d.Id == id, ct);
            if (Retype(tower, request.TypeCode, type, now) is { } why)
                return await RefusedAsync(permanent, why);
        }
        else
        {
            if (Blank(request.Name) is not { } name || request.Latitude is not { } latitude
                || request.Longitude is not { } longitude)
                return await RefusedAsync(permanent, "This tower is new: give its name, type and location.");
            if (type is null) return await RefusedAsync(permanent, "No such device type.");
            if (type.ReportsState == false)
                return await RefusedAsync(permanent, "That model has no software, so it has no key.");
            if (request.FamilyId is { } family && !await Db.Families.AnyAsync(f => f.Id == family, ct))
                return await RefusedAsync(permanent, "No such family.");
            tower = new Device
            {
                Id = Guid.CreateVersion7(), Name = name, MacAddress = mac, ProductTypeId = type.Id,
                FamilyId = request.FamilyId, Latitude = latitude, Longitude = longitude, CreatedAt = now,
                ManuallyEditedAt = now
            };
            Db.Devices.Add(tower);
        }
        tower.RegisteredAt ??= now;

        var active = await Db.TowerIdentityKeys
            .SingleOrDefaultAsync(k => k.DeviceId == tower.Id && k.Status == IdentityKeyStatus.Active, ct);
        if (active is not null && !string.Equals(request.Confirm?.Trim(), permanent, StringComparison.OrdinalIgnoreCase))
            return await RefusedAsync(permanent,
                $"{tower.Name} ({permanent}) already has a key. Confirm that you are replacing it.", true);

        // After every check and confirmation, which speak of the entry by the name it had.
        Rename(tower, request.Name, now);

        var key = new TowerIdentityKey
        {
            Id = Guid.CreateVersion7(), DeviceId = tower.Id, Algorithm = TowerSigning.Algorithm, PublicKey = publicKey,
            SealingPublicKey = sealingKey, KeyId = keyId, Protection = (byte)request.Protection,
            Provenance = KeyProvenance.Technician, Status = IdentityKeyStatus.Active, RegisteredAt = now,
            RegisteredByUserId = UserId, ClientRequestId = clientId, CapturedAt = request.CapturedAt?.ToUniversalTime(),
            Firmware = Blank(request.Firmware), ReplacedKeyId = active?.KeyId
        };

        var notice = active is null
            ? null
            : Notice(AdminNotice.KeyReplaced, tower.Id, tower.Name, permanent, keyId, null);

        try
        {
            var strategy = Db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await Db.Database.BeginTransactionAsync(ct);
                if (active is not null)
                {
                    // The old key is retired first: there is only ever one in use.
                    active.Status = IdentityKeyStatus.Superseded;
                    await Db.SaveChangesAsync(ct);
                }
                Db.TowerIdentityKeys.Add(key);
                if (notice is not null) Db.AdminNotices.Add(notice);
                await Db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            });
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "A registration of {Tower} collided with another.", permanent);
            return Clash("Another registration of this tower arrived at the same moment. Send it again.");
        }

        if (active is not null)
            logger.LogWarning("The identity key of {Tower} was replaced by user {User}.", permanent, UserId);
        return await AnswerAsync(tower, key, permanent, ct);
    }

    /// <summary>
    /// Gives an existing entry the model the technician named; none keeps the one it has, unless that is a model
    /// without software. Answers why not, when it cannot.
    /// </summary>
    private string? Retype(Device tower, string? code, ProductType? type, DateTime now)
    {
        if (tower.ReportsState && (string.IsNullOrWhiteSpace(code) || type?.Id == tower.ProductTypeId)) return null;
        if (type is null || type.ReportsState == false)
        {
            if (!tower.ReportsState)
                return "This tower is recorded as a model without software. Give the model it is now.";
            return type is null ? "No such device type." : "That model has no software, so it has no key.";
        }

        tower.ChangeType(type, listing.Lists(tower), now);
        tower.ManuallyEditedAt = tower.UpdatedAt = now;
        return null;
    }

    /// <summary>A blank name keeps the one the entry has.</summary>
    private static void Rename(Device tower, string? wanted, DateTime now)
    {
        if (Blank(wanted) is not { } name || name == tower.Name) return;
        tower.Name = name;
        tower.ManuallyEditedAt = tower.UpdatedAt = now;
    }

    /// <summary>Stored records are checked against the key; also on a repeat, in case that did not finish.</summary>
    private async Task<IActionResult> AnswerAsync(
        Device tower, TowerIdentityKey key, string permanent, CancellationToken ct)
    {
        var (id, name, keyId, status, replaced) =
            (tower.Id, tower.Name, Hex(key.KeyId), key.Status, key.ReplacedKeyId is not null);
        if (status != IdentityKeyStatus.Active)
            return Conflict(new TowerRegistrationResultDto("refused",
                "This key is no longer the tower's key.", false, id, name, permanent, keyId, replaced));
        await RecheckAsync(id, ct);
        return Ok(new TowerRegistrationResultDto("active", null, false, id, name, permanent, keyId, replaced));
    }

    private async Task RecheckAsync(Guid towerId, CancellationToken ct)
    {
        try
        {
            await ingest.RecheckAsync(towerId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The change to the key stands; records are upgraded when the tower sends them again.
            logger.LogError(ex, "Stored records of tower {Tower} could not be rechecked.", towerId);
        }
        cache.Remove(LiveController.PublicKey);
    }

    private async Task<IActionResult> RefusedAsync(string permanent, string why, bool needsConfirmation = false)
    {
        await Refusals.RecordAsync(HttpContext, "TowerIdentityKey", permanent, why);
        return Conflict(new TowerRegistrationResultDto(
            "refused", why, needsConfirmation, null, null, permanent, null, false));
    }

    /// <summary>The registrations the signed-in person has sent, for their phone.</summary>
    [HttpGet("tower-registrations")]
    public async Task<ActionResult<IReadOnlyList<IdentityChangeDto>>> Mine(CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Identity(await AccessAsync()), "TowerIdentityKey", null) is { } no)
            return no;

        var user = UserId;
        var rows = await Db.TowerIdentityKeys.AsNoTracking().Include(k => k.Device)
            .Where(k => k.RegisteredByUserId == user).OrderByDescending(k => k.RegisteredAt).Take(200).ToListAsync(ct);
        return rows.Select(k => new IdentityChangeDto(Utc(k.RegisteredAt), What(k), k.DeviceId, k.Device.Name,
            PermanentId(k.Device.MacAddress), Hex(k.KeyId), null)).ToList();
    }

    /// <summary>Towers that have or had a key, and what was done lately and by whom.</summary>
    [HttpGet("tower-identities")]
    public async Task<ActionResult<TowerIdentityListDto>> List(CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Identity(await AccessAsync()), "TowerIdentityKey", null) is { } no)
            return no;

        var keys = await Db.TowerIdentityKeys.AsNoTracking()
            .Select(k => new
            {
                k.DeviceId, k.Device.Name, k.Device.MacAddress, k.Device.IsSimulated, k.Status, k.KeyId,
                k.RegisteredAt, k.RegisteredByUserId, k.ReplacedKeyId, k.RevokedAt, k.RevokedByUserId
            })
            .ToListAsync(ct);
        var names = await NamesAsync(
            keys.SelectMany(k => new[] { k.RegisteredByUserId, k.RevokedByUserId }), ct);
        string? Who(Guid? id) => id is { } u ? names.GetValueOrDefault(u) : null;

        var towers = keys.GroupBy(k => k.DeviceId)
            .Select(g => new TowerIdentityRowDto(g.Key, g.First().Name, PermanentId(g.First().MacAddress),
                g.First().IsSimulated, g.Any(k => k.Status == IdentityKeyStatus.Active)))
            .OrderBy(t => t.Registered).ThenBy(t => t.Name).ToList();
        var changes = keys
            .Select(k => new IdentityChangeDto(Utc(k.RegisteredAt), k.ReplacedKeyId is null ? "registered" : "replaced",
                k.DeviceId, k.Name, PermanentId(k.MacAddress), Hex(k.KeyId), Who(k.RegisteredByUserId)))
            .Concat(keys.Where(k => k.RevokedAt != null).Select(k => new IdentityChangeDto(Utc(k.RevokedAt!.Value),
                "revoked", k.DeviceId, k.Name, PermanentId(k.MacAddress), Hex(k.KeyId), Who(k.RevokedByUserId))))
            .OrderByDescending(c => c.At).Take(50).ToList();
        return new TowerIdentityListDto(towers, changes);
    }

    [HttpGet("towers/{id:guid}/identity-keys")]
    public async Task<ActionResult<TowerIdentityDto>> Keys(Guid id, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Identity(await AccessAsync()), "TowerIdentityKey", id) is { } no)
            return no;

        var tower = await Db.Devices.AsNoTracking().Where(d => d.Id == id)
            .Select(d => new { d.Name, d.MacAddress, d.ProductType.Code, d.IsSimulated }).SingleOrDefaultAsync(ct);
        if (tower is null) return NotFound();

        var keys = await Db.TowerIdentityKeys.AsNoTracking().Where(k => k.DeviceId == id)
            .OrderByDescending(k => k.RegisteredAt).ToListAsync(ct);
        var names = await NamesAsync(keys.SelectMany(k => new[] { k.RegisteredByUserId, k.RevokedByUserId }), ct);
        string? Who(Guid? u) => u is { } value ? names.GetValueOrDefault(value) : null;

        return new TowerIdentityDto(id, tower.Name, PermanentId(tower.MacAddress), tower.Code, tower.IsSimulated,
            keys.Select(k => new TowerIdentityKeyDto(
                Hex(k.KeyId), k.Status.ToString().ToLowerInvariant(),
                k.Protection == (byte)KeyProtection.Software ? "software" : "hsm",
                k.Provenance.ToString().ToLowerInvariant(), Utc(k.RegisteredAt), Who(k.RegisteredByUserId),
                k.ReplacedKeyId is { } old ? Hex(old) : null,
                k.RevokedAt is { } at ? Utc(at) : null, Who(k.RevokedByUserId), k.RevokedReason,
                k.CompromisedSince is { } since ? Utc(since) : null, k.Firmware)).ToList());
    }

    [HttpPost("towers/{id:guid}/identity-keys/{keyId}/revoke")]
    public async Task<IActionResult> Revoke(
        Guid id, string keyId, RevokeIdentityKeyRequest request, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Identity(await AccessAsync()), "TowerIdentityKey", id) is { } no)
            return no;
        if (await RefuseWithoutMfaAsync() is { } unproven) return unproven;

        var mac = await Db.Devices.Where(d => d.Id == id).Select(d => d.MacAddress).SingleOrDefaultAsync(ct);
        if (mac is null || keyId.Length != 16 || !keyId.All(Uri.IsHexDigit)) return NotFound();
        var wanted = Convert.FromHexString(keyId);
        var key = await Db.TowerIdentityKeys.SingleOrDefaultAsync(k => k.DeviceId == id && k.KeyId == wanted, ct);
        if (key is null) return NotFound();
        if (!string.Equals(request.Confirm.Trim(), PermanentId(mac), StringComparison.OrdinalIgnoreCase))
            return Invalid($"Type {PermanentId(mac)} to confirm which tower this is.");
        if (Blank(request.Reason) is not { } reason) return Invalid("Say why the key is revoked.");
        var since = request.CompromisedSince?.ToUniversalTime();
        if (since > DateTime.UtcNow) return Invalid("The compromised-since date is in the future.");

        if (key.Status != IdentityKeyStatus.Revoked)
        {
            key.Status = IdentityKeyStatus.Revoked;
            key.RevokedAt = DateTime.UtcNow;
            key.RevokedByUserId = UserId;
            key.RevokedReason = reason;
            key.CompromisedSince = since;
            var name = await Db.Devices.Where(d => d.Id == id).Select(d => d.Name).SingleAsync(ct);
            Db.AdminNotices.Add(Notice(AdminNotice.KeyRevoked, id, name, PermanentId(mac), key.KeyId, reason));
            await Db.SaveChangesAsync(ct);
            logger.LogWarning("The identity key of {Tower} was revoked by user {User}.", PermanentId(mac), UserId);
        }
        await RecheckAsync(id, ct);
        return NoContent();
    }

    private AdminNotice Notice(
        string kind, Guid towerId, string towerName, string permanent, byte[] keyId, string? reason) => new()
    {
        Id = Guid.CreateVersion7(), At = DateTime.UtcNow, Kind = kind, DeviceId = towerId, TowerName = towerName,
        PermanentId = permanent, KeyId = Hex(keyId), ByUserId = UserId, Reason = reason
    };

    /// <summary>Changing a tower's key needs a second sign-in step, shown by the token.</summary>
    private async Task<IActionResult?> RefuseWithoutMfaAsync()
    {
        if (mfa.Satisfies(User)) return null;
        await Refusals.RecordAsync(HttpContext, "TowerIdentityKey", null, "No second sign-in step");
        return StatusCode(StatusCodes.Status403Forbidden, new { error = MfaPolicy.Refusal });
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var wanted = ids.OfType<Guid>().Distinct().ToList();
        var users = await Db.Users.AsNoTracking().Where(u => wanted.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName, u.Email }).ToListAsync(ct);
        return users.ToDictionary(u => u.Id,
            u => Blank(u.DisplayName) ?? SignedInUserMiddleware.RealEmail(u.Email) ?? "a deleted account");
    }

    private static string What(TowerIdentityKey k) => k.Status == IdentityKeyStatus.Revoked ? "revoked"
        : k.ReplacedKeyId is null ? "registered" : "replaced";

    /// <summary><c>RS_</c> and the last five bytes of the MAC address: what the tower is called for good.</summary>
    private static string PermanentId(string mac) => "RS_" + mac[^10..].ToUpperInvariant();

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes);

    private static DateTime Utc(DateTime at) => ReportedState.AsUtc(at);

    private static byte[]? Decode(string text, int length)
    {
        var buffer = new byte[length + 3];
        return System.Buffers.Text.Base64Url.TryDecodeFromChars(text, buffer, out var written) && written == length
            ? buffer[..length]
            : null;
    }
}
