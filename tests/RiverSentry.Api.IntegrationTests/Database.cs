using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RiverSentry.Application.Interfaces;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Testing;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>A throwaway database with the real infrastructure services, without the web host.</summary>
internal sealed class Database : IAsyncDisposable
{
    private readonly TestDatabase _database = new();
    private readonly ServiceProvider _services;

    public sealed class TestActor : ICurrentActor
    {
        public Actor Current { get; set; } = new(ActorType.User, "tester", "test");
    }

    public TestActor Who { get; } = new();

    private Database()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ICurrentActor>(Who);
        services.AddInfrastructure(_database.ConnectionString);
        _services = services.BuildServiceProvider();
    }

    public static Database Empty() => new();

    /// <summary>Migrated and seeded, as at API startup.</summary>
    public static async Task<Database> CreateAsync()
    {
        var database = new Database();
        await database.RunAsync(db => db.Database.MigrateAsync());
        await database.SeedAsync();
        return database;
    }

    public async Task<T> QueryAsync<T>(Func<RiverSentryDbContext, Task<T>> work)
    {
        using var scope = _services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<RiverSentryDbContext>());
    }

    public Task RunAsync(Func<RiverSentryDbContext, Task> work) =>
        QueryAsync(async db => { await work(db); return true; });

    public async Task<T> ServiceAsync<TService, T>(Func<TService, Task<T>> work) where TService : notnull
    {
        using var scope = _services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<TService>());
    }

    public Task SeedAsync(bool developmentSystem = false) =>
        RunAsync(db => DatabaseSeeder.SeedAsync(db, NullLogger.Instance, developmentSystem));

    public Task SaveAsync(params object[] entities) => RunAsync(async db =>
    {
        db.AddRange(entities);
        await db.SaveChangesAsync();
    });

    /// <summary>A change made outside the application, which only seeding's baseline can notice.</summary>
    public Task SqlAsync(FormattableString sql) => RunAsync(db => db.Database.ExecuteSqlAsync(sql));

    public Task<List<AuditEntry>> AuditAsync(string entityKey) => QueryAsync(db =>
        db.AuditEntries.AsNoTracking().Where(a => a.EntityKey == entityKey).OrderBy(a => a.OccurredAtUtc).ToListAsync());

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        await _database.DisposeAsync();
    }

    public static Device NewDevice(string mac, Guid? familyId = null, int productTypeId = 2) => new()
    {
        Id = Guid.NewGuid(), Name = "Test " + mac, MacAddress = mac, ProductTypeId = productTypeId,
        FamilyId = familyId, Latitude = 30, Longitude = -99, CreatedAt = DateTime.UtcNow,
        // An RS-1B that was listed before registration was required.
        GrandfatheredAt = DateTime.UtcNow
    };

    public static AppUser NewUser(bool admin = false)
    {
        var id = Guid.NewGuid();
        return new() { Id = id, ExternalId = id.ToString(), Email = $"{id:N}@example.test", IsPlatformAdmin = admin };
    }
}
