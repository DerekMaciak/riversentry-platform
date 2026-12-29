using System.Net.Http.Headers;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;

namespace RiverSentry.TowerSimulator;

/// <summary>One made-up tower: its own event log, as the firmware keeps it.</summary>
public sealed class SimTower(string mac, string? key, bool hasInternet, uint logId)
{
    public string Mac { get; } = mac;
    public uint Node { get; } = TowerNodeId.FromMac(mac) ?? throw new ArgumentException("Bad MAC " + mac);

    /// <summary>Only a tower with internet uses its key: it is a gateway.</summary>
    public string? Key { get; set; } = key;

    public bool HasInternet { get; set; } = hasInternet;
    public uint LogId { get; } = logId;

    /// <summary>The tower's identity key; without one its records go unsigned, as today's firmware would.</summary>
    public SimulatorKey? Identity { get; set; }

    public uint BootCounter { get; set; } = 1;

    public List<TowerEventRecord> Log { get; } = [];
    public List<TowerPhoneRecord> Phones { get; } = [];
    public uint SavedUpTo { get; set; }

    /// <summary>Events at and below this number are gone from the log (ring overwritten).</summary>
    public uint Discarded { get; set; }

    public TowerState State { get; set; } = TowerState.Armed;
    public byte WaterInputs { get; set; }
    public byte BatteryX10 { get; set; } = 128;
    public byte DcX10 { get; set; } = TowerEventRecord.Unmeasured;
    public TowerHealth Health { get; set; } = Healthy;
    public (uint Node, uint Sequence)? Incident { get; set; }

    private uint _sequence;
    private readonly DateTime _started = DateTime.UtcNow.AddHours(-3);

    // Checks 0-21; the supply checks, water loopback, lamps and speaker cannot be measured today.
    private const uint Measurable = 0b10_0001_1111_1111_1100_0100u;
    public static TowerHealth Healthy => new(1, 1, 12, 0, Measurable, 0, 0, 0);

    public TowerEventRecord Record(
        TowerEventType type, TowerAlarmKind kind = TowerAlarmKind.None, TowerCause cause = TowerCause.Unknown,
        TowerReality reality = TowerReality.Unknown, (uint Node, uint Sequence)? incident = null,
        uint receivedFrom = 0, int hops = 0, ushort phone = 0)
    {
        var sequence = ++_sequence;
        var record = new TowerEventRecord
        {
            Generation = 1, Sequence = sequence, TowerId = Node,
            IncidentTower = incident?.Node ?? Node, IncidentSequence = incident?.Sequence ?? sequence,
            ReceivedFrom = receivedFrom, TimeSeconds = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            UptimeSeconds = Uptime, Hops = (ushort)hops, PhoneSession = phone, Type = type, AlarmKind = kind,
            Cause = cause, Reality = reality, ClockQuality = 3, WaterInputs = WaterInputs,
            BatteryVoltsX10 = BatteryX10, DcVoltsX10 = DcX10
        };
        Log.Add(record);
        return record;
    }

    private uint Uptime => (uint)(DateTime.UtcNow - _started).TotalSeconds;

    public TowerStatusBlock Status(uint age = 0) => new()
    {
        AgeSeconds = age, UptimeSeconds = Uptime, State = State, WaterInputs = WaterInputs,
        BatteryVoltsX10 = BatteryX10, DcVoltsX10 = DcX10, FirmwareVersion = 0x01000030, Health = Health
    };

    public uint Newest => _sequence;

    public RecordSignature? SignEvent(byte[] record) =>
        Identity?.SignRecord(SignedMessage.Event, Node, LogId, TowerSigning.EventBody(record));

    public RecordSignature? SignPhone(TowerPhoneRecord phone) => Identity?.SignRecord(SignedMessage.Phone, Node, LogId,
        System.Security.Cryptography.SHA256.HashData(phone.ToBytes()));

