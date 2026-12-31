using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1.Admin;

/// <summary>
/// Data maintenance: everything under /api/v1/admin is for River Sentry administrators, including reading.
/// There is deliberately no delete: records with history are deactivated where they can be.
/// </summary>
public abstract class AdminController(RiverSentryDbContext db, PermissionService permissions)
    : V1Controller(db, permissions)
{
    protected async Task<ActionResult?> RequireAdminAsync(string entityType, object? key) =>
        await RefuseAsync(PermissionService.Platform(await AccessAsync()), entityType, key);

    /// <summary>
    /// What the editable values were when read. Only those values count, so a tower reporting in does not
    /// make an open form stale.
    /// </summary>
    protected static string VersionOf(params object?[] values) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(values)), 0, 16);

    protected ActionResult Stale() => Clash(AdminMessages.Stale);

    /// <summary>
    /// Runs a change in one transaction. <paramref name="work"/> must lock the row before reading it, so that
    /// of two changes made from the same version only the first is saved.
    /// </summary>
    protected Task<TResult> InTransactionAsync<TResult>(Func<Task<TResult>> work, CancellationToken ct) =>
        Db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            Db.ChangeTracker.Clear(); // a retry starts from what is stored
            await using var transaction = await Db.Database.BeginTransactionAsync(ct);
            var result = await work();
            await transaction.CommitAsync(ct);
            return result;
        });

    protected static int Size(int pageSize) => pageSize <= 0 ? 25 : Math.Min(pageSize, 200);
    protected static int Skip(int page, int pageSize) =>
        (int)Math.Min((long)Math.Max(page, 0) * Size(pageSize), int.MaxValue);
}

internal static class Sorting
{
    public static IOrderedQueryable<T> By<T, TKey>(
        this IQueryable<T> query, System.Linq.Expressions.Expression<Func<T, TKey>> key, bool desc) =>
        desc ? query.OrderByDescending(key) : query.OrderBy(key);
}
