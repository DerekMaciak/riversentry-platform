using System.Buffers.Binary;
using System.Text;
using RiverSentry.Contracts.Identity;

namespace RiverSentry.Contracts.Ingest;

// The bytes of POST /api/v1/ingest. docs/tower-ingest-api.md is the specification; keep them in step.
// Everything is little-endian, as on the towers.

public enum TowerEventType : byte
{
    AlarmOn = 1, AlarmOff, Arm, Disarm, CommandReceived, CommandRefused, Restart, Fault
}

public enum TowerAlarmKind : byte { None = 0, Water, Upstream, Fire, Tornado, Storm, Shooter, Drill }

public enum TowerCause : byte { Unknown = 0, WaterSensor, Relay, Phone, Cloud, Timer, Restart }

public enum TowerReality : byte { Unknown = 0, Real, Drill }

/// <summary>Firmware <c>rs_state_t</c>.</summary>
public enum TowerState : byte
{
    Init = 0, Armed, Disarmed, AlarmWater, AlarmMessage, AlarmUpstream, AlarmDrill, AlarmFire, AlarmTornado,
    AlarmStorm, AlarmShooter
}

/// <summary>One 64-byte record of the tower's event log, byte for byte as <c>rs_event_encode</c> writes it.</summary>
public sealed record TowerEventRecord
{
    public const int Length = 64;
    public const byte Unmeasured = 0xFF;

    public uint Generation { get; init; }
    public uint Sequence { get; init; }
    public uint TowerId { get; init; }
    public uint IncidentTower { get; init; }
    public uint IncidentSequence { get; init; }
    public uint ReceivedFrom { get; init; }
    public uint TimeSeconds { get; init; }
    public uint UptimeSeconds { get; init; }
    public ushort Hops { get; init; }
    public ushort PhoneSession { get; init; }
    public TowerEventType Type { get; init; }
    public TowerAlarmKind AlarmKind { get; init; }
    public TowerCause Cause { get; init; }
    public byte CauseDetail { get; init; }
    public TowerReality Reality { get; init; }
    public byte ClockQuality { get; init; }
    public byte WaterInputs { get; init; } = Unmeasured;
    public byte BatteryVoltsX10 { get; init; } = Unmeasured;
    public byte DcVoltsX10 { get; init; } = Unmeasured;

    public byte[] Encode()
    {
        var r = new byte[Length];
        r[0] = 0x45;
        r[1] = 1;
        r[2] = 1;
        void U32(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(at), v);
        U32(4, Generation);
        U32(8, Sequence);
        U32(12, TowerId);
        U32(16, IncidentTower);
        U32(20, IncidentSequence);
        U32(24, ReceivedFrom);
        U32(28, TimeSeconds);
        U32(32, UptimeSeconds);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(36), Hops);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(38), PhoneSession);
        r[40] = (byte)Type;
        r[41] = (byte)AlarmKind;
        r[42] = (byte)Cause;
        r[43] = CauseDetail;
        r[44] = (byte)Reality;
        r[45] = ClockQuality;
        r[46] = WaterInputs;
        r[47] = BatteryVoltsX10;
        r[48] = DcVoltsX10;
        U32(60, Crc32.Of(r.AsSpan(0, 60)));
        return r;
    }

    /// <summary>Null when the record is damaged or is not an event record.</summary>
    public static TowerEventRecord? Decode(ReadOnlySpan<byte> r)
    {
        if (r.Length != Length || r[0] != 0x45 || r[1] != 1 || r[2] != 1) return null;
        if (BinaryPrimitives.ReadUInt32LittleEndian(r[60..]) != Crc32.Of(r[..60])) return null;

        static uint U32(ReadOnlySpan<byte> s, int at) => BinaryPrimitives.ReadUInt32LittleEndian(s[at..]);
        return new TowerEventRecord
        {
            Generation = U32(r, 4), Sequence = U32(r, 8), TowerId = U32(r, 12), IncidentTower = U32(r, 16),
            IncidentSequence = U32(r, 20), ReceivedFrom = U32(r, 24), TimeSeconds = U32(r, 28),
            UptimeSeconds = U32(r, 32), Hops = BinaryPrimitives.ReadUInt16LittleEndian(r[36..]),
            PhoneSession = BinaryPrimitives.ReadUInt16LittleEndian(r[38..]), Type = (TowerEventType)r[40],
            AlarmKind = (TowerAlarmKind)r[41], Cause = (TowerCause)r[42], CauseDetail = r[43],
            Reality = (TowerReality)r[44], ClockQuality = r[45], WaterInputs = r[46], BatteryVoltsX10 = r[47],
            DcVoltsX10 = r[48]
        };
    }
}

