using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using RiverSentry.Contracts.Identity;

namespace RiverSentry.Contracts.Follow;

// The frames of docs/follow-list-contract.md (firmware). Integers are little-endian. Test vectors:
// docs/test-vectors/follow-list-v1.json.

/// <summary>One followed tower: what a follower needs to check that tower's signed warnings.</summary>
/// <param name="Label">At most 15 printable ASCII characters, shown in the follower's alarm.</param>
public sealed record FollowedTower(uint Node, byte[] PublicKey, string Label);

/// <summary>How a tower's list was last changed.</summary>
public enum FollowOrigin : byte { Never = 0, Platform = 1, Site = 2 }

public enum FollowResult : byte
{
    Report = 0, Applied = 1, Differs = 2, BadContent = 3, OldVersion = 4, CannotSave = 5, Full = 6, Refused = 7
}

[Flags]
public enum FollowPathFlags : byte
{
    None = 0,
    /// <summary>The follower has checked a signed message from this source.</summary>
    Heard = 1,
    /// <summary>The follower asked this source to answer and nothing came back.</summary>
    NoAnswer = 2
}

/// <param name="AgeSeconds">Since it was heard, or, when only <see cref="FollowPathFlags.NoAnswer"/>, since asked.</param>
public sealed record FollowReportEntry(uint Node, byte[] KeyId, FollowPathFlags Flags, uint AgeSeconds);

/// <summary>A tower's signed account of the list it holds. Its signature is not checked by parsing.</summary>
public sealed record FollowReport(
    byte[] KeyId, byte[] Body, byte[] Signature, uint Node, uint Boot, uint Uptime, uint AcceptedVersion,
    FollowOrigin Origin, FollowResult Result, ushort StagingNext, uint StagingVersion, ushort Count, ushort First,
    byte[] Digest, IReadOnlyList<FollowReportEntry> Entries);

public static class FollowWire
{
    public const byte HeaderType = (byte)'F';
    public const byte EntryType = (byte)'G';
    public const byte ReportType = (byte)'V';
    private const byte Version = 1;

    public const int HeaderLength = 153;
    private const int HeaderSigned = 88;
    public const int EntryLength = 97;
    public const int EntryPayload = 84;
    public const int LabelLength = 15;
    private const int LabelField = 16;
    private const int ReportFixed = 62;
    private const int ReportEntryLength = 17;
    private const int ReportOverhead = 10 + 64 + 1;
    public const int MaxReportEntries = 40;

    /// <summary>What the tower's flash holds for one list.</summary>
    public const int MaxTowers = 185;

    public const byte ReplaceSiteChange = 1;
    public const ushort NothingStaged = 0xFFFF;

    private static ReadOnlySpan<byte> HeaderTag => "RSFLIST1"u8;

    /// <summary>Printable ASCII without quotes or backslashes, clipped to what a tower stores.</summary>
    public static string CleanLabel(string label)
    {
        var clean = new StringBuilder(LabelLength);
        foreach (var c in label.Trim())
        {
            if (clean.Length == LabelLength) break;
            clean.Append(c is >= ' ' and <= '~' and not '"' and not '\\' ? c : '?');
        }
        return clean.ToString();
    }

