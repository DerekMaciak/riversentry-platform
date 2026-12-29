using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;
using RiverSentry.TowerSimulator;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>
/// The shared vectors in docs/test-vectors, made by a separate implementation: firmware and controller must
/// produce and accept the same bytes.
/// </summary>
public sealed class SigningVectorTests
{
    private static readonly JsonElement Vectors = Load();

    private static JsonElement Load()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "RiverSentry.sln"))) folder = folder.Parent;
        var path = Path.Combine(folder!.FullName, "docs", "test-vectors", "tower-identity-v1.json");
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement;
    }

    private static byte[] Hex(JsonElement e, string name) => Convert.FromHexString(e.GetProperty(name).GetString()!);

    private static SimulatorKey Key(string name) =>
        new(Hex(Vectors.GetProperty("keys").GetProperty(name), "privateKey"));

    [Fact]
    public void The_published_RFC_6979_signatures_are_reproduced_and_accepted()
    {
        var rfc = Vectors.GetProperty("rfc6979");
        var key = new SimulatorKey(Hex(rfc, "privateKey"));
        Assert.Equal(Hex(rfc, "publicKey"), key.PublicKey);
        foreach (var vector in rfc.GetProperty("signatures").EnumerateArray())
        {
            var message = Encoding.ASCII.GetBytes(vector.GetProperty("message").GetString()!);
            Assert.Equal(Hex(vector, "signature"), key.Sign(message));
            Assert.True(TowerSigning.Verify(key.PublicKey, message, Hex(vector, "signature")));
        }
    }

    [Fact]
    public void Every_message_type_has_the_same_preimage_and_signature_here()
    {
        var node = Vectors.GetProperty("node").GetUInt32();
        var names = new List<string>();
        foreach (var message in Vectors.GetProperty("messages").EnumerateArray())
        {
            names.Add(message.GetProperty("name").GetString()!);
            var key = Key(message.GetProperty("key").GetString()!);
            var type = (SignedMessage)message.GetProperty("type").GetInt32();
            var log = message.GetProperty("logId").GetUInt32();
            var identity = Key("identity");
            var sealing = Hex(Vectors.GetProperty("keys").GetProperty("sealing"), "publicKey");
            byte[] body = type switch
            {
                SignedMessage.Event => TowerSigning.EventBody(Hex(message, "record")),
                SignedMessage.Status => TowerSigning.StatusBody(Hex(message, "statusBlock"),
                    message.GetProperty("bootCounter").GetUInt32(), message.GetProperty("newest").GetUInt32(),
                    (byte)message.GetProperty("clockQuality").GetInt32(), message.GetProperty("timeSeconds").GetUInt32()),
                SignedMessage.Registration => TowerSigning.RegistrationBody(Hex(message, "mac"), identity.PublicKey,
                    sealing, (byte)message.GetProperty("protection").GetInt32(), Hex(message, "phoneNonce")),
                SignedMessage.Phone => SHA256.HashData(Hex(message, "phoneRecord")),
                SignedMessage.UploadRequest => TowerSigning.UploadBody(
                    Hex(message, "requestBody"), message.GetProperty("timeSeconds").GetUInt32()),
                _ => TowerSigning.SuccessionBody(Hex(message, "oldKeyId"),
                    (byte)message.GetProperty("newProtection").GetInt32(), Hex(message, "newPublicKey"),
                    Hex(message, "newSealingKey"))
            };

            var preimage = TowerSigning.Preimage(type, key.KeyId, node, log, body);
            Assert.Equal(Hex(message, "preimage"), preimage);
            Assert.Equal(Hex(message, "signature"), key.Sign(preimage));
            Assert.True(TowerSigning.Verify(key.PublicKey, preimage, Hex(message, "signature")));
            preimage[^1] ^= 1;
            Assert.False(TowerSigning.Verify(key.PublicKey, preimage, Hex(message, "signature")));
        }
        Assert.Equal(7, names.Count);
    }

    [Fact]
    public void A_signed_upload_is_version_2_and_survives_the_wire()
    {
        var tower = new SimTower("02AA00000000", null, true, 7) { Identity = SimulatorKey.Create() };
        var record = tower.Record(TowerEventType.CommandReceived).Encode();
        var phone = new TowerPhoneRecord { Session = 3, Role = 1, InstallId = "i", Person = "p" };
        var status = tower.Status();
        var section = new TowerSection
        {
            NodeId = tower.Node, LogId = 7, Newest = 1, FirstAvailable = 1, Events = [record, record],
            EventSignatures = [tower.SignEvent(record), null], Phones = [phone],
            PhoneSignatures = [tower.SignPhone(phone)], Status = status, StatusSignature = tower.SignStatus(status)
        };

        var bytes = new IngestRequest(tower.Node, [section]).Encode();
        Assert.Equal(2, bytes[4]);
        var read = IngestRequest.Decode(bytes)!.Sections.Single();

        Assert.Equal(section.EventSignatures[0]!.Signature, read.EventSignatures[0]!.Signature);
        Assert.Null(read.EventSignatures[1]);
        Assert.Equal(SHA256.HashData(phone.ToBytes()), read.Phones[0].ContentHash);
        Assert.Equal(section.StatusSignature!.Signature, read.StatusSignature!.Signature);
        Assert.Equal(section.StatusSignature.TimeSeconds, read.StatusSignature.TimeSeconds);
        Assert.Null(IngestRequest.Decode(bytes[..^1]));

        var unsigned = new TowerSection { NodeId = tower.Node, LogId = 7, Newest = 1, Events = [record] };
        Assert.Equal(1, new IngestRequest(tower.Node, [unsigned]).Encode()[4]);
    }
}