/// <summary>Firmware <c>rs_health_wire_t</c> (24 bytes). Format 0 means "no report".</summary>
public sealed record TowerHealth(
    byte Format = 0, byte Overall = 0, ushort FullTestAgeMinutes = 0xFFFF, uint FaultMask = 0, uint PassMask = 0,
    uint UnknownMask = 0, uint FirmwareMask = 0, uint ConfigMask = 0);

/// <summary>The newest measured state of one tower (40 bytes).</summary>
public sealed record TowerStatusBlock
{
    public const int Length = 40;
    public const uint AgeUnknown = 0xFFFFFFFF;

    /// <summary>Seconds since the tower measured this, as far as the uploader knows.</summary>
    public uint AgeSeconds { get; init; }
    public uint UptimeSeconds { get; init; }
    public TowerState State { get; init; }
    public byte WaterInputs { get; init; } = TowerEventRecord.Unmeasured;
    public byte BatteryVoltsX10 { get; init; } = TowerEventRecord.Unmeasured;
    public byte DcVoltsX10 { get; init; } = TowerEventRecord.Unmeasured;
    public uint FirmwareVersion { get; init; }
    public TowerHealth Health { get; init; } = new();
}

/// <summary>What a tower knows about a phone session. Everything but the bond and role is the phone's own claim.</summary>
public sealed record TowerPhoneRecord
{
    public const int NoLocation = int.MaxValue;

    public ushort Session { get; init; }
    public byte Role { get; init; }
    public uint BondId { get; init; }
    public uint PhoneTimeSeconds { get; init; }
    public int LatitudeE7 { get; init; } = NoLocation;
    public int LongitudeE7 { get; init; } = NoLocation;
    public string InstallId { get; init; } = "";
    public string Manufacturer { get; init; } = "";
    public string Model { get; init; } = "";
    public string Os { get; init; } = "";
    public string AppVersion { get; init; } = "";
    public string Person { get; init; } = "";

    /// <summary>SHA-256 of the record as it was received (set by decoding): what a phone signature covers.</summary>
    public byte[]? ContentHash { get; init; }

    /// <summary>The record's bytes on the wire, without any signature.</summary>
    public byte[] ToBytes()
    {
        var w = new MemoryStream();
        using (var b = new BinaryWriter(w, Encoding.UTF8, leaveOpen: true)) IngestRequest.WritePhone(b, this);
        return w.ToArray();
    }
}

/// <summary>Everything one upload says about one tower.</summary>
public sealed record TowerSection
{
    public uint NodeId { get; init; }

    /// <summary>Random number made when the event log was empty; 0 if the firmware has none.</summary>
    public uint LogId { get; init; }

    /// <summary>Oldest event the tower can still send; 0 = unknown. Older ones are gone for good.</summary>
    public uint FirstAvailable { get; init; }

    /// <summary>Newest event number the tower has written; 0 = none or unknown.</summary>
    public uint Newest { get; init; }

    public IReadOnlyList<byte[]> Events { get; init; } = [];
    public IReadOnlyList<TowerPhoneRecord> Phones { get; init; } = [];
    public TowerStatusBlock? Status { get; init; }

    // Version 2. A list is either empty or as long as its records; null means that one is not signed.
    public IReadOnlyList<RecordSignature?> EventSignatures { get; init; } = [];
    public IReadOnlyList<RecordSignature?> PhoneSignatures { get; init; } = [];
    public StatusSignature? StatusSignature { get; init; }

    public bool IsSigned => StatusSignature is not null || EventSignatures.Any(s => s is not null)
        || PhoneSignatures.Any(s => s is not null);
}

public sealed record IngestRequest(uint GatewayNodeId, IReadOnlyList<TowerSection> Sections)
{
    public const int MaxBytes = 64 * 1024;
    private static ReadOnlySpan<byte> Magic => "RSU1"u8;

