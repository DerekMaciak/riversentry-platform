using System.Buffers.Binary;
using System.Security.Cryptography;
using RiverSentry.Contracts.Follow;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Contracts.Remote;
using RiverSentry.TowerSimulator;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>
/// A following tower as docs/follow-list-contract.md says it behaves: it checks the platform's signature, takes a
/// list only when what it holds is what the platform said it holds, never replaces a change made on site unless
/// told to, and signs what it then holds. No firmware does this yet.
/// </summary>
internal sealed class FollowerTower(string mac, string uploadKey, SimulatorKey identity)
{
    private RemoteCertificate? _command;
    private (byte[] Header, FollowedTower?[] Entries, byte[][] Payloads)? _staged;

    public uint Node { get; } = TowerNodeId.FromMac(mac)!.Value;
    public SimulatorKey Identity { get; set; } = identity;
    public uint Boot { get; set; } = 3;
    public uint Uptime { get; set; } = 500;
    public List<FollowedTower> List { get; private set; } = [];
    public FollowOrigin Origin { get; private set; }
    public uint Accepted { get; private set; }
    public FollowResult Result { get; private set; }
    public Dictionary<uint, (FollowPathFlags Flags, uint Age)> Paths { get; } = [];
    public int Refusals { get; private set; }

    public void ChangeOnSite(params FollowedTower[] towers)
    {
        List = [.. towers.OrderBy(t => t.Node)];
        (Origin, _staged) = (FollowOrigin.Site, null);
    }

    public byte[] Digest => FollowWire.Digest(List);

    /// <summary>Its signed report, in as many frames as the entries need.</summary>
    public IReadOnlyList<byte[]> Reports(int perPage = FollowWire.MaxReportEntries)
    {
        var entries = List.Select(t =>
        {
            var path = Paths.GetValueOrDefault(t.Node);
            return new FollowReportEntry(t.Node, TowerSigning.KeyId(t.PublicKey), path.Flags, path.Age);
        }).ToList();
        var frames = new List<byte[]>();
        for (var first = 0; first == 0 || first < entries.Count; first += perPage)
        {
            var staged = _staged;
            var next = staged is null ? FollowWire.NothingStaged
                : (ushort)Math.Max(0, Array.FindIndex(staged.Value.Entries, e => e is null));
            var report = new FollowReport(
                Identity.KeyId, [], [], Node, Boot, Uptime, Accepted, Origin, Result, next,
                staged is null ? 0 : BinaryPrimitives.ReadUInt32LittleEndian(staged.Value.Header.AsSpan(16)),
                (ushort)entries.Count, (ushort)first, Digest, entries.Skip(first).Take(perPage).ToList());
            var body = FollowWire.ReportBody(report);
            var signature = Identity.SignRecord(SignedMessage.FollowReport, Node, 0, body).Signature;
            frames.Add(FollowWire.ReportFrame(Identity.KeyId, body, signature));
        }

        return frames;
    }

    public async Task<int> PollAsync(HttpClient client, params byte[][] carried)
    {
        Uptime += 30;
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/tower-commands")
        {
            Content = new ByteArrayContent(RemoteWire.EncodeRecords([.. Reports(), .. carried]))
        };
        request.Headers.Authorization = new("Tower", uploadKey);
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length <= 1024, "The reply is too long for a tower.");
        var frames = RemoteWire.DecodeRecords(bytes)!;
        foreach (var frame in frames) Receive(frame);
        return frames.Count;
    }

    public void Receive(byte[] frame)
    {
        if (frame[0] == RemoteWire.CertificateType)
            _command = RemoteWire.ParseCertificate(frame);
        else if (frame[0] == FollowWire.HeaderType)
            Header(frame);
        else if (frame[0] == FollowWire.EntryType)
            Entry(frame);
    }

    private void Header(byte[] frame)
    {
        Assert.Equal(FollowWire.HeaderLength, frame.Length);
        if (BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(4)) != Node) return;
        var body = frame[..88];
        if (_command is null || BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(2)) != _command.Serial
            || !TowerSigning.Verify(_command.PublicKey, FollowWire.HeaderPreimage(body), frame.AsSpan(88, 64))
            || !frame.AsSpan(8, 8).SequenceEqual(Identity.KeyId))
        {
            Refusals++;
            return;
        }

        var version = BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(16));
        // Already holding exactly that content (contract section 3, check 2).
        if (SHA256.HashData(List.SelectMany(FollowWire.Payload).ToArray()).AsSpan().SequenceEqual(frame.AsSpan(56, 32)))
        {
            (Accepted, Origin, Result) = (Math.Max(Accepted, version), FollowOrigin.Platform, FollowResult.Applied);
            return;
        }
        if (version <= Accepted) { Result = FollowResult.OldVersion; return; }
        var replace = (frame[20] & FollowWire.ReplaceSiteChange) != 0;
        if (Origin == FollowOrigin.Site && !replace || !frame.AsSpan(24, 32).SequenceEqual(Digest))
        {
            Result = FollowResult.Differs;
            _staged = null;
            return;
        }

        var count = BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(22));
        if (_staged is null || !_staged.Value.Header.AsSpan().SequenceEqual(body))
            _staged = (body, new FollowedTower?[count], new byte[count][]);
        if (count == 0) Finish();
    }

    private void Entry(byte[] frame)
    {
        Assert.Equal(FollowWire.EntryLength, frame.Length);
        if (_staged is not { } staged || BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(2)) != Node
            || !frame.AsSpan(6, 4).SequenceEqual(staged.Header.AsSpan(16, 4)))
            return;
        var index = BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(10));
        var payload = frame[12..96];
        staged.Payloads[index] = payload;
        staged.Entries[index] = new FollowedTower(BinaryPrimitives.ReadUInt32LittleEndian(payload),
            payload[4..68], System.Text.Encoding.ASCII.GetString(payload, 68, 16).TrimEnd('\0'));
        if (staged.Entries.All(e => e is not null)) Finish();
    }

    private void Finish()
    {
        var staged = _staged!.Value;
        _staged = null;
        if (!SHA256.HashData(staged.Payloads.SelectMany(p => p).ToArray()).AsSpan()
                .SequenceEqual(staged.Header.AsSpan(56, 32)))
        {
            Result = FollowResult.BadContent;
            return;
        }

        List = [.. staged.Entries.Select(e => e!).OrderBy(e => e.Node)];
        Accepted = BinaryPrimitives.ReadUInt32LittleEndian(staged.Header.AsSpan(16));
        (Origin, Result) = (FollowOrigin.Platform, FollowResult.Applied);
    }
}
