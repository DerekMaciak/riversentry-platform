using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Contracts.Remote;
using RiverSentry.TowerSimulator;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>Test keys for the command chain, made for each run.</summary>
internal sealed class RemoteKeys
{
    public SimulatorKey Root { get; } = SimulatorKey.Create();
    public SimulatorKey Permanent { get; } = SimulatorKey.Create();
    public string CommandKey { get; }
    public byte[] CommandCertificate { get; }
    public byte[] PermanentCertificate { get; }

    public RemoteKeys()
    {
        using var command = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var q = command.ExportParameters(false).Q;
        CommandKey = Convert.ToBase64String(command.ExportPkcs8PrivateKey());
        CommandCertificate = Certificate(RemoteWire.CommandRole, [.. q.X!, .. q.Y!]);
        PermanentCertificate = Certificate(RemoteWire.PermanentRole, Permanent.PublicKey);
    }

    private byte[] Certificate(byte role, byte[] publicKey)
    {
        byte[] body = [(byte)'K', 1, role, 0, 1, 0, .. publicKey];
        var full = new byte[RemoteWire.CertificateLength];
        body.CopyTo(full, 0);
        return [.. body, .. Root.Sign(RemoteWire.CertificatePreimage(full))];
    }
}

/// <summary>
/// A tower's side of remote commands, as far as the platform can see it. It checks the signature, key, boot,
/// deadline and number as the firmware does, so a command the platform builds badly is not answered.
/// </summary>
internal sealed class RemoteTower(string mac, string uploadKey, SimulatorKey identity)
{
    private readonly List<byte[]> _answers = [];
    private RemoteCertificate? _command;
    private RemoteCertificate? _permanent;

    public string UploadKey => uploadKey;
    public SimulatorKey Identity { get; set; } = identity;
    public uint Node { get; } = TowerNodeId.FromMac(mac)!.Value;
    public uint Boot { get; set; } = 5;
    public uint Uptime { get; set; } = 1000;
    public RemoteDisableKind Disable { get; set; }
    public uint Left { get; private set; }
    public bool PermanentPending { get; private set; }
    public uint DisableMark { get; private set; }
    public uint AlarmMark { get; private set; }

    /// <summary>What it answers to the next commands instead of applying them.</summary>
    public RemoteResult? Refuses { get; set; }

    /// <summary>Command frames it has been given, for itself or to carry.</summary>
    public List<byte[]> Received { get; } = [];

    public List<byte[]> Carried { get; } = [];
    public int Receipts { get; private set; }
    public int Certificates { get; private set; }

    public byte[] Answer(uint number, RemoteAction action, RemoteResult result, SimulatorKey? signer = null)
    {
        var key = signer ?? Identity;
        var body = new byte[RemoteWire.BodyLength];
        var b = body.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(b, Node);
        BinaryPrimitives.WriteUInt32LittleEndian(b[4..], number);
        BinaryPrimitives.WriteUInt16LittleEndian(b[8..], _command?.Serial ?? 0);
        b[10] = (byte)action;
        b[11] = (byte)result;
        b[12] = (byte)(Disable == 0 ? TowerState.Armed : TowerState.Disarmed);
        b[14] = (byte)Disable;
        b[15] = (byte)(PermanentPending ? 2 : 0);
        BinaryPrimitives.WriteUInt32LittleEndian(b[16..], Left);
        BinaryPrimitives.WriteUInt32LittleEndian(b[20..], Boot);
        BinaryPrimitives.WriteUInt32LittleEndian(b[24..], Uptime);
        BinaryPrimitives.WriteUInt32LittleEndian(b[28..], DisableMark);
        BinaryPrimitives.WriteUInt32LittleEndian(b[32..], AlarmMark);
        BinaryPrimitives.WriteUInt16LittleEndian(b[36..], _permanent?.Serial ?? 0);

        var signature = key.SignRecord(SignedMessage.CommandResult, Node, 0, body).Signature;
        return [(byte)'Y', 1, .. key.KeyId, .. body, .. signature, 0];
    }