    /// <summary>Version 1 has no signatures; it is sent when nothing is signed and accepted for good.</summary>
    public byte[] Encode()
    {
        var version = (byte)(Sections.Any(s => s.IsSigned) ? 2 : 1);
        var w = new MemoryStream();
        using var b = new BinaryWriter(w, Encoding.UTF8, leaveOpen: true);
        b.Write(Magic);
        b.Write(version);
        b.Write((byte)0);
        b.Write((ushort)Sections.Count);
        b.Write(GatewayNodeId);
        b.Write(0u);
        foreach (var s in Sections)
        {
            b.Write(s.NodeId);
            b.Write(s.LogId);
            b.Write(s.FirstAvailable);
            b.Write(s.Newest);
            b.Write((byte)s.Events.Count);
            b.Write((byte)s.Phones.Count);
            b.Write((byte)(s.Status is null ? 0 : 1));
            b.Write((byte)0);
            for (var i = 0; i < s.Events.Count; i++)
            {
                b.Write(s.Events[i]);
                if (version == 2) WriteSignature(b, i < s.EventSignatures.Count ? s.EventSignatures[i] : null);
            }
            for (var i = 0; i < s.Phones.Count; i++)
            {
                WritePhone(b, s.Phones[i]);
                if (version == 2) WriteSignature(b, i < s.PhoneSignatures.Count ? s.PhoneSignatures[i] : null);
            }
            if (s.Status is { } st)
            {
                WriteStatus(b, st);
                if (version != 2) continue;
                var signed = s.StatusSignature;
                WriteSignature(b, signed is null ? null : new RecordSignature(signed.KeyId, signed.Signature));
                if (signed is null) continue;
                b.Write(signed.BootCounter);
                b.Write(signed.ClockQuality);
                b.Write(signed.TimeSeconds);
            }
        }
        return w.ToArray();
    }

    /// <summary>Null when the bytes are not exactly a well-formed request: nothing in part of one is used.</summary>
    public static IngestRequest? Decode(byte[] data)
    {
        if (data.Length is < 16 or > MaxBytes) return null;
        try
        {
            using var b = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            if (!b.ReadBytes(4).AsSpan().SequenceEqual(Magic)) return null;
            var version = b.ReadByte();
            if (version is not (1 or 2) || b.ReadByte() != 0) return null;
            var count = b.ReadUInt16();
            var gateway = b.ReadUInt32();
            if (b.ReadUInt32() != 0) return null;

            var sections = new List<TowerSection>();
            for (var i = 0; i < count; i++)
            {
                uint node = b.ReadUInt32(), log = b.ReadUInt32(), first = b.ReadUInt32(), newest = b.ReadUInt32();
                byte events = b.ReadByte(), phones = b.ReadByte(), status = b.ReadByte();
                if (b.ReadByte() != 0 || status > 1) return null;

                var records = new List<byte[]>(events);
                var recordSignatures = new List<RecordSignature?>();
                for (var e = 0; e < events; e++)
                {
                    records.Add(Exactly(b, TowerEventRecord.Length));
                    if (version != 2) continue;
                    if (!ReadSignature(b, out var signature)) return null;
                    recordSignatures.Add(signature);
                }
                var people = new List<TowerPhoneRecord>(phones);
                var phoneSignatures = new List<RecordSignature?>();
                for (var p = 0; p < phones; p++)
                {
                    if (ReadPhone(b) is not { } phone) return null;
                    people.Add(phone);
                    if (version != 2) continue;
                    if (!ReadSignature(b, out var signature)) return null;
                    phoneSignatures.Add(signature);
                }

                TowerStatusBlock? block = null;
                StatusSignature? statusSignature = null;
                if (status == 1)
                {
                    block = ReadStatus(b);
                    if (version == 2)
                    {
                        if (!ReadSignature(b, out var signature)) return null;
                        if (signature is not null)
                        {
                            var boot = b.ReadUInt32();
                            var quality = b.ReadByte();
                            statusSignature = new StatusSignature(
                                signature.KeyId, signature.Signature, boot, quality, b.ReadUInt32());
                        }
                    }
                }

                sections.Add(new TowerSection
                {
                    NodeId = node, LogId = log, FirstAvailable = first, Newest = newest, Events = records,
                    Phones = people, Status = block, EventSignatures = recordSignatures,
                    PhoneSignatures = phoneSignatures, StatusSignature = statusSignature
                });
            }

            return b.BaseStream.Position == data.Length ? new IngestRequest(gateway, sections) : null;
        }
        catch (EndOfStreamException)
        {
            return null;
        }
    }

    private static byte[] Exactly(BinaryReader b, int length)
    {
        var bytes = b.ReadBytes(length);
        return bytes.Length == length ? bytes : throw new EndOfStreamException();
    }

    private static void WriteSignature(BinaryWriter b, RecordSignature? signature)
    {
        b.Write((byte)(signature is null ? 0 : 1));
        if (signature is null) return;
        if (signature.KeyId.Length != TowerSigning.KeyIdLength || signature.Signature.Length != TowerSigning.SignatureLength)
            throw new ArgumentException("A signature has the wrong length.");
        b.Write(signature.KeyId);
        b.Write(signature.Signature);
    }

