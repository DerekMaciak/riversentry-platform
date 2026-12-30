using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Credentials;
using RiverSentry.Contracts.Identity;
using RiverSentry.Domain.Entities;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>
/// Phone certificates: who may have one, that towers would accept what is signed, and above all that a revoked
/// phone stops renewing and is never silently left off the list.
/// </summary>
public sealed class PhoneCredentialTests : IAsyncLifetime
{
    private const string Root = "api/v1/phone-credentials";

    private readonly ECDsa _issuer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly SignedInHost _host;
    private readonly AppUser _admin = Database.NewUser(admin: true);
    private readonly AppUser _technician = Database.NewUser();
    private readonly AppUser _owner = Database.NewUser();
    private readonly AppUser _other = Database.NewUser();

    public PhoneCredentialTests()
    {
        var key = Convert.ToBase64String(_issuer.ExportPkcs8PrivateKey());
        _host = new SignedInHost(b => b.UseSetting(PhoneIssuer.KeySetting, key));
    }

    public async Task InitializeAsync()
    {
        _technician.IsPlatformTechnician = true;
        await _host.SaveAsync(_admin, _technician, _owner, _other);
    }

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();
        _issuer.Dispose();
    }

    private byte[] IssuerPublic => Public(_issuer);

    private static byte[] Public(ECDsa key)
    {
        var p = key.ExportParameters(false);
        return [.. p.Q.X!, .. p.Q.Y!];
    }

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);

    private static string Sign(ECDsa key, byte[] message) =>
        Hex(key.SignData(message, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

    private sealed class Phone
    {
        public ECDsa Everyday { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        public ECDsa? Guarded { get; init; }

        public object Enrol(string kind) => new
        {
            kind, deviceName = "Pixel test", platform = "android", publicKey = Hex(Public(Everyday)),
            guardedPublicKey = Guarded is null ? null : Hex(Public(Guarded)),
            enrolSignature = Sign(Everyday, Message),
            guardedEnrolSignature = Guarded is null ? null : Sign(Guarded, Message),
            attestation = new[] { "AAAA-attestation" }
        };

        private byte[] Message =>
            PhoneCertificates.EnrolMessage(Public(Everyday), Guarded is null ? null : Public(Guarded));
    }

    private static Phone NewPhone(bool guarded = false) =>
        new() { Guarded = guarded ? ECDsa.Create(ECCurve.NamedCurves.nistP256) : null };

    private Task<HttpResponseMessage> PostAsync(AppUser user, string url, object? body = null) =>
        _host.As(user).PostAsJsonAsync(url, body ?? new { });

    private async Task<Guid> EnrolAsync(AppUser user, Phone phone, string kind)
    {
        var response = await PostAsync(user, Root, phone.Enrol(kind));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var entry = await SignedInHost.JsonAsync(response);
        Assert.Equal("pending", entry.GetProperty("status").GetString());
        Assert.False(entry.GetProperty("attestationVerified").GetBoolean());
        return entry.GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> RenewAsync(AppUser user, Guid id, Phone phone, long offset = 0)
    {
        var time = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + offset;
        return PostAsync(user, $"{Root}/{id}/renew",
            new { time, signature = Sign(phone.Everyday, PhoneCertificates.RenewMessage(id, time)) });
    }

    private async Task<(Guid Id, Phone Phone)> TechnicianAsync()
    {
        var phone = NewPhone();
        var id = await EnrolAsync(_technician, phone, "technician");
        await SignedInHost.JsonAsync(await PostAsync(_admin, $"{Root}/{id}/approve"));
        return (id, phone);
    }

    private async Task<byte[]> CertificateAsync(AppUser user, Guid id, Phone phone)
    {
        var answer = await SignedInHost.JsonAsync(await RenewAsync(user, id, phone));
        var certificate = Convert.FromHexString(answer.GetProperty("certificate").GetString()!);
        Assert.Equal(PhoneCertificates.CertificateLength, certificate.Length);
        Assert.True(PhoneCertificates.Verify(IssuerPublic,
            PhoneCertificates.CertificateMessage(certificate.AsSpan(0, 159)), certificate[159..]));
        Assert.Equal(answer.GetProperty("serial").GetUInt32(),
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(certificate.AsSpan(2)));
        return certificate;
    }

    /// <summary>The list as anyone reads it, its signature checked.</summary>
    private async Task<(long Number, uint[] Serials)> ListAsync()
    {
        var answer = await SignedInHost.JsonAsync(await _host.Anonymous().GetAsync($"{Root}/revocations"));
        var list = Convert.FromHexString(answer.GetProperty("list").GetString()!);
        Assert.True(PhoneCertificates.Verify(IssuerPublic,
            PhoneCertificates.ListMessage(list.AsSpan(0, list.Length - 64)), list[^64..]));
        return (answer.GetProperty("number").GetInt64(), PhoneCertificates.ListSerials(list));
    }

    private static uint Number(byte[] certificate, int at) =>
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(certificate.AsSpan(at));

    [Fact]
    public async Task A_technician_phone_is_approved_issued_for_seven_days_and_revoked()
    {
        var issuer = await SignedInHost.JsonAsync(await _host.Anonymous().GetAsync($"{Root}/issuer"));
        Assert.Equal(Hex(IssuerPublic), issuer.GetProperty("publicKey").GetString());
        var (number, none) = await ListAsync();
        Assert.Empty(none);

        var phone = NewPhone();
        var id = await EnrolAsync(_technician, phone, "technician");
        Assert.Equal(HttpStatusCode.Conflict, (await RenewAsync(_technician, id, phone)).StatusCode);
        var approved = await SignedInHost.JsonAsync(await PostAsync(_admin, $"{Root}/{id}/approve"));
        Assert.Equal("technician", approved.GetProperty("role").GetString());
        Assert.Equal(0, approved.GetProperty("familyNumber").GetInt32());

        var certificate = await CertificateAsync(_technician, id, phone);
        Assert.Equal(1, certificate[1]);
        Assert.Equal(0, certificate[22]);
        Assert.Equal(_technician.Id, new Guid(certificate.AsSpan(6, 16), bigEndian: true));
        Assert.Equal(7u * 24 * 3600, Number(certificate, 27) - Number(certificate, 23));
        Assert.Equal(Public(phone.Everyday), certificate[31..95]);
        Assert.All(certificate[95..159], b => Assert.Equal(0, b));
        // Every certificate of one phone has one serial: one place on the list covers them all.
        Assert.Equal(Number(certificate, 2), Number(await CertificateAsync(_technician, id, phone), 2));

        var revoked = await SignedInHost.JsonAsync(
            await PostAsync(_technician, $"{Root}/{id}/revoke", new { reason = "Lost" }));
        Assert.Equal("revoked", revoked.GetProperty("status").GetString());
        Assert.True(revoked.GetProperty("onRevocationList").GetBoolean());
        var (next, serials) = await ListAsync();
        Assert.True(next > number);
        Assert.Equal([Number(certificate, 2)], serials);
        Assert.Equal(next, (await ListAsync()).Number); // nothing changed: the same list
        Assert.Equal(HttpStatusCode.Conflict, (await RenewAsync(_technician, id, phone)).StatusCode);

        // The same key cannot be enrolled again.
        Assert.Equal(HttpStatusCode.Conflict,
            (await PostAsync(_technician, Root, phone.Enrol("technician"))).StatusCode);

        // Once its certificates have expired it leaves the list, under a new number.
        await _host.DbAsync(async db =>
        {
            (await db.PhoneCredentials.SingleAsync(c => c.Id == id)).CertificateExpiresAt = DateTime.UtcNow.AddMinutes(-1);
            return await db.SaveChangesAsync();
        });
        var (last, empty) = await ListAsync();
        Assert.True(last > next);
        Assert.Empty(empty);
    }

    [Fact]
    public async Task An_owner_phone_needs_a_guarded_key_a_family_and_a_role()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(_owner, Root, NewPhone().Enrol("owner"))).StatusCode);

        var phone = NewPhone(guarded: true);
        var id = await EnrolAsync(_owner, phone, "owner");
        foreach (var wrong in new object[]
                 {
                     new { }, new { familyNumber = 0, role = "admin" }, new { familyNumber = 256, role = "admin" },
                     new { familyNumber = 3 }, new { familyNumber = 3, role = "technician" },
                     new { familyNumber = 3, role = "admin", expiresOn = DateTime.UtcNow.AddDays(-1) }
                 })
            Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(_admin, $"{Root}/{id}/approve", wrong)).StatusCode);

        var ends = DateTime.UtcNow.AddDays(30);
        await SignedInHost.JsonAsync(await PostAsync(_admin, $"{Root}/{id}/approve",
            new { familyNumber = 3, role = "member", expiresOn = ends }));
        var certificate = await CertificateAsync(_owner, id, phone);
        Assert.Equal(3, certificate[1]);
        Assert.Equal(3, certificate[22]);
        Assert.Equal(Public(phone.Guarded!), certificate[95..159]);
        Assert.Equal(new DateTimeOffset(ends).ToUnixTimeSeconds(), Number(certificate, 27));

        var whole = NewPhone(guarded: true);
        var year = await EnrolAsync(_owner, whole, "owner");
        await SignedInHost.JsonAsync(
            await PostAsync(_admin, $"{Root}/{year}/approve", new { familyNumber = 255, role = "admin" }));
        certificate = await CertificateAsync(_owner, year, whole);
        Assert.Equal(2, certificate[1]);
        Assert.Equal(365u * 24 * 3600, Number(certificate, 27) - Number(certificate, 23));
    }

    [Fact]
    public async Task Only_the_right_people_may_ask_approve_renew_and_revoke()
    {
        var anonymous = _host.Anonymous();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Root)).StatusCode);
        foreach (var url in new[] { Root, $"{Root}/{Guid.NewGuid()}/revoke", $"{Root}/{Guid.NewGuid()}/renew" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(url, new { })).StatusCode);

        // Technician certificates are for River Sentry staff.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await PostAsync(_owner, Root, NewPhone().Enrol("technician"))).StatusCode);

        var (id, phone) = await TechnicianAsync();
        foreach (var action in new[] { "approve", "reject" })
            Assert.Equal(HttpStatusCode.Forbidden,
                (await PostAsync(_technician, $"{Root}/{id}/{action}")).StatusCode);
        // Someone else does not learn that the entry exists.
        Assert.Equal(HttpStatusCode.NotFound,
            (await PostAsync(_other, $"{Root}/{id}/revoke", new { reason = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await RenewAsync(_other, id, phone)).StatusCode);
        // An administrator cannot fetch a certificate for somebody else's phone, key or not.
        Assert.Equal(HttpStatusCode.Forbidden, (await RenewAsync(_admin, id, phone)).StatusCode);

        var theirs = await SignedInHost.JsonAsync(await _host.As(_other).GetAsync(Root));
        Assert.Equal(0, theirs.GetArrayLength());
        var all = await SignedInHost.JsonAsync(await _host.As(_admin).GetAsync(Root));
        Assert.Equal(_technician.Email, all[0].GetProperty("personEmail").GetString());
        // No key and no attestation is handed out.
        Assert.DoesNotContain(Hex(Public(phone.Everyday)), all.GetRawText());
        Assert.DoesNotContain("attestation\"", all.GetRawText());
    }

    [Fact]
    public async Task Wrong_signatures_and_clocks_are_refused()
    {
        var phone = NewPhone(guarded: true);
        var other = NewPhone(guarded: true);
        var good = JsonSerializer.SerializeToNode(phone.Enrol("owner"))!.AsObject();
        foreach (var field in new[] { "enrolSignature", "guardedEnrolSignature", "publicKey" })
        {
            var bad = good.DeepClone().AsObject();
            bad[field] = field == "publicKey" ? new string('1', 128)
                : Sign(other.Everyday, PhoneCertificates.EnrolMessage(Public(phone.Everyday), Public(phone.Guarded!)));
            Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(_owner, Root, bad)).StatusCode);
        }

        var (id, technician) = await TechnicianAsync();
        foreach (var offset in new[] { -400L, 400L })
            Assert.Equal(HttpStatusCode.BadRequest, (await RenewAsync(_technician, id, technician, offset)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RenewAsync(_technician, id, other)).StatusCode);
    }

    [Fact]
    public async Task Losing_the_staff_role_or_the_account_revokes_the_phones()
    {
        var (id, phone) = await TechnicianAsync();
        var serial = Number(await CertificateAsync(_technician, id, phone), 2);
        var response = await _host.As(_admin).PutAsJsonAsync(
            $"api/v1/users/{_technician.Id}/platform-technician", new { isPlatformTechnician = false });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal([serial], (await ListAsync()).Serials);
        Assert.Equal(HttpStatusCode.Conflict, (await RenewAsync(_technician, id, phone)).StatusCode);

        var mine = NewPhone(guarded: true);
        var owner = await EnrolAsync(_owner, mine, "owner");
        await SignedInHost.JsonAsync(
            await PostAsync(_admin, $"{Root}/{owner}/approve", new { familyNumber = 1, role = "admin" }));
        var second = Number(await CertificateAsync(_owner, owner, mine), 2);
        var waiting = await EnrolAsync(_owner, NewPhone(guarded: true), "owner");
        Assert.True((await _host.As(_owner).DeleteAsync("api/v1/me")).IsSuccessStatusCode);

        Assert.Equal(new[] { serial, second }.Order(), (await ListAsync()).Serials);
        var rows = await _host.DbAsync(db => db.PhoneCredentials.Where(c => c.UserId == _owner.Id).ToListAsync());
        Assert.Equal(PhoneCredentialStatus.Revoked, rows.Single(c => c.Id == owner).Status);
        Assert.Equal(PhoneCredentialStatus.Rejected, rows.Single(c => c.Id == waiting).Status);
        Assert.All(rows, c =>
        {
            Assert.Equal("Removed", c.DeviceName);
            Assert.Null(c.Attestation);
        });
        var audit = await _host.DbAsync(db => db.AuditEntries
            .Where(a => a.EntityType == nameof(PhoneCredential)).ToListAsync());
        Assert.NotEmpty(audit);
        Assert.DoesNotContain(audit, a =>
            $"{a.OldValues}{a.NewValues}".Contains("Pixel test") || $"{a.OldValues}{a.NewValues}".Contains("AAAA-"));
    }

    [Fact]
    public async Task A_full_list_is_reported_and_never_silently_short()
    {
        var expires = DateTime.UtcNow.AddDays(5);
        PhoneCredential Old(int n) => new()
        {
            Id = Guid.NewGuid(), UserId = _other.Id, Kind = PhoneCredentialKind.Technician,
            Status = PhoneCredentialStatus.Revoked, Role = 1, FamilyNumber = 0, DeviceName = "old", Platform = "ios",
            PublicKey = [.. BitConverter.GetBytes(n), .. new byte[60]], Serial = n, RequestedAt = DateTime.UtcNow,
            RevokedAt = DateTime.UtcNow, CertificateExpiresAt = expires, OnRevocationList = true
        };
        await _host.SaveAsync(Enumerable.Range(1, PhoneCertificates.MaxRevoked).Select(Old).ToArray<object>());
        var (id, phone) = await TechnicianAsync();
        var serial = Number(await CertificateAsync(_technician, id, phone), 2);

        var response = await PostAsync(_admin, $"{Root}/{id}/revoke", new { reason = "Stolen" });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("NOT on the revocation list", await response.Content.ReadAsStringAsync());
        // Recorded all the same: no more certificates.
        Assert.Equal(HttpStatusCode.Conflict, (await RenewAsync(_technician, id, phone)).StatusCode);
        var (full, serials) = await ListAsync();
        Assert.Equal(PhoneCertificates.MaxRevoked, serials.Length);
        Assert.DoesNotContain(serial, serials);
        var entry = (await SignedInHost.JsonAsync(await _host.As(_technician).GetAsync(Root)))[0];
        Assert.False(entry.GetProperty("onRevocationList").GetBoolean());

        // A place comes free when one expires, and the waiting one takes it.
        await _host.DbAsync(async db =>
        {
            (await db.PhoneCredentials.SingleAsync(c => c.Serial == 1)).CertificateExpiresAt = DateTime.UtcNow.AddMinutes(-1);
            return await db.SaveChangesAsync();
        });
        var (next, after) = await ListAsync();
        Assert.True(next > full);
        Assert.Contains(serial, after);
        Assert.DoesNotContain(1u, after);
    }

    [Fact]
    public async Task Without_an_issuer_key_it_says_not_configured()
    {
        await using var bare = new SignedInHost();
        var user = Database.NewUser(admin: true);
        await bare.SaveAsync(user);
        var client = bare.As(user);
        foreach (var response in new[]
                 {
                     await bare.Anonymous().GetAsync($"{Root}/issuer"),
                     await bare.Anonymous().GetAsync($"{Root}/revocations"),
                     await client.PostAsJsonAsync(Root, NewPhone().Enrol("technician"))
                 })
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Contains("not configured", await response.Content.ReadAsStringAsync());
        }
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Root)).StatusCode);
    }

    [Fact]
    public async Task Approval_needs_the_second_sign_in_step_when_tower_keys_do()
    {
        var key = Convert.ToBase64String(_issuer.ExportPkcs8PrivateKey());
        await using var strict = new SignedInHost(b => b
            .UseSetting(PhoneIssuer.KeySetting, key)
            .UseSetting("Authentication:RequireMfaForTowerKeys", "true"));
        var user = Database.NewUser(admin: true);
        await strict.SaveAsync(user);
        var response = await strict.As(user).PostAsJsonAsync($"{Root}/{Guid.NewGuid()}/approve", new { });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
