using System.Buffers.Binary;
using System.Security.Cryptography;

namespace RiverSentry.Contracts.Identity;

// What a tower signs and how it is checked (docs/tower-identity.md). Test vectors:
// docs/test-vectors/tower-identity-v1.json. Little-endian integers, no padding.

/// <summary>Where the private key is, as the tower says. Never attested today.</summary>
public enum KeyProtection : byte { Software = 1, Hsm = 2, HsmAttested = 3 }

public enum SignedMessage : byte
{
    Event = 1, Status = 2, Registration = 3, Phone = 4, UploadRequest = 5, SuccessionOld = 6, SuccessionNew = 7, CommandResult = 8,
    /// <summary>9 is the warning to other families (firmware); 10 is a follow-list report.</summary>
    FollowReport = 10
}

/// <summary>How far a stored record can be trusted.</summary>
public enum Verification : byte
{
    Unsigned = 0, UnknownKey = 1, Verified = 2, BadSignature = 3,
    /// <summary>Signed with a key that is revoked, or was replaced before the record arrived.</summary>
    RevokedKey = 4
}

/// <summary>The signature that travels with a record.</summary>
public sealed record RecordSignature(byte[] KeyId, byte[] Signature);

/// <summary>A signed status also carries what the signature covers beyond the status block.</summary>
public sealed record StatusSignature(
    byte[] KeyId, byte[] Signature, uint BootCounter, byte ClockQuality, uint TimeSeconds);

public static class TowerSigning
{
    /// <summary>ECDSA on P-256 with SHA-256. Public key X then Y; signature r then s; no DER.</summary>
    public const byte Algorithm = 1;

    public const int PublicKeyLength = 64;
    public const int SignatureLength = 64;
    public const int KeyIdLength = 8;

    private static ReadOnlySpan<byte> Magic => "RSSIG1\0\0"u8;

    public static byte[] KeyId(ReadOnlySpan<byte> publicKey, byte algorithm = Algorithm) =>
        SHA256.HashData((byte[])[algorithm, .. publicKey])[..KeyIdLength];

    /// <summary>The bytes whose SHA-256 is signed.</summary>
    public static byte[] Preimage(
        SignedMessage type, ReadOnlySpan<byte> keyId, uint node, uint logId, ReadOnlySpan<byte> body)
    {
        var bytes = new byte[26 + body.Length];
        Magic.CopyTo(bytes);
        bytes[8] = (byte)type;
        bytes[9] = Algorithm;
        keyId.CopyTo(bytes.AsSpan(10, KeyIdLength));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(18), node);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(22), logId);
        body.CopyTo(bytes.AsSpan(26));
        return bytes;
    }

    /// <summary>Bytes 0 to 59 of the 64-byte event record.</summary>
    public static byte[] EventBody(ReadOnlySpan<byte> record) => record[..60].ToArray();

    /// <param name="statusBlock">The 40-byte block; its age is zeroed here.</param>
    public static byte[] StatusBody(
        ReadOnlySpan<byte> statusBlock, uint bootCounter, uint newest, byte clockQuality, uint timeSeconds)
    {
        var body = new byte[53];
        statusBlock[..40].CopyTo(body);
        body.AsSpan(0, 4).Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(40), bootCounter);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(44), newest);
        body[48] = clockQuality;
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(49), timeSeconds);
        return body;
    }

    public static byte[] RegistrationBody(
        ReadOnlySpan<byte> mac, ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> sealingKey, byte protection,
        ReadOnlySpan<byte> phoneNonce) => [.. mac, .. publicKey, .. sealingKey, protection, .. phoneNonce];

    public static byte[] UploadBody(ReadOnlySpan<byte> requestBody, uint timeSeconds)
    {
        var body = new byte[36];
        SHA256.HashData(requestBody, body);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(32), timeSeconds);
        return body;
    }

    public static byte[] SuccessionBody(
        ReadOnlySpan<byte> oldKeyId, byte newProtection, ReadOnlySpan<byte> newPublicKey,
        ReadOnlySpan<byte> newSealingKey) =>
        [.. oldKeyId, Algorithm, newProtection, .. newPublicKey, .. newSealingKey];

    /// <summary>Whether the 64 bytes are a point on the curve.</summary>
    public static bool IsPublicKey(ReadOnlySpan<byte> key)
    {
        if (key.Length != PublicKeyLength) return false;
        try
        {
            using var ecdsa = Import(key);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    public static bool Verify(ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> preimage, ReadOnlySpan<byte> signature)
    {
        if (publicKey.Length != PublicKeyLength || signature.Length != SignatureLength) return false;
        try
        {
            using var ecdsa = Import(publicKey);
            return ecdsa.VerifyData(preimage, signature, HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static ECDsa Import(ReadOnlySpan<byte> key) => ECDsa.Create(new ECParameters
    {
        Curve = ECCurve.NamedCurves.nistP256,
        Q = new ECPoint { X = key[..32].ToArray(), Y = key[32..].ToArray() }
    });
}