    private static bool ReadSignature(BinaryReader b, out RecordSignature? signature)
    {
        signature = null;
        var flag = b.ReadByte();
        if (flag > 1) return false;
        if (flag == 1)
            signature = new RecordSignature(
                Exactly(b, TowerSigning.KeyIdLength), Exactly(b, TowerSigning.SignatureLength));
        return true;
    }

    internal static void WritePhone(BinaryWriter b, TowerPhoneRecord p)
    {
        var body = new MemoryStream();
        using (var w = new BinaryWriter(body, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(p.Role);
            w.Write((byte)0);
            w.Write(p.BondId);
            w.Write(p.PhoneTimeSeconds);
            w.Write(p.LatitudeE7);
            w.Write(p.LongitudeE7);
            foreach (var text in new[] { p.InstallId, p.Manufacturer, p.Model, p.Os, p.AppVersion, p.Person })
            {
                var bytes = Encoding.UTF8.GetBytes(text);
                w.Write((byte)Math.Min(bytes.Length, 255));
                w.Write(bytes, 0, Math.Min(bytes.Length, 255));
            }
        }
        b.Write(p.Session);
        b.Write((ushort)body.Length);
        b.Write(body.ToArray());
    }

    private static TowerPhoneRecord? ReadPhone(BinaryReader b)
    {
        var session = b.ReadUInt16();
        var body = Exactly(b, b.ReadUInt16());
        var hash = System.Security.Cryptography.SHA256.HashData(
            (byte[])[(byte)session, (byte)(session >> 8), (byte)body.Length, (byte)(body.Length >> 8), .. body]);
        using var r = new BinaryReader(new MemoryStream(body), Encoding.UTF8);
        var role = r.ReadByte();
        r.ReadByte();
        var phone = new TowerPhoneRecord
        {
            Session = session, Role = role, BondId = r.ReadUInt32(), PhoneTimeSeconds = r.ReadUInt32(),
            LatitudeE7 = r.ReadInt32(), LongitudeE7 = r.ReadInt32()
        };
        var texts = new string[6];
        for (var i = 0; i < texts.Length; i++) texts[i] = Encoding.UTF8.GetString(Exactly(r, r.ReadByte()));
        // Bytes left over are fields a newer firmware added: ignored.
        return phone with
        {
            InstallId = texts[0], Manufacturer = texts[1], Model = texts[2], Os = texts[3], AppVersion = texts[4],
            Person = texts[5], ContentHash = hash
        };
    }

    /// <summary>The 40 bytes of a status block.</summary>
    public static byte[] StatusBytes(TowerStatusBlock status)
    {
        var w = new MemoryStream();
        using (var b = new BinaryWriter(w, Encoding.UTF8, leaveOpen: true)) WriteStatus(b, status);
        return w.ToArray();
    }

    private static void WriteStatus(BinaryWriter b, TowerStatusBlock s)
    {
        b.Write(s.AgeSeconds);
        b.Write(s.UptimeSeconds);
        b.Write((byte)s.State);
        b.Write(s.WaterInputs);
        b.Write(s.BatteryVoltsX10);
        b.Write(s.DcVoltsX10);
        b.Write(s.FirmwareVersion);
        b.Write(s.Health.Format);
        b.Write(s.Health.Overall);
        b.Write(s.Health.FullTestAgeMinutes);
        b.Write(s.Health.FaultMask);
        b.Write(s.Health.PassMask);
        b.Write(s.Health.UnknownMask);
        b.Write(s.Health.FirmwareMask);
        b.Write(s.Health.ConfigMask);
    }

    private static TowerStatusBlock ReadStatus(BinaryReader b) => new()
    {
        AgeSeconds = b.ReadUInt32(), UptimeSeconds = b.ReadUInt32(), State = (TowerState)b.ReadByte(),
        WaterInputs = b.ReadByte(), BatteryVoltsX10 = b.ReadByte(), DcVoltsX10 = b.ReadByte(),
        FirmwareVersion = b.ReadUInt32(),
        Health = new TowerHealth(b.ReadByte(), b.ReadByte(), b.ReadUInt16(), b.ReadUInt32(), b.ReadUInt32(),
            b.ReadUInt32(), b.ReadUInt32(), b.ReadUInt32())
    };
}

public enum ReceiptCode : byte
{
    Ok = 0,
    /// <summary>No such tower among those the uploader may report for. Keep the data.</summary>
    UnknownTower = 1,
    /// <summary>Some records were damaged or named another tower; they are not covered by the receipt.</summary>
    BadRecord = 2,
    /// <summary>The server could not save this tower's part. Send it again.</summary>
    TryAgain = 3,
    /// <summary>Stored, but not verified: it is shown as unverified and the tower keeps its copy.</summary>
    NotVerified = 4
}

/// <param name="SavedUpTo">Every event up to and including this number is saved or was declared gone.</param>
/// <param name="Missing">Numbers above <paramref name="SavedUpTo"/> to send again.</param>
public sealed record TowerReceipt(
    uint NodeId, uint LogId, uint SavedUpTo, ReceiptCode Code, IReadOnlyList<(uint From, uint To)> Missing)
{
    public const int MaxGaps = 8;
}

public sealed record IngestResponse(uint ServerTimeSeconds, IReadOnlyList<TowerReceipt> Receipts)
{
    private static ReadOnlySpan<byte> Magic => "RSR1"u8;

