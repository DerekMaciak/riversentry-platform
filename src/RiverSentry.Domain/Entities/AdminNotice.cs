namespace RiverSentry.Domain.Entities;

/// <summary>
/// Something every administrator is told on each screen until they say they have seen it. Kept for good.
/// </summary>
public class AdminNotice
{
    public const string KeyReplaced = "keyReplaced";
    public const string KeyRevoked = "keyRevoked";

    public Guid Id { get; set; }
    public DateTime At { get; set; }
    public string Kind { get; set; } = string.Empty;

    /// <summary>Not a relationship: the notice outlives whatever it is about.</summary>
    public Guid DeviceId { get; set; }

    public string TowerName { get; set; } = string.Empty;
    public string PermanentId { get; set; } = string.Empty;
    public string KeyId { get; set; } = string.Empty;
    public Guid ByUserId { get; set; }
    public string? Reason { get; set; }
}

/// <summary>One administrator has seen one notice. Others are still told.</summary>
public class AdminNoticeAcknowledgement
{
    public Guid Id { get; set; }
    public Guid NoticeId { get; set; }
    public Guid UserId { get; set; }
    public DateTime At { get; set; }
}
