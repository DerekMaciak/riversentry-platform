using System.Buffers.Binary;

namespace RiverSentry.Contracts.Remote;

public enum RemoteAction : byte { None = 0, AlarmOff = 1, Disable = 2, Permanent = 3, Enable = 4 }

public enum RemoteResult : byte
{
    Status = 0, Applied, Expired, Restarted, OldNumber, WrongKey, Limit, CannotSave, NotInThatIncident, TooFar,
    Invalid, AlreadyPermanent, Ended, LocalEnable
}

public enum RemoteDisableKind : byte { None = 0, Timed = 1, Permanent = 2 }

public readonly record struct RemoteIncident(uint Origin, uint Sequence);

/// <param name="Frame">The whole certificate as it is sent to towers.</param>
public sealed record RemoteCertificate(byte Role, ushort Serial, byte[] PublicKey, byte[] Signature, byte[] Frame);

public sealed record RemoteCommandFields(
    RemoteAction Action, byte Reason, ushort SignerSerial, uint Node, byte[] KeyId, uint Number, uint Boot,
    uint Deadline, byte Parameter, IReadOnlyList<RemoteIncident> Incidents);

/// <param name="Signed">What the command-key signature covers.</param>
public sealed record RemoteParsedCommand(
    RemoteCommandFields Fields, byte[]? PermanentSignature, byte[] Signature, byte[] Signed);

/// <summary>A tower's answer. Its signature is not checked by parsing.</summary>
public sealed record RemoteAnswer(
    byte[] KeyId, byte[] Body, byte[] Signature, uint Node, uint Number, ushort SignerSerial, RemoteAction Action,
    RemoteResult Result, byte State, byte Water, RemoteDisableKind Disable, byte Flags, uint LeftSeconds, uint Boot,
    uint Uptime, uint DisableMark, uint AlarmMark, ushort PermanentSerial, ushort BadSignatures)
{
    public bool StoreFault => (Flags & 1) != 0;
    public bool PermanentPending => (Flags & 2) != 0;
}

/// <summary>The frames of docs/remote-commands-tower-contract.md (firmware). Integers are little-endian.</summary>
public static class RemoteWire
{
    public const byte CertificateType = (byte)'K';
    public const byte CommandType = (byte)'X';
    public const byte AnswerType = (byte)'Y';
    public const byte ReceiptType = (byte)'Z';
    private const byte Version = 1;

    public const byte CommandRole = 1;
    public const byte PermanentRole = 2;

    public const int CertificateLength = 134;
    public const int AnswerLength = 115;
    public const int ReceiptLength = 12;
    public const int BodyLength = 40;
    public const int SignatureLength = 64;
    public const int MaxIncidents = 8;
    public const int CommandMax = 161;
    private const int CommandFixed = 32;

    private static ReadOnlySpan<byte> CertificateTag => "RSCERT1\0"u8;
    private static ReadOnlySpan<byte> CommandTag => "RSCMD1\0\0"u8;
    private static ReadOnlySpan<byte> PermanentTag => "RSPERM1\0"u8;

    private static byte[] Join(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        var all = new byte[a.Length + b.Length];
        a.CopyTo(all);
        b.CopyTo(all.AsSpan(a.Length));
        return all;
    }

    public static RemoteCertificate? ParseCertificate(ReadOnlySpan<byte> frame)
    {
        if (frame.Length != CertificateLength || frame[0] != CertificateType || frame[1] != Version
            || frame[2] is not (CommandRole or PermanentRole) || frame[3] != 0)
            return null;
        var serial = BinaryPrimitives.ReadUInt16LittleEndian(frame[4..]);
        return serial == 0 ? null
            : new RemoteCertificate(frame[2], serial, frame[6..70].ToArray(), frame[70..].ToArray(), frame.ToArray());
    }

    /// <summary>What a root key signs.</summary>
    public static byte[] CertificatePreimage(ReadOnlySpan<byte> certificate) =>
        Join(CertificateTag, certificate[..70]);