    public byte[] Encode()
    {
        var w = new MemoryStream();
        using var b = new BinaryWriter(w, Encoding.UTF8, leaveOpen: true);
        b.Write(Magic);
        b.Write((byte)1);
        b.Write((byte)0);
        b.Write((ushort)Receipts.Count);
        b.Write(ServerTimeSeconds);
        foreach (var r in Receipts)
        {
            b.Write(r.NodeId);
            b.Write(r.LogId);
            b.Write(r.SavedUpTo);
            b.Write((byte)r.Code);
            b.Write((byte)r.Missing.Count);
            b.Write((ushort)0);
            foreach (var (from, to) in r.Missing)
            {
                b.Write(from);
                b.Write(to);
            }
        }
        return w.ToArray();
    }

    public static IngestResponse Decode(byte[] data)
    {
        using var b = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
        if (!b.ReadBytes(4).AsSpan().SequenceEqual(Magic) || b.ReadByte() != 1) throw new FormatException("Not a receipt.");
        b.ReadByte();
        var count = b.ReadUInt16();
        var time = b.ReadUInt32();
        var receipts = new List<TowerReceipt>();
        for (var i = 0; i < count; i++)
        {
            uint node = b.ReadUInt32(), log = b.ReadUInt32(), upto = b.ReadUInt32();
            var code = (ReceiptCode)b.ReadByte();
            var gaps = b.ReadByte();
            b.ReadUInt16();
            var missing = new List<(uint, uint)>();
            for (var g = 0; g < gaps; g++) missing.Add((b.ReadUInt32(), b.ReadUInt32()));
            receipts.Add(new TowerReceipt(node, log, upto, code, missing));
        }
        return new IngestResponse(time, receipts);
    }
}

/// <summary>CRC-32 (IEEE, reflected), as the tower's event log uses.</summary>
public static class Crc32
{
    public static uint Of(ReadOnlySpan<byte> data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var value in data)
        {
            c ^= value;
            for (var i = 0; i < 8; i++) c = (c & 1) != 0 ? (c >> 1) ^ 0xEDB88320u : c >> 1;
        }
        return ~c;
    }
}

/// <summary>A tower's LoRa node number: FNV-1a of its six MAC bytes, as <c>secure_lora_node_id_for_mac</c>.</summary>
public static class TowerNodeId
{
    public static uint? FromMac(string? mac)
    {
        var hex = mac?.Replace(":", "").Replace("-", "");
        if (hex is not { Length: 12 } || !hex.All(Uri.IsHexDigit)) return null;

        var bytes = Convert.FromHexString(hex);
        if (bytes.All(b => b == 0)) return null;
        var hash = 2166136261u;
        foreach (var b in bytes) hash = unchecked((hash ^ b) * 16777619u);
        return hash is 0 or 0xFFFFFFFF ? hash ^ 0xA5A55A5Au : hash;
    }

    public static string Text(uint node) => node.ToString("X8");
}

/// <summary>Tower keys: "rst_{key id}_{secret}". The platform stores only a hash of the secret.</summary>
public static class TowerKeyText
{
    public static (string Text, string SecretHash) Create(Guid keyId)
    {
        var secret = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '.');
        return ($"rst_{keyId:N}_{secret}", Hash(secret));
    }

    public static string Hash(string secret) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    public static (Guid KeyId, string Secret)? Parse(string? text)
    {
        var parts = text?.Split('_');
        return parts is ["rst", { Length: 32 } id, { Length: >= 20 and <= 100 } secret] && Guid.TryParseExact(id, "N", out var keyId)
            ? (keyId, secret)
            : null;
    }
}
