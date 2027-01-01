using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Help;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>Help topics the signed-in user may see. The assistant's source of knowledge, and the phone apps'.</summary>
[Route("api/v1/help")]
public sealed class HelpController(RiverSentryDbContext db, PermissionService permissions, HelpService help)
    : V1Controller(db, permissions)
{
    [HttpGet]
    public async Task<IReadOnlyList<HelpTopicDto>> List(string? q, string? route, CancellationToken ct)
    {
        var audience = await AudienceAsync(ct);
        var found = route is { Length: > 0 } ? help.ForRoute(route, audience)
            : help.Search(q is { Length: > 2000 } ? q[..2000] : q, audience, anyWord: true);
        return found.Select(ToDto).ToList();
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<HelpTopicDto>> Get(string id, CancellationToken ct) =>
        help.Get(id, await AudienceAsync(ct)) is { } topic ? ToDto(topic) : NotFound();

    private async Task<HelpAudience> AudienceAsync(CancellationToken ct)
    {
        var user = await Db.Users.AsNoTracking().SingleAsync(u => u.Id == UserId, ct);
        var grants = await Db.AccessGrants.AsNoTracking().Where(g => g.UserId == user.Id && g.RevokedAt == null)
            .Select(g => new { g.Role, g.AreaId }).ToListAsync(ct);
        return HelpAudience.Of(user.IsPlatformAdmin, user.IsPlatformTechnician,
            grants.Select(g => (g.Role, g.AreaId != null)));
    }

    private static HelpTopicDto ToDto(HelpTopic topic) => new(topic.Id, topic.Title, topic.Routes, topic.Text);
}
