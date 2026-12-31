using RiverSentry.Domain.Enums;

namespace RiverSentry.UI.Shared.Components;

/// <summary>One tower on the map. <paramref name="State"/> is the state that may be shown.</summary>
public sealed record MapTower(
    Guid Id, string Name, string? FamilyName, double Latitude, double Longitude, DeviceState State, DateTime? LastReportAt,
    bool Reports = true, string? Trigger = null, bool Demo = false, string? Concern = null);
