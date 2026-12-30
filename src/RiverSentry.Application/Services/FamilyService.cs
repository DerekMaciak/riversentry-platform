using RiverSentry.Application.Interfaces;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;

namespace RiverSentry.Application.Services;

public class FamilyService
{
    private readonly IFamilyRepository _familyRepo;

    public FamilyService(IFamilyRepository familyRepo)
    {
        _familyRepo = familyRepo;
    }

    /// <summary>
    /// How many towers of this family anonymous callers may know about, or null when the family
    /// itself must be hidden because everything in it is private (a residence, with its address).
    /// </summary>
    public static int? PublicDeviceCount(Family family, PublicListing listing)
    {
        var count = family.Devices.Count(listing.Lists);
        return count == 0 && (family.Devices.Count > 0 || family.HiddenWhileEmpty) ? null : count;
    }

    public async Task<IReadOnlyList<Family>> GetAllFamiliesAsync(CancellationToken ct = default)
    {
        return await _familyRepo.GetAllAsync(ct);
    }

    public async Task<Family?> GetFamilyByIdAsync(Guid id, CancellationToken ct = default)
    {
        return await _familyRepo.GetByIdAsync(id, ct);
    }
}