    /// <summary>The command without its signature and hop byte.</summary>
    public static byte[] CommandBody(RemoteCommandFields c, byte[]? permanentSignature = null)
    {
        if (c.KeyId.Length != 8) throw new ArgumentException("A key id is 8 bytes.");
        if (c.Incidents.Count > MaxIncidents) throw new ArgumentException("Too many incidents.");
        if (permanentSignature is not null
            && (permanentSignature.Length != SignatureLength || c.Action != RemoteAction.Permanent))
            throw new ArgumentException("Only a permanent disable carries a second signature.");

        var body = new byte[CommandFixed + c.Incidents.Count * 8 + (permanentSignature?.Length ?? 0)];
        var span = body.AsSpan();
        span[0] = CommandType;
        span[1] = Version;
        span[2] = (byte)c.Action;
        span[3] = c.Reason;
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], c.SignerSerial);
        BinaryPrimitives.WriteUInt32LittleEndian(span[6..], c.Node);
        c.KeyId.CopyTo(span[10..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[18..], c.Number);
        BinaryPrimitives.WriteUInt32LittleEndian(span[22..], c.Boot);
        BinaryPrimitives.WriteUInt32LittleEndian(span[26..], c.Deadline);
        span[30] = c.Parameter;
        span[31] = (byte)c.Incidents.Count;
        var at = CommandFixed;
        foreach (var incident in c.Incidents)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(span[at..], incident.Origin);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(at + 4)..], incident.Sequence);
            at += 8;
        }
        permanentSignature?.CopyTo(span[at..]);
        return body;
    }

    public static byte[] CommandPreimage(ReadOnlySpan<byte> body) => Join(CommandTag, body);

    /// <summary>The frame as sent: body, signature, hop count 0.</summary>
    public static byte[] CommandFrame(ReadOnlySpan<byte> body, ReadOnlySpan<byte> signature)
    {
        if (signature.Length != SignatureLength) throw new ArgumentException("A signature is 64 bytes.");
        var frame = new byte[body.Length + SignatureLength + 1];
        body.CopyTo(frame);
        signature.CopyTo(frame.AsSpan(body.Length));
        return frame;
    }

    public static RemoteParsedCommand? ParseCommand(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < CommandFixed + SignatureLength + 1 || frame.Length > CommandMax
            || frame[0] != CommandType || frame[1] != Version)
            return null;
        var count = frame[31];
        if (count > MaxIncidents) return null;
        var at = CommandFixed + count * 8;
        var rest = frame.Length - at - SignatureLength - 1;
        if (rest != 0 && (rest != SignatureLength || frame[2] != (byte)RemoteAction.Permanent)) return null;

        var incidents = new RemoteIncident[count];
        for (var i = 0; i < count; i++)
            incidents[i] = new RemoteIncident(
                BinaryPrimitives.ReadUInt32LittleEndian(frame[(CommandFixed + i * 8)..]),
                BinaryPrimitives.ReadUInt32LittleEndian(frame[(CommandFixed + i * 8 + 4)..]));
        var signedLength = at + rest;
        return new RemoteParsedCommand(
            new RemoteCommandFields((RemoteAction)frame[2], frame[3],
                BinaryPrimitives.ReadUInt16LittleEndian(frame[4..]),
                BinaryPrimitives.ReadUInt32LittleEndian(frame[6..]), frame[10..18].ToArray(),
                BinaryPrimitives.ReadUInt32LittleEndian(frame[18..]),
                BinaryPrimitives.ReadUInt32LittleEndian(frame[22..]),
                BinaryPrimitives.ReadUInt32LittleEndian(frame[26..]), frame[30], incidents),
            rest == 0 ? null : frame.Slice(at, SignatureLength).ToArray(),
            frame.Slice(signedLength, SignatureLength).ToArray(),
            frame[..signedLength].ToArray());
    }

    /// <summary>
    /// What the permanent key signs. It leaves out the deadline and boot, so a command can be signed again
    /// after a tower restarts without the security key.
    /// </summary>
    public static byte[] PermanentPreimage(
        byte reason, uint node, ReadOnlySpan<byte> keyId, uint number, byte parameter)
    {
        var bytes = new byte[8 + 19];
        PermanentTag.CopyTo(bytes);
        var m = bytes.AsSpan(8);
        m[0] = (byte)RemoteAction.Permanent;
        m[1] = reason;
        BinaryPrimitives.WriteUInt32LittleEndian(m[2..], node);
        keyId.CopyTo(m[6..]);
        BinaryPrimitives.WriteUInt32LittleEndian(m[14..], number);
        m[18] = parameter;
        return bytes;
    }

    public static RemoteAnswer? ParseAnswer(ReadOnlySpan<byte> frame)
    {
        if (frame.Length != AnswerLength || frame[0] != AnswerType || frame[1] != Version) return null;
        var body = frame.Slice(10, BodyLength);
        static uint U32(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b[at..]);
        static ushort U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);
        if (body[14] > 2) return null;
        return new RemoteAnswer(
            frame.Slice(2, 8).ToArray(), body.ToArray(), frame.Slice(50, SignatureLength).ToArray(),
            U32(body, 0), U32(body, 4), U16(body, 8), (RemoteAction)body[10], (RemoteResult)body[11], body[12],
            body[13], (RemoteDisableKind)body[14], body[15], U32(body, 16), U32(body, 20), U32(body, 24),
            U32(body, 28), U32(body, 32), U16(body, 36), U16(body, 38));
    }

    public static byte[] Receipt(uint node, uint number, RemoteAction action)
    {
        var frame = new byte[ReceiptLength];
        frame[0] = ReceiptType;
        frame[1] = Version;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(2), node);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(6), number);
        frame[10] = (byte)action;
        return frame;
    }

    // The internet request and reply: records of a 2-byte length and a frame.

    public static byte[] EncodeRecords(IEnumerable<byte[]> frames)
    {
        using var all = new MemoryStream();
        Span<byte> length = stackalloc byte[2];
        foreach (var frame in frames)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(length, checked((ushort)frame.Length));
            all.Write(length);
            all.Write(frame);
        }
        return all.ToArray();
    }

    /// <summary>Null when the bytes are not whole records.</summary>
    public static List<byte[]>? DecodeRecords(ReadOnlySpan<byte> bytes)
    {
        var frames = new List<byte[]>();
        while (bytes.Length > 0)
        {
            if (bytes.Length < 2) return null;
            var length = BinaryPrimitives.ReadUInt16LittleEndian(bytes);
            if (length == 0 || length > bytes.Length - 2) return null;
            frames.Add(bytes.Slice(2, length).ToArray());
            bytes = bytes[(2 + length)..];
        }
        return frames;
    }
}
