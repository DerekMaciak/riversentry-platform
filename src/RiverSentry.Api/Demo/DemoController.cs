using Microsoft.AspNetCore.Mvc;
using RiverSentry.Api.Controllers.V1;
using RiverSentry.Api.Controllers.V1.Admin;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Demo;

/// <summary>What any signed-in person may ask: whether a simulation is running, so that it can be said.</summary>
[Route("api/v1/demo")]
public sealed class DemoStatusController(
    RiverSentryDbContext db, PermissionService permissions, DemoGate gate, DemoService demo, DemoFlood flood)
    : V1Controller(db, permissions)
{
    [HttpGet]
    public async Task<DemoStatusDto> Get(CancellationToken ct)
    {
        if (!gate.Enabled) return new DemoStatusDto(false, 0, 0, 0, 0, 0, DemoFlood.Steps);
        var held = await demo.StatusAsync(ct);
        return new DemoStatusDto(true, held.Families, held.Towers, held.Guards, held.Sounding, flood.Step, DemoFlood.Steps);
    }
}

/// <summary>
/// The demo buttons, for River Sentry administrators. Where demo data is not allowed (<see cref="DemoGate"/>)
/// every one of them refuses and writes nothing.
/// </summary>
[Route("api/v1/admin/demo")]
public sealed class DemoController(
    RiverSentryDbContext db, PermissionService permissions, DemoGate gate, DemoService demo, DemoFlood flood)
    : AdminController(db, permissions)
{
    private const string Entity = "DemoData";

    [HttpPost("load")]
    public async Task<IActionResult> Load(CancellationToken ct)
    {
        if (await RefuseDemoAsync() is { } no) return no;
        await flood.HaltAsync();
        // A load that has begun finishes even if the page is left.
        await demo.LoadAsync(UserId, CancellationToken.None);
        return NoContent();
    }

    [HttpPost("flood")]
    public async Task<IActionResult> Play(CancellationToken ct)
    {
        if (await RefuseDemoAsync() is { } no) return no;
        if ((await demo.StatusAsync(ct)).Towers == 0) return Clash("Load the demo data first.");
        await flood.PlayAsync(CancellationToken.None);
        return NoContent();
    }

    [HttpDelete("flood")]
    public async Task<IActionResult> End(CancellationToken ct)
    {
        if (await RefuseDemoAsync() is { } no) return no;
        await flood.StopAsync(CancellationToken.None);
        return NoContent();
    }

    [HttpDelete]
    public async Task<IActionResult> Remove(CancellationToken ct)
    {
        if (await RefuseDemoAsync() is { } no) return no;
        await flood.HaltAsync();
        return await demo.RemoveAsync(CancellationToken.None) is { } why ? Clash(why) : NoContent();
    }

    private async Task<ActionResult?> RefuseDemoAsync()
    {
        if (await RequireAdminAsync(Entity, null) is { } refused) return refused;
        return gate.Enabled ? null
            : StatusCode(StatusCodes.Status403Forbidden, new { error = DemoGate.Refusal });
    }
}