    /// <summary>
    /// Which list this is, whatever its order and labels: SHA-256 over node and public key, sorted by node.
    /// </summary>
    public static byte[] Digest(IEnumerable<FollowedTower> towers)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> node = stackalloc byte[4];
        foreach (var tower in towers.OrderBy(t => t.Node))
        {
            BinaryPrimitives.WriteUInt32LittleEndian(node, tower.Node);
            hash.AppendData(node);
            hash.AppendData(tower.PublicKey);
        }
        return hash.GetHashAndReset();
    }

    public static byte[] Payload(FollowedTower tower)
    {
        if (tower.PublicKey.Length != TowerSigning.PublicKeyLength) throw new ArgumentException("A key is 64 bytes.");
        var bytes = new byte[EntryPayload];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, tower.Node);
        tower.PublicKey.CopyTo(bytes, 4);
        Encoding.ASCII.GetBytes(CleanLabel(tower.Label)).CopyTo(bytes, 4 + TowerSigning.PublicKeyLength);
        return bytes;
    }

    /// <summary>The header without its signature and hop byte.</summary>
    public static byte[] HeaderBody(
        ushort signerSerial, uint node, ReadOnlySpan<byte> keyId, uint listVersion, byte flags,
        ReadOnlySpan<byte> baseDigest, IReadOnlyList<FollowedTower> towers)
    {
        if (keyId.Length != TowerSigning.KeyIdLength || baseDigest.Length != 32)
            throw new ArgumentException("A key id is 8 bytes and a digest 32.");
        if (towers.Count > MaxTowers) throw new ArgumentException("Too many towers for one list.");

        var body = new byte[HeaderSigned];
        var span = body.AsSpan();
        span[0] = HeaderType;
        span[1] = Version;
        BinaryPrimitives.WriteUInt16LittleEndian(span[2..], signerSerial);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], node);
        keyId.CopyTo(span[8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], listVersion);
        span[20] = flags;
        BinaryPrimitives.WriteUInt16LittleEndian(span[22..], (ushort)towers.Count);
        baseDigest.CopyTo(span[24..]);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var tower in towers) hash.AppendData(Payload(tower));
        hash.GetHashAndReset().CopyTo(span[56..]);
        return body;
    }

    public static byte[] HeaderPreimage(ReadOnlySpan<byte> body) => [.. HeaderTag, .. body];

    public static byte[] HeaderFrame(ReadOnlySpan<byte> body, ReadOnlySpan<byte> signature)
    {
        if (body.Length != HeaderSigned || signature.Length != TowerSigning.SignatureLength)
            throw new ArgumentException("Not a header and its signature.");
        return [.. body, .. signature, 0];
    }

    public static byte[] EntryFrame(uint node, uint listVersion, int index, FollowedTower tower)
    {
        var frame = new byte[EntryLength];
        frame[0] = EntryType;
        frame[1] = Version;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(2), node);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(6), listVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10), checked((ushort)index));
        Payload(tower).CopyTo(frame, 12);
        return frame;
    }

    /// <summary>The body a tower signs (identity signature type 10, log id 0).</summary>
    public static byte[] ReportBody(FollowReport r)
    {
        var body = new byte[ReportFixed + r.Entries.Count * ReportEntryLength];
        var span = body.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, r.Node);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], r.Boot);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], r.Uptime);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], r.AcceptedVersion);
        span[16] = (byte)r.Origin;
        span[17] = (byte)r.Result;
        BinaryPrimitives.WriteUInt16LittleEndian(span[18..], r.StagingNext);
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..], r.StagingVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(span[24..], r.Count);
        BinaryPrimitives.WriteUInt16LittleEndian(span[26..], r.First);
        span[28] = (byte)r.Entries.Count;
        r.Digest.CopyTo(span[30..]);
        var at = ReportFixed;
        foreach (var entry in r.Entries)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(span[at..], entry.Node);
            entry.KeyId.CopyTo(span[(at + 4)..]);
            span[at + 12] = (byte)entry.Flags;
            BinaryPrimitives.WriteUInt32LittleEndian(span[(at + 13)..], entry.AgeSeconds);
            at += ReportEntryLength;
        }
        return body;
    }

    public static byte[] ReportFrame(ReadOnlySpan<byte> keyId, ReadOnlySpan<byte> body, ReadOnlySpan<byte> signature) =>
        [ReportType, Version, .. keyId, .. body, .. signature, 0];

    public static int ReportFrameLength(int entries) => ReportOverhead + ReportFixed + entries * ReportEntryLength;

    public static FollowReport? ParseReport(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < ReportOverhead + ReportFixed || frame[0] != ReportType || frame[1] != Version) return null;
        var body = frame[10..^65];
        var n = body[28];
        if (n > MaxReportEntries || body.Length != ReportFixed + n * ReportEntryLength) return null;
        if (body[16] > (byte)FollowOrigin.Site || body[17] > (byte)FollowResult.Refused) return null;
        var count = BinaryPrimitives.ReadUInt16LittleEndian(body[24..]);
        var first = BinaryPrimitives.ReadUInt16LittleEndian(body[26..]);
        if (count > MaxTowers || first + n > count) return null;

        var entries = new FollowReportEntry[n];
        for (var i = 0; i < n; i++)
        {
            var at = ReportFixed + i * ReportEntryLength;
            entries[i] = new FollowReportEntry(
                BinaryPrimitives.ReadUInt32LittleEndian(body[at..]), body.Slice(at + 4, 8).ToArray(),
                (FollowPathFlags)body[at + 12], BinaryPrimitives.ReadUInt32LittleEndian(body[(at + 13)..]));
        }
        return new FollowReport(
            frame.Slice(2, 8).ToArray(), body.ToArray(), frame.Slice(frame.Length - 65, 64).ToArray(),
            BinaryPrimitives.ReadUInt32LittleEndian(body), BinaryPrimitives.ReadUInt32LittleEndian(body[4..]),
            BinaryPrimitives.ReadUInt32LittleEndian(body[8..]), BinaryPrimitives.ReadUInt32LittleEndian(body[12..]),
            (FollowOrigin)body[16], (FollowResult)body[17], BinaryPrimitives.ReadUInt16LittleEndian(body[18..]),
            BinaryPrimitives.ReadUInt32LittleEndian(body[20..]), count, first, body.Slice(30, 32).ToArray(), entries);
    }
}
