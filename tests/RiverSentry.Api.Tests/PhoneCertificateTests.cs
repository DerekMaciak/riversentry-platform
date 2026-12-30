using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using RiverSentry.Api.Credentials;
using RiverSentry.Contracts.Identity;

namespace RiverSentry.Api.Tests;

/// <summary>The bytes towers read, against the vectors the firmware is tested with.</summary>
public sealed class PhoneCertificateTests
{
    private static readonly JsonElement Vectors = JsonDocument.Parse(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Vectors", "rs_cert_vectors.json"))).RootElement;

    private static byte[] Hex(JsonElement element, params string[] path) =>
        Convert.FromHexString(path.Aggregate(element, (at, name) => at.GetProperty(name)).GetString()!);

    private static byte[] IssuerPublic => Hex(Vectors, "issuer", "publicKey");

    private static PhoneIssuer Issuer(string? key)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [PhoneIssuer.KeySetting] = key }).Build();
        return new PhoneIssuer(configuration, NullLogger<PhoneIssuer>.Instance);
    }

    private static ECDsa VectorIssuerKey() => ECDsa.Create(new ECParameters
    {
        Curve = ECCurve.NamedCurves.nistP256,
        D = Hex(Vectors, "issuer", "privateKey"),
        Q = new ECPoint { X = IssuerPublic[..32], Y = IssuerPublic[32..] }
    });

    private static uint U32(byte[] bytes, int at) => BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at));

    [Theory]
    [InlineData("technician")]
    [InlineData("ownerAdmin")]
    [InlineData("ownerMember")]
    [InlineData("technicianTooLong")]
    [InlineData("technicianOld")]
    public void Certificate_bodies_are_reproduced_and_signatures_verify(string name)
    {
        var expected = Hex(Vectors, "certificates", name);
        Assert.Equal(PhoneCertificates.CertificateLength, expected.Length);
        var technician = name.StartsWith("technician", StringComparison.Ordinal);
        var everyday = Hex(Vectors, "phones", technician ? "technician" : "everyday", "publicKey");
        var guarded = technician ? null : Hex(Vectors, "phones", "guarded", "publicKey");

        var body = PhoneCertificates.CertificateBody(
            (PhoneRole)expected[1], U32(expected, 2), new Guid(Hex(Vectors, "subject"), bigEndian: true),
            expected[22], U32(expected, 23), U32(expected, 27), everyday, guarded);

        Assert.Equal(expected[..PhoneCertificates.CertificateBodyLength], body);
        Assert.True(PhoneCertificates.Verify(IssuerPublic, PhoneCertificates.CertificateMessage(body),
            expected[PhoneCertificates.CertificateBodyLength..]));
    }

    [Theory]
    [InlineData("one")]
    [InlineData("two")]
    [InlineData("full")]
    public void List_bodies_are_reproduced_and_signatures_verify(string name)
    {
        var expected = Hex(Vectors, "lists", name);
        var serials = PhoneCertificates.ListSerials(expected);

        var body = PhoneCertificates.ListBody(U32(expected, 1), U32(expected, 5), serials.Reverse());

        Assert.Equal(expected[..^64], body);
        Assert.True(PhoneCertificates.Verify(IssuerPublic, PhoneCertificates.ListMessage(body), expected[^64..]));
    }

    [Fact]
    public void Forged_signatures_are_refused()
    {
        var certificate = Hex(Vectors, "certificates", "forged");
        Assert.False(PhoneCertificates.Verify(IssuerPublic,
            PhoneCertificates.CertificateMessage(certificate.AsSpan(0, 159)), certificate[159..]));
        var list = Hex(Vectors, "lists", "forged");
        Assert.False(PhoneCertificates.Verify(IssuerPublic,
            PhoneCertificates.ListMessage(list.AsSpan(0, list.Length - 64)), list[^64..]));
    }

    [Fact]
    public void A_list_is_never_cut_short()
    {
        var full = PhoneCertificates.ListBody(1, 1, Enumerable.Range(1, 128).Select(i => (uint)i));
        Assert.Equal(10 + 512, full.Length);
        Assert.Throws<ArgumentException>(() =>
            PhoneCertificates.ListBody(1, 1, Enumerable.Range(1, 129).Select(i => (uint)i)));
    }

    [Fact]
    public void The_configured_key_signs_what_towers_accept_from_pem_or_base64()
    {
        using var key = VectorIssuerKey();
        foreach (var text in new[]
                 {
                     key.ExportPkcs8PrivateKeyPem(), key.ExportPkcs8PrivateKeyPem().ReplaceLineEndings("\\n"),
                     Convert.ToBase64String(key.ExportPkcs8PrivateKey())
                 })
        {
            using var issuer = Issuer(text);
            Assert.True(issuer.Configured);
            Assert.Equal(IssuerPublic, issuer.PublicKey);
            var message = PhoneCertificates.CertificateMessage(new byte[159]);
            var signature = issuer.Sign(message);
            Assert.Equal(64, signature.Length);
            Assert.True(PhoneCertificates.Verify(IssuerPublic, message, signature));
        }
    }

    [Fact]
    public void No_key_or_the_wrong_kind_of_key_is_not_configured()
    {
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var koblitz = ECDsa.Create(ECCurve.CreateFromFriendlyName("secP256k1"));
        foreach (var text in new[]
                 {
                     null, "", "not a key", p384.ExportPkcs8PrivateKeyPem(), koblitz.ExportPkcs8PrivateKeyPem()
                 })
        {
            using var issuer = Issuer(text);
            Assert.False(issuer.Configured);
            Assert.Null(issuer.PublicKey);
        }
    }

    [Fact]
    public void Phone_messages_are_laid_out_as_documented()
    {
        var everyday = Hex(Vectors, "phones", "everyday", "publicKey");
        var enrol = PhoneCertificates.EnrolMessage(everyday, null);
        Assert.Equal("RS-ENROL-V1"u8.ToArray(), enrol[..11]);
        Assert.Equal(11 + 128, enrol.Length);
        Assert.All(enrol[75..], b => Assert.Equal(0, b));

        var id = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
        Assert.Equal(
            [.. "RS-RENEW-V1"u8.ToArray(), .. Hex(Vectors, "subject"), 0, 0, 0, 0, 0x6B, 0x34, 0x75, 0x40],
            PhoneCertificates.RenewMessage(id, 1798600000));
    }
}
