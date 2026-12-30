namespace RiverSentry.Contracts.DTOs.V1;

// Which towers of other families a family follows (docs/follow-lists.md). States and statuses are words so
// that an older client shows them as they are.

/// <summary>A registered tower as the picker and the controller's offline directory see it.</summary>
/// <param name="PublicKey">base64url, as the tower's <c>addLink</c> takes it.</param>
/// <param name="Label">What a follower's alarm calls it: at most 15 characters, nothing private.</param>
/// <param name="Unavailable">Why it can never be followed; null when it can be picked.</param>
/// <param name="Warning">It can be picked, with this to be said.</param>
/// <summary>What kind of device it is, for its picture and name on screen.</summary>
public sealed record DeviceModelDto(string Code, string Name, string? ImageRef, bool? HasWaterSensor);

public sealed record FollowDirectoryTowerDto(
    Guid TowerId, long Node, string PermanentId, string Name, string Label, string? PublicKey, string? KeyId,
    Guid? FamilyId, string? FamilyName, IReadOnlyList<string> Areas, double Latitude, double Longitude,
    string? Unavailable, string? Warning,
    IReadOnlyList<string>? SetsOff = null, DateTime? LastSetOffAt = null, DeviceModelDto? Model = null);

/// <param name="OnSiteOnly">A tower of that family says it follows; the platform's list does not.</param>
/// <param name="LastSetOffAt">The last time real water here sounded that family. Drills are not counted.</param>
/// <param name="Path"><c>confirmed</c>, <c>notConfirmed</c>, <c>noAnswer</c>, <c>attention</c> or <c>onSite</c>.</param>
/// <param name="InForce">Every tower of that family has signed that it holds the platform's list.</param>
public sealed record TriggerFollowerDto(
    Guid FamilyId, string FamilyName, double? Latitude, double? Longitude, bool OnSiteOnly, DateTime? LastSetOffAt,
    string Path, bool InForce);

/// <summary>A tower some other family follows. The role comes only from follow lists.</summary>
/// <param name="Concerns">Why its warning might not get out; empty when nothing is known to be wrong.</param>
public sealed record TriggerTowerDto(
    Guid TowerId, long Node, string Name, Guid? FamilyId, string? FamilyName, double Latitude, double Longitude,
    IReadOnlyList<TriggerFollowerDto> Followers, DateTime? LastSetOffAt, IReadOnlyList<string> Concerns,
    DeviceModelDto? Model = null);

public sealed record TriggersDto(DateTime AsOf, IReadOnlyList<TriggerTowerDto> Towers);

public sealed record FollowDirectoryDto(DateTime AsOf, IReadOnlyList<FollowDirectoryTowerDto> Towers);

/// <param name="Status"><c>confirmed</c>, <c>notConfirmed</c>, <c>noAnswer</c> or <c>attention</c>.</param>
public sealed record FollowedTowerDto(
    Guid TowerId, long Node, string Name, string? FamilyName, string Status, string? Problem, string? Warning,
    DateTime? ConfirmedAt, string? ConfirmedBy, DateTime? NoAnswerAt, DateTime AddedAt, DeviceModelDto? Model = null);

/// <param name="Name">Null when the platform knows no tower with this node and key.</param>
public sealed record FollowSiteEntryDto(long Node, string KeyId, Guid? TowerId, string? Name);

/// <summary>One tower of the following family.</summary>
/// <param name="State">
/// <c>applied</c> (the tower's own signature says so), <c>waiting</c>, <c>onPhone</c>, <c>decide</c> (its list
/// was changed on site and differs), <c>refused</c>, <c>notRegistered</c>, <c>noList</c>.
/// </param>
/// <param name="Signed">Whether <paramref name="Holds"/> is the tower's signed word or a phone's.</param>
public sealed record FollowerTowerDto(
    Guid TowerId, string Name, string State, string Text, DateTime? ReportedAt, DateTime? CarriedAt,
    DateTime? ChangedOnSiteAt, string? ChangedOnSiteBy, bool Signed,
    IReadOnlyList<FollowSiteEntryDto>? Holds, DeviceModelDto? Model = null);

/// <param name="Stamp">Sent back with a decision, so that it is not taken on a view that has moved on.</param>
/// <param name="State"><c>applied</c>, <c>waiting</c>, <c>onPhone</c>, <c>decide</c> or <c>noList</c>.</param>
public sealed record FollowListViewDto(
    Guid FamilyId, string FamilyName, long Version, DateTime? UpdatedAt, string? UpdatedBy, bool MayEdit,
    bool NeedsSecondStep, string? SigningUnavailable, string State, string Stamp,
    IReadOnlyList<FollowedTowerDto> Followed, IReadOnlyList<FollowerTowerDto> Towers);

/// <param name="ExpectedVersion">The version the person was looking at.</param>
public sealed record FollowListSaveDto(long ExpectedVersion, IReadOnlyList<Guid> TowerIds);

/// <param name="Choice">
/// <c>platform</c> (the platform's list replaces what towers hold), <c>tower</c> (adopt what
/// <paramref name="TowerId"/> holds) or <c>combine</c> (keep every followed tower of both).
/// </param>
public sealed record FollowResolveDto(string Choice, Guid? TowerId, string Stamp);

public sealed record FollowEntryRefDto(long Node, string KeyId);

/// <summary>A technician's phone says what a tower's list became after a change on site. Not proof.</summary>
public sealed record FollowFieldReportDto(long FollowerNode, DateTime ChangedAt, IReadOnlyList<FollowEntryRefDto> Entries);

/// <summary>A list the platform signed for this phone to take to a tower.</summary>
/// <param name="Frames">Certificate, header and entries in hex, to be given to the tower in this order.</param>
public sealed record FollowCarryListDto(
    Guid TowerId, string TowerName, long Node, long ListVersion, IReadOnlyList<string> Frames,
    IReadOnlyList<long> ViaNodes);

public sealed record FollowCarryDto(string? Unavailable, IReadOnlyList<FollowCarryListDto> Lists);

/// <param name="AgeSeconds">How long the phone has held the tower's signed report.</param>
public sealed record FollowCarriedReportDto(string Frame, int AgeSeconds);

public sealed record FollowHandedDto(long Node, long ListVersion);

public sealed record FollowCarryReportDto(
    IReadOnlyList<FollowCarriedReportDto>? Reports, IReadOnlyList<FollowHandedDto>? Handed);

public sealed record FollowCarryResultDto(int Accepted, int Unverified);
