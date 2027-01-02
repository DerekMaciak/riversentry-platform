using System.Globalization;
using RiverSentry.Contracts.DTOs;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain;
using RiverSentry.Domain.Enums;
using RiverSentry.UI.Shared.Components;
using RiverSentry.UI.Shared.Services;

namespace RiverSentry.Web.Services;

/// <param name="State">The state that may be shown: unknown when the report is absent or old, unless an alarm.</param>
/// <param name="Role">What the signed-in user may do with it; null for a tower seen only as the public sees it.</param>
public sealed record TowerView(
    Guid Id, string Name, Guid? FamilyId, string? FamilyName, string? TypeCode, double Latitude, double Longitude,
    string? Location, DeviceState State, DateTime? LastReportAt, AccessRole? Role, DateTime? InstalledAt)
{
    /// <summary>Measured recently as disarmed: it is not watching for water.</summary>
    public bool Disarmed { get; init; }

    /// <summary>Disabled by River Sentry: confirmed by the tower, and not protecting.</summary>
    public bool Disabled { get; init; }

    public DateTime? DisabledUntil { get; init; }

    public bool SensorFault { get; init; }
    public string? Health { get; init; }
    public bool Simulated { get; init; }

    /// <summary>Made up for a demonstration. Sorted after a real tower that is as urgent.</summary>
    public bool Demo => DemoData.IsDemo(Id);

    /// <summary>A River Guard is indoors and is never a pin on a map.</summary>
    public bool OnMap => TypeCode != RiverGuard;

    /// <summary>There is a report, and the tower did not sign it (or has no key to check it with).</summary>
    public bool Unverified { get; init; }

    /// <summary>False for a model with no software: it is Armed and is never heard from.</summary>
    public bool Reports { get; init; } = true;

    /// <summary>The public cannot see it yet because it has not been registered.</summary>
    public bool AwaitingRegistration { get; init; }

    /// <summary>When it was last heard, in words.</summary>
    public string Heard => Reports ? TowerStatus.Age(LastReportAt) : "Does not report";

    /// <summary>Heard recently, or of a model whose state does not depend on being heard.</summary>
    public bool Current => !Reports || TowerStatus.IsFresh(LastReportAt);

    /// <summary>Why it is alarming, from the incident it is in; otherwise what the state alone tells.</summary>
    public string? CauseText { get; init; }

    public string? Cause => IsAlarm ? CauseText ?? TowerStatus.Cause(State) : null;

    public bool Fault => SensorFault || Health is "fault" or "warning";
    /// <summary>The released store app is not changed: it shows a model with no software as Armed.</summary>
    public (string Word, string CssClass, string IconName) Look(bool released) =>
        TowerStatus.Look(State, Disabled, Disarmed, Reports || released);

    public string Word => Look(false).Word;
    public string Css => Look(false).CssClass;
    public string IconName => Look(false).IconName;

    public TowerView With(TowerFlagsDto? flags) => flags is null ? this : this with
    {
        Disarmed = flags.Disarmed, SensorFault = flags.WaterSensorFault, Health = flags.Health,
        Simulated = Simulated || flags.Simulated,
        Unverified = flags.LastReportAt is not null && flags.Verified == false,
        LastReportAt = flags.LastReportAt is { } at && (LastReportAt is not { } held || at > held) ? at : LastReportAt,
        Disabled = Disabled || flags.Disabled,
        DisabledUntil = flags.DisabledUntil ?? DisabledUntil
    };

    public const string RiverGuard = DemoData.RiverGuardType;

    /// <summary>"Tower 2" before "Tower 10".</summary>
    public static readonly StringComparer ByName =
        StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    public bool IsAlarm => TowerStatus.IsAlarm(State);

    /// <summary>Alarm first, then drill, offline, unknown, armed.</summary>
    public int Urgency => State switch
    {
        DeviceState.AlarmWater or DeviceState.AlarmUpstream or DeviceState.AlarmSilent => 0,
        DeviceState.AlarmDrill => 1,
        DeviceState.Offline => 2,
        _ when Disabled => 2,
        DeviceState.Armed when !SensorFault && Health != "fault" => 4,
        _ => 3
    };

    public MapTower ToMap() => new(Id, Name, FamilyName, Latitude, Longitude, State, LastReportAt, Reports, Demo: Demo,
        Concern: Disabled ? "Disabled" : Disarmed ? "Disarmed" : Fault ? "Fault" : null);

    // The API marks a disabled tower at the end of its name, for apps that only know the old shape.
    public static TowerView From(DeviceDto d) => new(
        d.Id, d.Name.EndsWith(ReportedState.DisabledSuffix, StringComparison.Ordinal)
            ? d.Name[..^ReportedState.DisabledSuffix.Length] : d.Name, null, d.FamilyName, d.ProductTypeCode, d.Latitude, d.Longitude, d.LocationDescription,
        d.ReportsState ? TowerStatus.Shown(d.State, d.LastStatusAt) : d.State, d.LastStatusAt, null, d.InstalledDate)
    {
        Reports = d.ReportsState,
        Disabled = d.Name.EndsWith(ReportedState.DisabledSuffix, StringComparison.Ordinal)
    };

    public static TowerView From(TowerDto t, DeviceDto? open) => new(
        t.Id, t.Name, t.FamilyId, t.FamilyName, t.TypeCode, t.Latitude, t.Longitude, t.LocationDescription,
        t.ReportsState ? TowerStatus.Shown(t.State, t.LastReportAt) : t.State, t.LastReportAt, t.Role, open?.InstalledDate)
    {
        Simulated = t.IsSimulated, Reports = t.ReportsState, AwaitingRegistration = t.AwaitingRegistration,
        Disabled = t.Disabled, DisabledUntil = t.DisabledUntil
    };
}

