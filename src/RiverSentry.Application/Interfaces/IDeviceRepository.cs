using System.Linq.Expressions;
using RiverSentry.Domain.Entities;

namespace RiverSentry.Application.Interfaces;

public interface IDeviceRepository
{
    Task<IReadOnlyList<Device>> GetAllAsync(CancellationToken ct = default);
    /// <summary>
    /// The rows the rule lists, so that the anonymous reads do not load towers they leave out. The caller
    /// still applies the rule to what comes back.
    /// </summary>
    Task<IReadOnlyList<Device>> GetListedAsync(Expression<Func<Device, bool>> listed, CancellationToken ct = default) =>
        GetAllAsync(ct);
    Task<Device?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<Device?> GetByMacAddressAsync(string macAddress, CancellationToken ct = default);
    Task AddAsync(Device device, CancellationToken ct = default);
    Task UpdateAsync(Device device, CancellationToken ct = default);
}
