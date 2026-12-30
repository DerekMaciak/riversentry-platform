using System.Text.Json;
using RiverSentry.Contracts.Follow;
using RiverSentry.Contracts.Identity;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>The follow-list frames of docs/test-vectors/follow-list-v1.json, byte for byte.</summary>
public sealed class FollowWireTests
{
    private static readonly JsonElement Vectors = Load();

    private static JsonElement Load()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "RiverSentry.sln"))) folder = folder.Parent;
        var path = Path.Combine(folder!.FullName, "docs", "test-vectors", "follow-list-v1.json");
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement;
    }

    private static byte[] Bytes(JsonElement e, string name) => Convert.FromHexString(e.GetProperty(name).GetString()!);

    private static List<FollowedTower> Towers() => Vectors.GetProperty("towers").EnumerateArray()
        .Select(t => new FollowedTower(t.GetProperty("node").GetUInt32(), Bytes(t, "publicKey"),
            t.GetProperty("label").GetString()!)).ToList();

    [Fact]
    public void Digests_and_frames_are_those_of_the_vectors()
    {
        var follower = Vectors.GetProperty("follower");
        var node = follower.GetProperty("node").GetUInt32();
        var version = Vectors.GetProperty("listVersion").GetUInt32();
        var towers = Towers();

        Assert.Equal(Bytes(Vectors, "emptyDigest"), FollowWire.Digest([]));
        Assert.Equal(Bytes(Vectors, "digest"), FollowWire.Digest(towers));
        Assert.Equal(Bytes(Vectors, "digest"), FollowWire.Digest(Enumerable.Reverse(towers)));

        var body = FollowWire.HeaderBody(1, node, Bytes(follower, "keyId"), version, 0, FollowWire.Digest([]), towers);
        var header = Bytes(Vectors, "header");
        Assert.Equal(FollowWire.HeaderLength, header.Length);
        Assert.Equal(header[..88], body);
        Assert.Equal(Bytes(Vectors, "headerSigned"), FollowWire.HeaderPreimage(body));
        Assert.True(TowerSigning.Verify(Bytes(Vectors, "platformPublicKey"), FollowWire.HeaderPreimage(body),
            header.AsSpan(88, 64)));

        var entries = Vectors.GetProperty("entries").EnumerateArray().Select(e => e.GetString()!).ToList();
        Assert.Equal(entries, towers.Select((t, i) =>
            Convert.ToHexStringLower(FollowWire.EntryFrame(node, version, i, t))));
    }

    [Fact]
    public void A_report_parses_and_its_signature_covers_the_body()
    {
        var follower = Vectors.GetProperty("follower");
        var frame = Bytes(Vectors.GetProperty("report"), "frame");

        var report = FollowWire.ParseReport(frame)!;

        Assert.Equal(2, report.Count);
        Assert.Equal(FollowPathFlags.Heard, report.Entries[0].Flags);
        Assert.Equal(report.Body, FollowWire.ReportBody(report));
        var signed = TowerSigning.Preimage(SignedMessage.FollowReport, report.KeyId, report.Node, 0, report.Body);
        Assert.Equal(Bytes(Vectors.GetProperty("report"), "signed"), signed);
        Assert.True(TowerSigning.Verify(Bytes(follower, "publicKey"), signed, report.Signature));
        Assert.Null(FollowWire.ParseReport(frame.AsSpan(0, frame.Length - 1)));
    }

    [Fact]
    public void A_label_is_printable_and_fits_the_tower()
    {
        Assert.Equal("A?b?c?defghijkl", FollowWire.CleanLabel("  A\"b\\c\u00e9defghijklmnop "));
    }
}
