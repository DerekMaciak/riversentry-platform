namespace RiverSentry.Contracts.DTOs.V1;

/// <summary>
/// One thing that happened, with its updates inside: an incident, or one spell of a fault, lost contact or
/// disarming on one tower.
/// </summary>
/// <param name="Id">The newest update; reading the entry reads everything up to it.</param>
/// <param name="Category">alarm, fault or admin.</param>
/// <param name="State">
/// on, onNotCurrent (on, but nothing current from the tower), ended, open, cleared, notKnown or info. Only
/// ended and cleared mean something was reported to be over.
/// </param>
/// <param name="Verified">False when not signed by the tower; only for those who are told about verification.</param>
public sealed record NotificationEntryDto(
    Guid Id, string Category, string State, bool Drill, string Title, string Body, Guid TowerId,
    DateTime OccurredAt, DateTime UpdatedAt, int Unread, bool? Verified, IReadOnlyList<NotificationDto> Updates);

/// <param name="Active">Alarms that are on now. Always all of them, whatever the tab, filter or page.</param>
/// <param name="Items">Everything else that matches, newest first.</param>
/// <param name="Families">Families the caller has notifications about, to filter by.</param>
public sealed record NotificationFeedDto(
    DateTime At, int Page, bool More, int Unread, IReadOnlyList<NotificationEntryDto> Active,
    IReadOnlyList<NotificationEntryDto> Items, IReadOnlyList<MonitorGroupDto> Families,
    IReadOnlyList<MonitorGroupDto> Areas, NotificationChannelsDto Channels);