    public StatusSignature? SignStatus(TowerStatusBlock status, byte clockQuality = 3, DateTime? at = null)
    {
        if (Identity is null) return null;
        var time = clockQuality == 0
            ? 0
            : (uint)new DateTimeOffset(at ?? DateTime.UtcNow.AddSeconds(-(double)status.AgeSeconds)).ToUnixTimeSeconds();
        var signature = Identity.SignRecord(SignedMessage.Status, Node, LogId, TowerSigning.StatusBody(
            IngestRequest.StatusBytes(status), BootCounter, Newest, clockQuality, time));
        return new StatusSignature(signature.KeyId, signature.Signature, BootCounter, clockQuality, time);
    }
}

/// <summary>
/// A family strung out as a daisy chain: each tower hears only its neighbours. Alarms flood along it; events and
/// health travel hop by hop to the nearest tower with internet, which uploads for them. Losses, repeats and
/// reordering can be turned on.
/// </summary>
public sealed class SimulatedChain(IReadOnlyList<SimTower> towers, HttpClient http, int seed = 1)
{
    private readonly Random _random = new(seed);

    public IReadOnlyList<SimTower> Towers => towers;

    /// <summary>Chance that a relayed event record is lost, or arrives twice, on one upload.</summary>
    public double Loss { get; set; }
    public double Repeat { get; set; }

    public List<string> Lines { get; } = [];

    /// <summary>Water at one tower: it alarms, and the alarm floods outwards.</summary>
    public void Water(int index)
    {
        var origin = towers[index];
        origin.WaterInputs = 1;
        origin.State = TowerState.AlarmWater;
        var first = origin.Record(TowerEventType.AlarmOn, TowerAlarmKind.Water, TowerCause.WaterSensor, TowerReality.Real);
        Spread(index, (origin.Node, first.Sequence), TowerAlarmKind.Upstream, TowerReality.Real, TowerState.AlarmUpstream);
    }

    /// <summary>An alarm or drill started from a phone signed in to one tower.</summary>
    public void Phone(int index, TowerAlarmKind kind, bool drill, TowerPhoneRecord phone)
    {
        var origin = towers[index];
        origin.Phones.Add(phone);
        var reality = drill ? TowerReality.Drill : TowerReality.Real;
        var state = drill ? TowerState.AlarmDrill : kind switch
        {
            TowerAlarmKind.Fire => TowerState.AlarmFire,
            TowerAlarmKind.Tornado => TowerState.AlarmTornado,
            TowerAlarmKind.Storm => TowerState.AlarmStorm,
            _ => TowerState.AlarmUpstream
        };
        origin.State = state;
        var first = origin.Record(TowerEventType.AlarmOn, kind, TowerCause.Phone, reality, phone: phone.Session);
        Spread(index, (origin.Node, first.Sequence), kind, reality, state);
    }

    private void Spread(int from, (uint, uint) incident, TowerAlarmKind kind, TowerReality reality, TowerState state)
    {
        towers[from].Incident = incident;
        foreach (var step in new[] { -1, 1 })
            for (var i = from + step; i >= 0 && i < towers.Count; i += step)
            {
                var tower = towers[i];
                if (tower.State == TowerState.Disarmed) continue;
                tower.Incident = incident;
                tower.State = state;
                tower.Record(TowerEventType.AlarmOn, kind, TowerCause.Relay, reality, incident,
                    towers[i - step].Node, Math.Abs(i - from));
            }
    }

    /// <summary>The family clear: every tower that was in the alarm records its end.</summary>
    public void Clear()
    {
        foreach (var tower in towers)
        {
            tower.WaterInputs = 0;
            if (tower.Incident is not { } incident) continue;
            tower.State = TowerState.Armed;
            tower.Record(TowerEventType.AlarmOff, TowerAlarmKind.Water, TowerCause.Phone, TowerReality.Real, incident);
            tower.Incident = null;
        }
    }

