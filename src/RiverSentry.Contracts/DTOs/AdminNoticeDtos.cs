namespace RiverSentry.Contracts.DTOs.V1;

/// <param name="Kind">keyReplaced or keyRevoked.</param>
public sealed record AdminNoticeDto(
    Guid Id, DateTime At, string Kind, Guid TowerId, string TowerName, string PermanentId, string KeyId, string? By,
    string? Reason);