    public byte[] Status() => Answer(0, RemoteAction.None, RemoteResult.Status);

    /// <summary>Answers not yet receipted, as a phone would read them.</summary>
    public IReadOnlyList<byte[]> Answers => [.. _answers];

    public async Task<HttpStatusCode> PollAsync(HttpClient client, params byte[][] carriedAnswers)
    {
        Uptime += 30;
        var records = RemoteWire.EncodeRecords([Status(), .. _answers, .. carriedAnswers]);
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/tower-commands")
        {
            Content = new ByteArrayContent(records)
        };
        request.Headers.Authorization = new("Tower", uploadKey);
        using var response = await client.SendAsync(request);
        if (!response.IsSuccessStatusCode) return response.StatusCode;

        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length <= 1024, "The reply is too long for a tower.");
        foreach (var frame in RemoteWire.DecodeRecords(bytes)!) Receive(frame);
        return response.StatusCode;
    }

    public void Receive(byte[] frame)
    {
        if (frame[0] == RemoteWire.CertificateType)
        {
            var certificate = RemoteWire.ParseCertificate(frame)!;
            Certificates++;
            if (certificate.Role == RemoteWire.CommandRole) _command = certificate;
            else _permanent = certificate;
        }
        else if (frame[0] == RemoteWire.ReceiptType)
        {
            Receipts++;
            _answers.RemoveAll(a => RemoteWire.ParseAnswer(a) is { } x
                && x.Node == BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(2))
                && x.Number == BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(6)));
        }
        else
        {
            var parsed = RemoteWire.ParseCommand(frame)!;
            if (parsed.Fields.Node != Node) Carried.Add(frame);
            else Apply(parsed, frame);
        }
    }

    private void Apply(RemoteParsedCommand c, byte[] frame)
    {
        var f = c.Fields;
        Received.Add(frame);
        // No certificate or a bad signature: no answer at all.
        if (_command is null || f.SignerSerial != _command.Serial
            || !TowerSigning.Verify(_command.PublicKey, RemoteWire.CommandPreimage(c.Signed), c.Signature))
            return;
        if (c.PermanentSignature is { } permanent && (_permanent is null || !TowerSigning.Verify(_permanent.PublicKey,
                RemoteWire.PermanentPreimage(f.Reason, f.Node, f.KeyId, f.Number, f.Parameter), permanent)))
            return;

        var alarm = f.Action == RemoteAction.AlarmOff;
        var result = !f.KeyId.AsSpan().SequenceEqual(Identity.KeyId) ? RemoteResult.WrongKey
            : f.Boot != Boot ? RemoteResult.Restarted
            : f.Deadline < Uptime ? RemoteResult.Expired
            : f.Deadline - Uptime > (alarm ? 900u : 3900u) ? RemoteResult.TooFar
            : f.Number <= (alarm ? AlarmMark : DisableMark) ? RemoteResult.OldNumber
            : Refuses ?? RemoteResult.Applied;
        if (result is RemoteResult.Applied or >= RemoteResult.Limit and not RemoteResult.TooFar)
        {
            if (alarm) AlarmMark = f.Number;
            else DisableMark = f.Number;
        }
        if (result == RemoteResult.Applied && !alarm)
        {
            var signed = c.PermanentSignature is not null;
            Disable = f.Action == RemoteAction.Enable ? RemoteDisableKind.None
                : signed ? RemoteDisableKind.Permanent : RemoteDisableKind.Timed;
            Left = Disable == RemoteDisableKind.Timed
                ? (uint)((f.Action == RemoteAction.Disable ? f.Parameter : 72) * 3600) : 0;
            PermanentPending = f.Action == RemoteAction.Permanent && !signed;
        }
        _answers.Add(Answer(f.Number, f.Action, result));
    }
}