    public void Disarm(int index)
    {
        towers[index].State = TowerState.Disarmed;
        towers[index].Record(TowerEventType.Disarm, cause: TowerCause.Phone);
    }

    /// <summary>A failed self-test check (bit numbers of rs_health_check_t).</summary>
    public void Fault(int index, int check)
    {
        var tower = towers[index];
        var bit = 1u << check;
        tower.Health = tower.Health with
        {
            Overall = 4, FaultMask = tower.Health.FaultMask | bit, PassMask = tower.Health.PassMask & ~bit
        };
        tower.Record(TowerEventType.Fault);
    }

    /// <summary>
    /// Every tower's waiting data goes to its nearest gateway and up; receipts come back. Returns false if
    /// anything was not accepted.
    /// </summary>
    public async Task<bool> UploadAsync(CancellationToken ct = default)
    {
        var gateways = towers.Select((t, i) => (Tower: t, Index: i)).Where(g => g.Tower.HasInternet).ToList();
        if (gateways.Count == 0) return false;

        var ok = true;
        var shares = towers.Select((t, i) => (Tower: t, Gateway: gateways.MinBy(g => Math.Abs(g.Index - i)).Tower))
            .GroupBy(x => x.Gateway);
        foreach (var share in shares)
        {
            var sections = share.Select(x => Section(x.Tower, (uint)Math.Abs(IndexOf(x.Tower) - IndexOf(share.Key)))).ToList();
            ok &= await SendAsync(share.Key, sections, ct);
        }
        return ok;
    }

    private TowerSection Section(SimTower tower, uint steps)
    {
        var relayed = steps > 0;
        var events = new List<byte[]>();
        foreach (var record in tower.Log.Where(r => r.Sequence > tower.SavedUpTo && r.Sequence > tower.Discarded).Take(60))
        {
            if (relayed && _random.NextDouble() < Loss) continue;
            events.Add(record.Encode());
            if (relayed && _random.NextDouble() < Repeat) events.Add(record.Encode());
        }
        if (relayed && Repeat > 0) events = events.OrderBy(_ => _random.Next()).ToList();

        var phones = tower.Phones.ToList();
        // Relayed reports are a little old by the time they arrive: here, a second for each step.
        var status = tower.Status(steps);
        return new TowerSection
        {
            NodeId = tower.Node, LogId = tower.LogId, Newest = tower.Newest, FirstAvailable = tower.Discarded + 1,
            Events = events, Phones = phones, Status = status,
            EventSignatures = events.Select(tower.SignEvent).ToList(),
            PhoneSignatures = phones.Select(tower.SignPhone).ToList(), StatusSignature = tower.SignStatus(status)
        };
    }

    private int IndexOf(SimTower tower) => towers.TakeWhile(t => t != tower).Count();

    public async Task<bool> SendAsync(SimTower gateway, IReadOnlyList<TowerSection> sections, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/ingest")
        {
            Content = new ByteArrayContent(new IngestRequest(gateway.Node, sections).Encode())
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Tower", gateway.Key);

        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            Lines.Add($"Gateway {gateway.Mac}: HTTP {(int)response.StatusCode}");
            return false;
        }

        var receipts = IngestResponse.Decode(await response.Content.ReadAsByteArrayAsync(ct)).Receipts;
        foreach (var receipt in receipts)
        {
            var tower = towers.First(t => t.Node == receipt.NodeId);
            if (receipt.Code == ReceiptCode.Ok) tower.SavedUpTo = receipt.SavedUpTo;
            Lines.Add($"{tower.Mac} via {gateway.Mac}: {receipt.Code}, cloud saved up to {receipt.SavedUpTo} of {tower.Newest}"
                + (receipt.Missing.Count == 0 ? "" : $", missing {string.Join(" ", receipt.Missing.Select(m => $"{m.From}-{m.To}"))}"));
        }
        return receipts.All(r => r.Code == ReceiptCode.Ok);
    }
}
