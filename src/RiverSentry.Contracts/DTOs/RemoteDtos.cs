namespace RiverSentry.Contracts.DTOs.V1;

// Remote tower commands (docs/remote-commands.md). Nothing here is "done" unless the tower's signed answer says so.

/// <summary>Exactly one of <see cref="TowerId"/> and <see cref="FamilyId"/>: there is no "select all".</summary>
/// <param name="Action">alarmOff, disable, permanent or enable.</param>
/// <param name="Hours">1 to 72, for disable.</param>
/// <param name="Confirm">The tower's or family's name, typed.</param>
public sealed record RemoteRequestDto(
    string Action, Guid? TowerId, Guid? FamilyId, int? Hours, int ReasonCode, string Reason, string Confirm);

public sealed record RemoteSkippedDto(Guid TowerId, string Name, string Why);

public sealed record RemoteRequestedDto(
    Guid BatchId, IReadOnlyList<RemoteCommandDto> Commands, IReadOnlyList<RemoteSkippedDto> Skipped);

/// <summary>What the holder of the permanent key has to sign, away from the server.</summary>
public sealed record RemoteSignatureNeededDto(
    string NodeHex, string KeyId, long Number, int ReasonCode, bool CertificateNeeded, string Command);

/// <param name="Status">
/// requested (queued), onPhone, delivered, confirmed (applied, by the tower's own signature), refused, expired or
/// cancelled.
/// </param>
/// <param name="Summary">The same in plain words, with what is and is not known.</param>
public sealed record RemoteCommandDto(
    Guid Id, Guid BatchId, Guid TowerId, string TowerName, string Action, int Stage, int? Hours, string Reason,
    string? RequestedBy, DateTime RequestedAt, DateTime? ExpiresAt, DateTime? SentAt, string? SentVia,
    DateTime? AnsweredAt, string Status, string Summary, bool Open, RemoteSignatureNeededDto? SignatureNeeded);

/// <param name="Disable">none, timed or permanent: only what the tower's signed answers have said.</param>
/// <param name="ActiveIncidents">Alarms an alarm off would end.</param>
public sealed record RemoteTowerDto(
    Guid TowerId, string Name, Guid? FamilyId, string? FamilyName, bool CanBeCommanded, string? WhyNot,
    string Disable, DateTime? DisabledUntil, DateTime? ConfirmedAt, bool PermanentPending, DateTime? LastAnswerAt,
    bool WaterWet, int ActiveIncidents);

/// <param name="Unavailable">Why no command can be signed; null when it can.</param>
/// <param name="MayCommand">The caller is the named owner.</param>
/// <param name="MfaNeeded">The caller's sign-in shows no second step.</param>
public sealed record RemoteOverviewDto(
    string? Unavailable, bool MayCommand, bool MayFreeze, bool MfaNeeded, bool Frozen, string? FrozenBy,
    DateTime? FrozenAt, string? FrozenReason, IReadOnlyList<RemoteTowerDto> Towers,
    IReadOnlyList<RemoteCommandDto> Commands);

/// <param name="Frame">
/// The signature: either the 64 bytes alone, or the whole command frame printed by scripts/remote_commands.py.
/// </param>
/// <param name="Certificate">The permanent key's certificate frame; needed the first time.</param>
public sealed record RemoteSignatureDto(string Frame, string? Certificate);

public sealed record RemoteFreezeDto(bool Frozen, string Reason);

// Carrying by phone (docs/remote-commands.md). The phone only carries: the tower verifies every frame itself.

/// <param name="Certificates">Hex certificate frames, given to the tower before the command.</param>
/// <param name="Frame">The hex command frame.</param>
/// <param name="UsableSeconds">After this the tower would refuse it; the phone drops it.</param>
/// <param name="ViaNodes">Towers that can be given it: the target, and others of its family, which send it on.</param>
public sealed record RemoteCarryCommandDto(
    Guid Id, Guid TowerId, string TowerName, string Action, int Stage, long Node, long Number,
    IReadOnlyList<string> Certificates, string Frame, int UsableSeconds, IReadOnlyList<long> ViaNodes);

/// <param name="Unavailable">Why nothing can be signed; null when it can.</param>
/// <param name="Commands">Everything the caller's phone may carry now. It replaces what the phone held.</param>
public sealed record RemoteCarryDto(string? Unavailable, IReadOnlyList<RemoteCarryCommandDto> Commands);

/// <param name="Frame">A tower's signed answer or status, in hex, as the tower gave it.</param>
/// <param name="AgeSeconds">How long ago the phone read it from the tower.</param>
public sealed record RemoteCarriedAnswerDto(string Frame, int AgeSeconds);

/// <param name="ViaNode">The tower the phone was connected to.</param>
public sealed record RemoteHandedDto(Guid CommandId, long ViaNode);

public sealed record RemoteCarryReportDto(
    IReadOnlyList<RemoteCarriedAnswerDto>? Answers, IReadOnlyList<RemoteHandedDto>? Handed);

/// <param name="Receipts">Hex receipt frames: given to a tower, they stop it repeating an answer.</param>
/// <param name="Unverified">Answers that verified against no registered tower key and were not counted.</param>
public sealed record RemoteCarryResultDto(IReadOnlyList<string> Receipts, int Unverified);
