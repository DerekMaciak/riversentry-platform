using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RiverSentry.Api.Security;
using RiverSentry.Api.Issues;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>
/// Where the website and River Sentry's other services send their errors. They need the shared report key,
/// because much of what fails happens with nobody signed in. With no key set, everything is refused.
/// </summary>
[Route("api/v1/diagnostics")]
public sealed class DiagnosticsController(
    RiverSentryDbContext db, PermissionService permissions, IssueStore issues)
    : V1Controller(db, permissions)
{
    public const int MaxBatch = 50;

    [HttpPost("errors")]
    [AllowAnonymous]
    [RequireReportKey]
    [RequestSizeLimit(1024 * 1024)]
    public async Task<IActionResult> Errors(ErrorBatchDto batch, CancellationToken ct)
    {
        if (batch.Errors is null || batch.Errors.Count > MaxBatch) return Invalid("Too many errors at once.");

        await issues.RecordAsync(batch.Errors, ct);
        return NoContent();
    }
}
