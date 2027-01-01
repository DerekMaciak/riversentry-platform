using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain;
using RiverSentry.Domain.Enums;
using RiverSentry.UI.Shared.Services;
using RiverSentry.Web.Components.Shared;

namespace RiverSentry.Web.Services;

/// <summary>A tower or River Guard that is alarming now.</summary>
public sealed record Sounding(Guid Tower, string Name, string Head, bool Drill, bool Guard)
{
    public bool Demo => DemoData.IsDemo(Tower);
}

/// <summary>
/// One reading of every tower the person may see. Whatever counts towers by state is counted from this: the line
/// under the header, the map page and the tower list.
/// </summary>
public sealed class Board
{
    private readonly Dictionary<Guid, MonitorTowerDto> _towers;

    public Board(MonitorDto monitor)
    {
        Monitor = monitor;
        _towers = monitor.Towers.ToDictionary(t => t.Id);
        var alarms = new Dictionary<Guid, Sounding>();
        void Add(Guid id, string name, string head, bool drill)
        {
            // A real alarm is never replaced by a drill.
            if (drill && alarms.TryGetValue(id, out var held) && !held.Drill) return;
            alarms[id] = new(id, name, head, drill,
                _towers.GetValueOrDefault(id)?.TypeCode == DemoData.RiverGuardType);
        }

        foreach (var t in monitor.Towers.Where(t => TowerStatus.IsAlarm(t.State)))
            Add(t.Id, t.Name, t.State == DeviceState.AlarmSilent ? Words.SilentAlarm : Words.FloodAlarm,
                t.State == DeviceState.AlarmDrill);
        foreach (var incident in monitor.Incidents.Where(i => i.Active))
            foreach (var t in incident.Towers.Where(t => t.Active))
                Add(t.TowerId, _towers.GetValueOrDefault(t.TowerId)?.Name ?? incident.FamilyName ?? "1 tower",
                    incident.Title.ToUpperInvariant(), incident.Drill);
        foreach (var alert in monitor.Alerts)
            if (!alarms.ContainsKey(alert.TowerId))
                Add(alert.TowerId, alert.TowerName, Words.AlarmHead(alert.AlarmType), drill: false);
        Alarms = alarms;
    }

    public MonitorDto Monitor { get; }
    public IReadOnlyDictionary<Guid, Sounding> Alarms { get; }

    public MonitorTowerDto? Tower(Guid id) => _towers.GetValueOrDefault(id);

    /// <summary>The one state a tower is counted in. An alarm is an alarm however it was reported.</summary>
    public string ConditionOf(MonitorTowerDto t) =>
        Alarms.TryGetValue(t.Id, out var alarm) ? alarm.Drill ? "drill" : "alarm"
        : Condition.Of(t.State, t.Disabled, t.Reports, t.Current, t.Disarmed,
            t.Health is "fault" or "warning" || t.WaterSensorFault);

    /// <summary>A listed tower with what this reading says of it, so that its row agrees with the counts.</summary>
    public TowerView Apply(TowerView view)
    {
        if (Tower(view.Id) is not { } t) return view;
        var state = t.State;
        if (!TowerStatus.IsAlarm(state) && Alarms.TryGetValue(t.Id, out var alarm))
            state = alarm.Drill ? DeviceState.AlarmDrill : DeviceState.AlarmWater;
        return view with
        {
            State = state, Reports = t.Reports, LastReportAt = t.LastHeardAt, Disarmed = t.Disarmed,
            SensorFault = t.WaterSensorFault, Health = t.Health, Disabled = t.Disabled, TypeCode = t.TypeCode
        };
    }
}

/// <summary>
/// The shared reading, one per visitor. Readers that ask close together get the same one, and all are told when a
/// new one is in, so that their numbers cannot differ.
/// </summary>
public sealed class TowerBoard(PlatformApi api, Session session, PublicData publicData)
{
    private readonly SemaphoreSlim _reading = new(1, 1);
    private DateTime _readAt = DateTime.MinValue;

    public Board? Last { get; private set; }
    public event Action? Changed;

    /// <summary>Towers have reported: the next read asks again.</summary>
    public void Forget() => _readAt = DateTime.MinValue;

    public async Task<Board> ReadAsync(TimeSpan maxAge)
    {
        var read = false;
        Board board;
        await _reading.WaitAsync();
        try
        {
            if (Last is null || DateTime.UtcNow - _readAt > maxAge)
            {
                var signedIn = await session.IsSignedInAsync();
                var started = DateTime.UtcNow;
                Last = new Board(signedIn ? await api.GetAsync<MonitorDto>("api/v1/monitor") : await publicData.MonitorAsync());
                _readAt = started;
                read = true;
            }
            board = Last;
        }
        finally
        {
            _reading.Release();
        }
        if (read) Changed?.Invoke();
        return board;
    }

    /// <summary>What anyone may see, for when the person's own reading cannot be had: public alarms still show.</summary>
    public async Task<Board> ReadPublicAsync() => new(await publicData.MonitorAsync());
}
