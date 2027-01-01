using Microsoft.AspNetCore.Mvc;
using RiverSentry.Api.Controllers.V1;
using RiverSentry.Api.Controllers.V1.Admin;
using RiverSentry.Api.Security;
using RiverSentry.Application.Interfaces;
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
        return new DemoStatusDto(true, held.Families, held.Towers, held.Guards, held.Sounding, flood.Step, DemoFlood.Steps, flood.Playing);
    }
}

/// <summary>
/// The demo buttons, for River Sentry administrators. Where demo data is not allowed (<see cref="DemoGate"/>)
/// every one of them refuses and writes nothing.
/// <para>
/// Each runs as a <see cref="DemoJobs"/> job. One that is over soon is answered 204, or with why it did not
/// happen; one that is still running is answered 202 with the job, and GET on this route says how it ends.
/// </para>
/// </summary>
[Route("api/v1/admin/demo")]
public sealed class DemoController(
    RiverSentryDbContext db, PermissionService permissions, DemoGate gate, DemoService demo, DemoFlood flood,
    DemoJobs jobs, IConfiguration configuration)
    : AdminController(db, permissions)
{
    private const string Entity = "DemoData";

    /// <summary>The latest job, or 204 when there has been none since the server started.</summary>
    [HttpGet]
    public async Task<ActionResult<DemoJobDto>> Job()
    {
        if (await RefuseDemoAsync() is { } no) return no;
        return jobs.Latest is { } job ? job : NoContent();
    }

    [HttpPost("load")]
    public async Task<IActionResult> Load()
    {
        if (await RefuseDemoAsync() is { } no) return no;
        var user = UserId;
        return await RunAsync(DemoJobDto.Load, async (services, stage) =>
        {
            await services.GetRequiredService<DemoFlood>().HaltAsync();
            await services.GetRequiredService<DemoService>().LoadAsync(user, CancellationToken.None, stage);
            return null;
        });
    }

    [HttpPost("flood")]
    public async Task<IActionResult> Play(CancellationToken ct)
    {
        if (await RefuseDemoAsync() is { } no) return no;
        if (jobs.Latest is not { Running: true } && (await demo.StatusAsync(ct)).Towers == 0)
            return Clash("Load the demo data first.");
        return await RunAsync(DemoJobDto.Play, async (_, stage) =>
        {
            stage("starting the flood from calm");
            await flood.PlayAsync(CancellationToken.None);
            return null;
        });
    }

    [HttpDelete("flood")]
    public async Task<IActionResult> End()
    {
        if (await RefuseDemoAsync() is { } no) return no;
        return await RunAsync(DemoJobDto.Stop, async (_, stage) =>
        {
            stage("setting every tower to calm");
            await flood.StopAsync(CancellationToken.None);
            return null;
        });
    }

    [HttpDelete]
    public async Task<IActionResult> Remove()
    {
        if (await RefuseDemoAsync() is { } no) return no;
        return await RunAsync(DemoJobDto.Remove, async (services, stage) =>
        {
            await services.GetRequiredService<DemoFlood>().HaltAsync();
            return await services.GetRequiredService<DemoService>().RemoveAsync(CancellationToken.None, stage);
        });
    }

    private async Task<IActionResult> RunAsync(string kind, DemoJobs.Work work)
    {
        var actor = HttpContext.RequestServices.GetRequiredService<ICurrentActor>().Current;
        var (job, finished) = jobs.Start(kind, actor, work);
        if (finished is null) return Clash(DemoJobs.Busy(job.Kind));

        var wait = TimeSpan.FromMilliseconds(
            Math.Clamp(configuration.GetValue("Demo:AnswerWithinMilliseconds", 5000), 0, 120_000));
        // Leaving the page stops the waiting here, and not the job.
        if (await Task.WhenAny(finished, Task.Delay(wait, HttpContext.RequestAborted)) != finished)
            return Accepted(jobs.Latest);

        var end = await finished;
        if (end.Job.State == DemoJobDto.Done) return NoContent();
        return end.Refused
            ? Clash(end.Job.Error!)
            : StatusCode(StatusCodes.Status500InternalServerError, new { error = end.Job.Error });
    }

    private async Task<ActionResult?> RefuseDemoAsync()
    {
        if (await RequireAdminAsync(Entity, null) is { } refused) return refused;
        return gate.Enabled ? null
            : StatusCode(StatusCodes.Status403Forbidden, new { error = DemoGate.Refusal });
    }
}
