using System.Numerics;
using System.Security.Cryptography;
using RiverSentry.Contracts.Identity;

namespace RiverSentry.TowerSimulator;

/// <summary>
/// A P-256 key that signs as the firmware is designed to: with deterministic nonces (RFC 6979), so the test
/// vectors can be compared byte for byte. <b>For simulated towers and tests only</b>: it is not constant time.
/// </summary>
public sealed class SimulatorKey
{
    private static readonly BigInteger P = Number("FFFFFFFF00000001000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFF");
    private static readonly BigInteger N = Number("FFFFFFFF00000000FFFFFFFFFFFFFFFFBCE6FAADA7179E84F3B9CAC2FC632551");
    private static readonly (BigInteger X, BigInteger Y) G = (
        Number("6B17D1F2E12C4247F8BCE6E563A440F277037D812DEB33A0F4A13945D898C296"),
        Number("4FE342E2FE1A7F9B8EE7EB4A7C0F9E162BCE33576B315ECECBB6406837BF51F5"));

    private readonly BigInteger _d;

    public SimulatorKey(byte[] privateKey)
    {
        _d = Read(privateKey);
        if (privateKey.Length != 32 || _d <= 0 || _d >= N) throw new ArgumentException("Not a P-256 private key.");
        PrivateKey = privateKey;
        var point = Multiply(_d);
        PublicKey = [.. Bytes(point.X), .. Bytes(point.Y)];
        KeyId = TowerSigning.KeyId(PublicKey);
    }

    public static SimulatorKey Create()
    {
        while (true)
        {
            var bytes = RandomNumberGenerator.GetBytes(32);
            var d = Read(bytes);
            if (d > 0 && d < N) return new SimulatorKey(bytes);
        }
    }

    public byte[] PrivateKey { get; }
    public byte[] PublicKey { get; }
    public byte[] KeyId { get; }

    public RecordSignature SignRecord(SignedMessage type, uint node, uint logId, byte[] body) =>
        new(KeyId, Sign(TowerSigning.Preimage(type, KeyId, node, logId, body)));

    /// <summary>r then s over SHA-256 of the message.</summary>
    public byte[] Sign(ReadOnlySpan<byte> message)
    {
        var z = Read(SHA256.HashData(message)) % N;
        byte[] x = Bytes(_d), h = Bytes(z);
        var v = Enumerable.Repeat((byte)1, 32).ToArray();
        var k = new byte[32];
        k = HMACSHA256.HashData(k, (byte[])[.. v, 0, .. x, .. h]);
        v = HMACSHA256.HashData(k, v);
        k = HMACSHA256.HashData(k, (byte[])[.. v, 1, .. x, .. h]);
        v = HMACSHA256.HashData(k, v);
        while (true)
        {
            v = HMACSHA256.HashData(k, v);
            var nonce = Read(v);
            if (nonce > 0 && nonce < N)
            {
                var r = Multiply(nonce).X % N;
                var s = BigInteger.ModPow(nonce, N - 2, N) * (z + r * _d) % N;
                if (r != 0 && s != 0) return [.. Bytes(r), .. Bytes(s)];
            }
            k = HMACSHA256.HashData(k, (byte[])[.. v, 0]);
            v = HMACSHA256.HashData(k, v);
        }
    }

    private static (BigInteger X, BigInteger Y) Multiply(BigInteger k)
    {
        (BigInteger X, BigInteger Y)? sum = null;
        for (var bit = (int)k.GetBitLength() - 1; bit >= 0; bit--)
        {
            if (sum is { } doubled) sum = Add(doubled, doubled);
            if (!(k >> bit).IsEven) sum = sum is { } held ? Add(held, G) : G;
        }
        return sum!.Value;
    }

    // Affine addition; the cases that give the point at infinity cannot arise for 0 < k < N.
    private static (BigInteger X, BigInteger Y) Add((BigInteger X, BigInteger Y) a, (BigInteger X, BigInteger Y) b)
    {
        var slope = a == b
            ? (3 * a.X * a.X - 3) * Inverse(2 * a.Y)
            : (b.Y - a.Y) * Inverse(b.X - a.X);
        slope = Mod(slope);
        var x = Mod(slope * slope - a.X - b.X);
        return (x, Mod(slope * (a.X - x) - a.Y));
    }

    private static BigInteger Mod(BigInteger value) => ((value % P) + P) % P;
    private static BigInteger Inverse(BigInteger value) => BigInteger.ModPow(Mod(value), P - 2, P);
    private static BigInteger Read(byte[] bytes) => new(bytes, isUnsigned: true, isBigEndian: true);
    private static BigInteger Number(string hex) => Read(Convert.FromHexString(hex));

    private static byte[] Bytes(BigInteger value)
    {
        var bytes = value.ToByteArray(isUnsigned: true, isBigEndian: true);
        return [.. new byte[32 - bytes.Length], .. bytes];
    }
}