public sealed record TowerSet(IReadOnlyList<TowerView> All, IReadOnlyList<TowerView> Mine)
{
    /// <summary>Active, and ended within the last week.</summary>
    public IReadOnlyList<IncidentDto> Incidents { get; init; } = [];

    /// <summary>Towers that have uploaded reports of their own.</summary>
    public IReadOnlySet<Guid> Reporting { get; init; } = new HashSet<Guid>();

    /// <summary>Puts each active incident's cause on the towers in it.</summary>
    public static IReadOnlyList<TowerView> WithCauses(IReadOnlyList<TowerView> towers, IReadOnlyList<IncidentDto> incidents)
    {
        var causes = incidents.Where(i => i.Active).SelectMany(i => i.Towers.Where(t => t.Active))
            .GroupBy(t => t.TowerId).ToDictionary(g => g.Key, g => g.First().Cause);
        return towers.Select(t => causes.TryGetValue(t.Id, out var cause) ? t with { CauseText = cause } : t).ToList();
    }

    public static IReadOnlySet<Guid> Uploaders(LiveDto live) =>
        live.Towers.Where(t => t.LastReportAt is not null).Select(t => t.TowerId).ToHashSet();
}

/// <summary>The towers anyone may see, with the signed-in user's own added over them.</summary>
public sealed class TowerData(IRiverSentryApiClient open, PlatformApi api, Session session, PublicData publicData)
{
    /// <summary>
    /// The public alarm history with that of the signed-in user's unregistered towers added. A problem with the
    /// sign-in leaves the public history as it is.
    /// </summary>
    public async Task<IReadOnlyList<AlertEventDto>> WithUnregisteredAsync(IReadOnlyList<AlertEventDto> open)
    {
        if (!await session.IsSignedInAsync()) return open;
        try
        {
            var own = await api.GetAsync<List<AlertEventDto>>("api/v1/towers/unregistered-alerts?count=200");
            var held = open.Select(a => a.Id).ToHashSet();
            return open.Concat(own.Where(a => !held.Contains(a.Id))).OrderByDescending(a => a.TriggeredAt).ToList();
        }
        catch (ApiProblem)
        {
            return open;
        }
    }

    public async Task<TowerSet> LoadAsync()
    {
        var publicTowers = await open.GetDevicesAsync();
        var openLive = await publicData.LiveAsync();
        var openFlags = openLive.Towers.ToDictionary(f => f.TowerId);
        TowerView Public(DeviceDto d) => TowerView.From(d).With(openFlags.GetValueOrDefault(d.Id));

        if (!await session.IsSignedInAsync())
            return new TowerSet(TowerSet.WithCauses(publicTowers.Select(Public).ToList(), openLive.Incidents), [])
            {
                Incidents = openLive.Incidents,
                Reporting = TowerSet.Uploaders(openLive)
            };

        var byId = publicTowers.ToDictionary(d => d.Id);
        var live = await api.GetAsync<LiveDto>("api/v1/live");
        var flags = live.Towers.ToDictionary(f => f.TowerId);
        var mine = (await api.GetAsync<List<TowerDto>>("api/v1/towers"))
            .Select(t => TowerView.From(t, byId.GetValueOrDefault(t.Id)).With(flags.GetValueOrDefault(t.Id))).ToList();
        var held = mine.Select(t => t.Id).ToHashSet();
        var all = mine.Concat(publicTowers.Where(d => !held.Contains(d.Id)).Select(Public)).ToList();
        // The person's own view of an incident says more than the public one.
        var known = live.Incidents.Select(i => i.Id).ToHashSet();
        var incidents = live.Incidents.Concat(openLive.Incidents.Where(i => !known.Contains(i.Id)))
            .OrderByDescending(i => i.Active).ThenByDescending(i => i.StartedAt).ToList();
        return new TowerSet(TowerSet.WithCauses(all, incidents), TowerSet.WithCauses(mine, incidents))
        {
            Incidents = incidents,
            Reporting = TowerSet.Uploaders(openLive).Union(TowerSet.Uploaders(live)).ToHashSet()
        };
    }
}
