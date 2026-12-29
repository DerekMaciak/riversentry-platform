using RiverSentry.Domain.Entities;

namespace RiverSentry.Application.Interfaces;

public interface IAlertRepository
{
    /// <summary>Alerts of publicly visible devices only.</summary>
    Task<IReadOnlyList<AlertEvent>> GetRecentPublicAsync(int count = 50, CancellationToken ct = default);
    /// <summary>Alerts of publicly visible devices only.</summary>
    Task<IReadOnlyList<AlertEvent>> GetActivePublicAsync(CancellationToken ct = default);
    Task<AlertEvent?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task AddAsync(AlertEvent alert, CancellationToken ct = default);
    Task UpdateAsync(AlertEvent alert, CancellationToken ct = default);
}
