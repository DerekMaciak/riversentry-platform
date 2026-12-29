using System.Globalization;
using RiverSentry.Contracts.DTOs;
using RiverSentry.Contracts.DTOs.V1;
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
    public const string RiverGuard = "RG-1A";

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
        DeviceState.Armed => 4,
        _ => 3
    };

    public MapTower ToMap() => new(Id, Name, FamilyName, Latitude, Longitude, State, LastReportAt);

    public static TowerView From(DeviceDto d) => new(
        d.Id, d.Name, null, d.FamilyName, d.ProductTypeCode, d.Latitude, d.Longitude, d.LocationDescription,
        TowerStatus.Shown(d.State, d.LastStatusAt), d.LastStatusAt, null, d.InstalledDate);

    public static TowerView From(TowerDto t, DeviceDto? open) => new(
        t.Id, t.Name, t.FamilyId, t.FamilyName, t.TypeCode, t.Latitude, t.Longitude, t.LocationDescription,
        TowerStatus.Shown(t.State, t.LastReportAt), t.LastReportAt, t.Role, open?.InstalledDate);
}

public sealed record TowerSet(IReadOnlyList<TowerView> All, IReadOnlyList<TowerView> Mine);

/// <summary>The towers anyone may see, with the signed-in user's own added over them.</summary>
public sealed class TowerData(IRiverSentryApiClient open, PlatformApi api, Session session)
{
    public async Task<TowerSet> LoadAsync()
    {
        var publicTowers = await open.GetDevicesAsync();
        if (!await session.IsSignedInAsync())
            return new TowerSet(publicTowers.Select(TowerView.From).ToList(), []);

        var byId = publicTowers.ToDictionary(d => d.Id);
        var mine = (await api.GetAsync<List<TowerDto>>("api/v1/towers"))
            .Select(t => TowerView.From(t, byId.GetValueOrDefault(t.Id))).ToList();
        var held = mine.Select(t => t.Id).ToHashSet();
        var all = mine.Concat(publicTowers.Where(d => !held.Contains(d.Id)).Select(TowerView.From)).ToList();
        return new TowerSet(all, mine);
    }
}
