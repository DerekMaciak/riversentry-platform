using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RiverSentry.Infrastructure.Access;
using RiverSentry.Application.Interfaces;
using RiverSentry.Application.Services;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Infrastructure.Repositories;
using RiverSentry.Infrastructure.Services;

namespace RiverSentry.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString)
    {
        // Database
        services.AddDbContext<RiverSentryDbContext>(options =>
            // Azure SQL drops connections, and the first query on a cold Basic database can be slow.
            options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure().CommandTimeout(60))
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning)));

        // Auditing and access. The host replaces ICurrentActor with one that knows the caller.
        services.TryAddScoped<ICurrentActor, SystemActor>();
        services.AddScoped<IAuditLog, AuditLog>();
        services.AddScoped<IAccessQuery, AccessQuery>();

        // Repositories
        services.AddScoped<IDeviceRepository, DeviceRepository>();
        services.AddScoped<IDeviceStatusRepository, DeviceStatusRepository>();
        services.AddScoped<IAlertRepository, AlertRepository>();
        services.AddScoped<ISubscriptionRepository, SubscriptionRepository>();
        services.AddScoped<IMaintenanceRepository, MaintenanceRepository>();
        services.AddScoped<IFamilyRepository, FamilyRepository>();

        // Application services
        services.AddScoped<DeviceService>();
        services.AddScoped<AlertService>();
        services.AddScoped<MaintenanceService>();
        services.AddScoped<FamilyService>();
        services.AddScoped<PermissionService>();
        services.AddScoped<Ingest.TowerIngestService>();

        // Notification (stub — replace with Azure Notification Hubs in Phase 3)
        services.AddScoped<INotificationDispatcher, StubNotificationDispatcher>();

        return services;
    }
}
