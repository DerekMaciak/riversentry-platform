using System.Text.Json;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Remote;

namespace RiverSentry.Api.Tests;

/// <summary>The platform's encoder against the firmware's shared vectors, byte for byte.</summary>
public class RemoteWireTests
{
    private static readonly JsonElement Vectors = JsonDocument.Parse(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Vectors", "rs_remote_vectors.json"))).RootElement;

    private static byte[] Key(string name) =>
        Convert.FromHexString(Vectors.GetProperty("publicKeys").GetProperty(name).GetString()!);

    private static byte[] Frame(string name) =>
        Convert.FromHexString(Vectors.GetProperty("frames").GetProperty(name).GetString()!);

    [Theory]
    [InlineData("cert_command_serial_1", "root-main", "command", 1)]
    [InlineData("cert_permanent_serial_1", "root-spare", "permanent", 2)]
    public void Certificates_parse_and_their_root_signature_verifies(string frame, string root, string key, int role)
    {
        var certificate = RemoteWire.ParseCertificate(Frame(frame))!;

        Assert.Equal((role, 1), (certificate.Role, certificate.Serial));
        Assert.Equal(Key(key), certificate.PublicKey);
        Assert.True(TowerSigning.Verify(Key(root),
            RemoteWire.CertificatePreimage(certificate.Frame), certificate.Signature));
    }

    [Theory]
    [InlineData("disable_2h_number_1")]
    [InlineData("enable_number_2")]
    [InlineData("permanent_pending_number_3")]
    [InlineData("permanent_full_number_4")]
    [InlineData("alarm_off_number_1")]
    public void Commands_are_encoded_as_the_firmware_expects_them(string name)
    {
        var vector = Frame(name);
        var parsed = RemoteWire.ParseCommand(vector)!;

        var body = RemoteWire.CommandBody(parsed.Fields, parsed.PermanentSignature);

        Assert.Equal(vector, RemoteWire.CommandFrame(body, parsed.Signature));
        Assert.Equal(parsed.Signed, body);
        Assert.True(TowerSigning.Verify(Key("command"), RemoteWire.CommandPreimage(body), parsed.Signature));
    }

    [Fact]
    public void The_vectors_say_what_their_names_say()
    {
        var target = Vectors.GetProperty("target");
        var fields = RemoteWire.ParseCommand(Frame("alarm_off_number_1"))!.Fields;

        Assert.Equal(RemoteAction.AlarmOff, fields.Action);
        Assert.Equal(target.GetProperty("node").GetUInt32(), fields.Node);
        Assert.Equal(target.GetProperty("boot").GetUInt32(), fields.Boot);
        Assert.Equal([new RemoteIncident(0x11223344, 7), new RemoteIncident(5, 9)], fields.Incidents);
        Assert.Equal((RemoteAction.Disable, (byte)2), Of("disable_2h_number_1"));
        Assert.Equal((RemoteAction.Enable, (byte)0), Of("enable_number_2"));
        Assert.Equal((RemoteAction.Permanent, (byte)1), Of("permanent_pending_number_3"));

        static (RemoteAction, byte) Of(string name)
        {
            var f = RemoteWire.ParseCommand(Frame(name))!.Fields;
            return (f.Action, f.Parameter);
        }
    }

    [Fact]
    public void The_permanent_signature_of_the_vector_verifies()
    {
        var parsed = RemoteWire.ParseCommand(Frame("permanent_full_number_4"))!;
        var f = parsed.Fields;

        Assert.True(TowerSigning.Verify(Key("permanent"),
            RemoteWire.PermanentPreimage(f.Reason, f.Node, f.KeyId, f.Number, f.Parameter),
            parsed.PermanentSignature!));
        Assert.False(TowerSigning.Verify(Key("permanent"),
            RemoteWire.PermanentPreimage(f.Reason, f.Node, f.KeyId, f.Number + 1, f.Parameter),
            parsed.PermanentSignature!));
    }

    [Fact]
    public void Records_round_trip_and_a_cut_short_one_is_refused()
    {
        byte[][] frames = [Frame("cert_command_serial_1"), Frame("enable_number_2")];
        var bytes = RemoteWire.EncodeRecords(frames);

        Assert.Equal(frames, RemoteWire.DecodeRecords(bytes)!);
        Assert.Empty(RemoteWire.DecodeRecords([])!);
        Assert.Null(RemoteWire.DecodeRecords(bytes.AsSpan(0, bytes.Length - 1)));
        Assert.Null(RemoteWire.DecodeRecords([0, 0]));
    }
}
