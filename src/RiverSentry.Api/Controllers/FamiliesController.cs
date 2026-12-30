using Microsoft.AspNetCore.Mvc;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs;
using RiverSentry.Domain;

namespace RiverSentry.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class FamiliesController : ControllerBase
{
    private readonly FamilyService _familyService;

    private readonly PublicListing _listing;

    public FamiliesController(FamilyService familyService, PublicListing listing)
    {
        _listing = listing;
        _familyService = familyService;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DeviceFamilyDto>>> GetFamilies(CancellationToken ct)
    {
        var families = await _familyService.GetAllFamiliesAsync(ct);

        var dtos = families
            .Where(f => FamilyService.PublicDeviceCount(f, _listing) is not null)
            .Select(f => new DeviceFamilyDto
        {
            Id = f.Id,
            Name = f.Name,
            Description = f.Description,
            WebsiteUrl = f.WebsiteUrl,
            LogoUrl = f.LogoUrl,
            Address = f.Address,
            ContactEmail = f.ContactEmail,
            DeviceCount = FamilyService.PublicDeviceCount(f, _listing)!.Value,
            OnlineCount = 0, // RS-1B
            OfflineCount = 0 // RS-1B
        }).OrderBy(f => f.Name).ToList();

        return Ok(dtos);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<DeviceFamilyDto>> GetFamily(Guid id, CancellationToken ct)
    {
        var family = await _familyService.GetFamilyByIdAsync(id, ct);

        if (family == null || FamilyService.PublicDeviceCount(family, _listing) is not { } deviceCount)
            return NotFound();

        return Ok(new DeviceFamilyDto
        {
            Id = family.Id,
            Name = family.Name,
            Description = family.Description,
            WebsiteUrl = family.WebsiteUrl,
            LogoUrl = family.LogoUrl,
            Address = family.Address,
            ContactEmail = family.ContactEmail,
            DeviceCount = deviceCount,
            OnlineCount = 0,
            OfflineCount = 0
        });
    }
}
