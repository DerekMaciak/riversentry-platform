using System.Buffers.Binary;
using System.Security.Cryptography;

namespace RiverSentry.Contracts.Identity;

/// <summary>Role byte of a phone certificate. Towers read these numbers: never renumber.</summary>
public enum PhoneRole : byte
{
    Technician = 1,
    OwnerAdmin = 2,
    OwnerMember = 3
}

/// <summary>
/// Phone certificates and their revocation list, stage 1, byte for byte as docs/certificate-format.md in the
/// firmware repository says. All integers are big-endian; signatures are ECDSA P-256/SHA-256, raw r then s;
/// public keys are X then Y. Towers verify these offline: change nothing here alone.
/// </summary>
public static class PhoneCertificates
{
    public const int KeyLength = 64;
    public const int SignatureLength = 64;
    public const int CertificateBodyLength = 159;
    public const int CertificateLength = CertificateBodyLength + SignatureLength;
    public const int MaxRevoked = 128;

    public static readonly TimeSpan TechnicianLifetime = TimeSpan.FromDays(7);
    public static readonly TimeSpan OwnerLifetime = TimeSpan.FromDays(365);

    private static ReadOnlySpan<byte> CertificateTag => "RS-CERT-V1"u8;
    private static ReadOnlySpan<byte> ListTag => "RS-CRL-V1"u8;
    private static ReadOnlySpan<byte> EnrolTag => "RS-ENROL-V1"u8;
    private static ReadOnlySpan<byte> RenewTag => "RS-RENEW-V1"u8;

    /// <summary>The 159 bytes the issuer signs.</summary>
    public static byte[] CertificateBody(PhoneRole role, uint serial, Guid subject, byte family,
        uint issued, uint expires, byte[] everydayKey, byte[]? guardedKey)
    {
        if (!Enum.IsDefined(role)) throw new ArgumentOutOfRangeException(nameof(role));
        if (serial == 0) throw new ArgumentOutOfRangeException(nameof(serial));
        if ((role == PhoneRole.Technician) != (family == 0)) throw new ArgumentOutOfRangeException(nameof(family));
        if (expires <= issued) throw new ArgumentOutOfRangeException(nameof(expires));
        if (everydayKey.Length != KeyLength) throw new ArgumentException("64 bytes.", nameof(everydayKey));
        if (guardedKey is not null && guardedKey.Length != KeyLength)
            throw new ArgumentException("64 bytes.", nameof(guardedKey));

        var body = new byte[CertificateBodyLength];
        body[0] = 1;
        body[1] = (byte)role;
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(2), serial);
        subject.TryWriteBytes(body.AsSpan(6), bigEndian: true, out _);
        body[22] = family;
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(23), issued);
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(27), expires);
        everydayKey.CopyTo(body, 31);
        guardedKey?.CopyTo(body, 95);
        return body;
    }

    /// <summary>The bytes the issuer signs: serials ascending, without repeats.</summary>
    public static byte[] ListBody(uint number, uint issued, IEnumerable<uint> serials)
    {
        var sorted = new SortedSet<uint>(serials);
        // Never cut short: a serial left out would be a revoked phone that towers still accept.
        if (sorted.Count > MaxRevoked) throw new ArgumentException($"More than {MaxRevoked} serials.", nameof(serials));
        var body = new byte[10 + 4 * sorted.Count];
        body[0] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(1), number);
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(5), issued);
        body[9] = (byte)sorted.Count;
        var at = 10;
        foreach (var serial in sorted)
        {
            BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(at), serial);
            at += 4;
        }
        return body;
    }

    /// <summary>The serials in a signed list this platform made.</summary>
    public static uint[] ListSerials(byte[] list)
    {
        var serials = new uint[list[9]];
        for (var i = 0; i < serials.Length; i++)
            serials[i] = BinaryPrimitives.ReadUInt32BigEndian(list.AsSpan(10 + 4 * i));
        return serials;
    }

    public static byte[] CertificateMessage(ReadOnlySpan<byte> body) => Join(CertificateTag, body);
    public static byte[] ListMessage(ReadOnlySpan<byte> body) => Join(ListTag, body);

    /// <summary>What a phone signs to enrol: both keys, 64 zero bytes for no guarded key.</summary>
    public static byte[] EnrolMessage(byte[] everydayKey, byte[]? guardedKey) =>
        [.. EnrolTag, .. everydayKey, .. guardedKey ?? new byte[KeyLength]];

    /// <summary>What a phone signs to renew: the entry's id (RFC 4122 order) and the current Unix time.</summary>
    public static byte[] RenewMessage(Guid id, long time)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, time);
        return [.. RenewTag, .. id.ToByteArray(bigEndian: true), .. bytes];
    }

    public static bool IsPublicKey(byte[] key)
    {
        if (key.Length != KeyLength) return false;
        try
        {
            using var ecdsa = Import(key);
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
        {
            return false; // not a point on the curve: Windows says it the second way
        }
    }

    public static bool Verify(byte[] publicKey, byte[] message, byte[] signature)
    {
        if (publicKey.Length != KeyLength || signature.Length != SignatureLength) return false;
        try
        {
            using var key = Import(publicKey);
            return key.VerifyData(message, signature, HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static ECDsa Import(byte[] key) => ECDsa.Create(new ECParameters
    {
        Curve = ECCurve.NamedCurves.nistP256,
        Q = new ECPoint { X = key[..32], Y = key[32..] }
    });

    private static byte[] Join(ReadOnlySpan<byte> tag, ReadOnlySpan<byte> body) => [.. tag, .. body];
}
