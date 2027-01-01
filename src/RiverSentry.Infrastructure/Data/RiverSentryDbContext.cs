using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Interfaces;
using RiverSentry.Domain.Entities;

namespace RiverSentry.Infrastructure.Data;

public class RiverSentryDbContext : DbContext
{
    private readonly ICurrentActor _actor;

    public RiverSentryDbContext(DbContextOptions<RiverSentryDbContext> options, ICurrentActor? actor = null)
        : base(options) => _actor = actor ?? new SystemActor();

    internal Actor? ActorOverride { get; set; }
    internal Actor CurrentActor => ActorOverride ?? _actor.Current;

    /// <summary>Audit entries added for the save in progress.</summary>
    internal List<AuditEntry> PendingAudit { get; } = [];

    // Added here so that every context is audited, however it was built.
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.AddInterceptors(AuditInterceptor.Instance);

    public DbSet<ProductType> ProductTypes => Set<ProductType>();
    public DbSet<Family> Families => Set<Family>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<AdminNotice> AdminNotices => Set<AdminNotice>();
    public DbSet<AdminNoticeAcknowledgement> AdminNoticeAcknowledgements => Set<AdminNoticeAcknowledgement>();
    public DbSet<Issue> Issues => Set<Issue>();
    public DbSet<IssueOccurrence> IssueOccurrences => Set<IssueOccurrence>();
    public DbSet<IssueEntry> IssueEntries => Set<IssueEntry>();
    public DbSet<UserReport> UserReports => Set<UserReport>();
    public DbSet<DeviceStatus> DeviceStatuses => Set<DeviceStatus>();
    public DbSet<MaintenanceRecord> MaintenanceRecords => Set<MaintenanceRecord>();
    public DbSet<AlertEvent> AlertEvents => Set<AlertEvent>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<DeviceRegistration> DeviceRegistrations => Set<DeviceRegistration>();
    public DbSet<Area> Areas => Set<Area>();
    public DbSet<AreaFamily> AreaFamilies => Set<AreaFamily>();
    public DbSet<AccessGrant> AccessGrants => Set<AccessGrant>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<SeedBaseline> SeedBaselines => Set<SeedBaseline>();
    public DbSet<TowerKey> TowerKeys => Set<TowerKey>();
    public DbSet<TowerEvent> TowerEvents => Set<TowerEvent>();
    public DbSet<TowerLog> TowerLogs => Set<TowerLog>();
    public DbSet<TowerReport> TowerReports => Set<TowerReport>();
    public DbSet<Incident> Incidents => Set<Incident>();
    public DbSet<IncidentTower> IncidentTowers => Set<IncidentTower>();
    public DbSet<TowerPhone> TowerPhones => Set<TowerPhone>();
    public DbSet<TowerIdentityKey> TowerIdentityKeys => Set<TowerIdentityKey>();
    public DbSet<Follow> Follows => Set<Follow>();
    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();
    public DbSet<TowerWatch> TowerWatches => Set<TowerWatch>();
    public DbSet<TowerHistory> TowerHistory => Set<TowerHistory>();
    public DbSet<RemoteCommand> RemoteCommands => Set<RemoteCommand>();
    public DbSet<RemoteTowerState> RemoteTowerStates => Set<RemoteTowerState>();
    public DbSet<RemoteEvent> RemoteEvents => Set<RemoteEvent>();
    public DbSet<RemoteFreeze> RemoteFreezes => Set<RemoteFreeze>();
    public DbSet<FollowList> FollowLists => Set<FollowList>();
    public DbSet<FollowEntry> FollowEntries => Set<FollowEntry>();
    public DbSet<FollowTowerState> FollowTowerStates => Set<FollowTowerState>();

    public DbSet<PhoneCredential> PhoneCredentials => Set<PhoneCredential>();
    public DbSet<PhoneRevocationList> PhoneRevocationLists => Set<PhoneRevocationList>();

    public DbSet<ApiClient> ApiClients => Set<ApiClient>();
    public DbSet<ApiClientKey> ApiClientKeys => Set<ApiClientKey>();
    public DbSet<ApiClientGrant> ApiClientGrants => Set<ApiClientGrant>();
    public DbSet<LicensedEvent> LicensedEvents => Set<LicensedEvent>();
    public DbSet<Webhook> Webhooks => Set<Webhook>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // ProductType
        modelBuilder.Entity<ProductType>(e =>
        {
            e.ToTable(t => t.IsTemporal());
            e.HasKey(p => p.Id);
            e.HasIndex(p => p.Code).IsUnique();
            e.Property(p => p.ImageRef).HasMaxLength(500);
            e.Property(p => p.Code).HasMaxLength(20).IsRequired();
            e.Property(p => p.Name).HasMaxLength(100).IsRequired();
            e.Property(p => p.Description).HasMaxLength(500);
        });

        // Family
        modelBuilder.Entity<Family>(e =>
        {
            e.ToTable(t => t.IsTemporal());
            e.HasKey(f => f.Id);
            e.Property(f => f.Name).HasMaxLength(200).IsRequired();
            e.Property(f => f.Description).HasMaxLength(1000);
            e.Property(f => f.ContactEmail).HasMaxLength(256);
            e.Property(f => f.ContactPhone).HasMaxLength(50);
            e.Property(f => f.Address).HasMaxLength(500);
        });

        // Device
        modelBuilder.Entity<Device>(e =>
        {
            e.ToTable(t => t.IsTemporal());
            e.HasKey(d => d.Id);
            e.HasIndex(d => d.MacAddress).IsUnique();

            // Basic Info
            e.Property(d => d.Name).HasMaxLength(200).IsRequired();
            e.Property(d => d.MacAddress).HasMaxLength(12).IsRequired();
            e.Property(d => d.Notes).HasMaxLength(2000);

            // Location & Calibration
            e.Property(d => d.LocationDescription).HasMaxLength(500);

            // Owner Information
            e.Property(d => d.OwnerName).HasMaxLength(200);
            e.Property(d => d.OwnerPhone).HasMaxLength(50);
            e.Property(d => d.OwnerEmail).HasMaxLength(256);
            e.Property(d => d.OwnerAddress1).HasMaxLength(200);
            e.Property(d => d.OwnerAddress2).HasMaxLength(200);
            e.Property(d => d.OwnerCity).HasMaxLength(100);
            e.Property(d => d.OwnerState).HasMaxLength(50);
            e.Property(d => d.OwnerZip).HasMaxLength(20);

            // WiFi Configuration
            e.Property(d => d.WifiSsid).HasMaxLength(64);
            e.Property(d => d.WifiIpAddress).HasMaxLength(45); // IPv6 max length

            // Device Status & Authentication
            e.Property(d => d.ApiKeyHash).HasMaxLength(128);
            e.Property(d => d.FirmwareVersion).HasMaxLength(50);
            e.Property(d => d.HardwareVersion).HasMaxLength(50);

            // Ignore computed properties
            e.Ignore(d => d.IsAlarming);
            e.Ignore(d => d.WifiSignalBars);
            e.Ignore(d => d.IsPubliclyVisible);
            e.Ignore(d => d.ReportsState);
            e.Ignore(d => d.ShownState);
            e.Ignore(d => d.IsDisabled);

            // Relationships
            e.HasOne(d => d.ProductType)
                .WithMany(p => p.Devices)
                .HasForeignKey(d => d.ProductTypeId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne(d => d.Family)
                .WithMany(f => f.Devices)
                .HasForeignKey(d => d.FamilyId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // Remote control
        modelBuilder.Entity<RemoteCommand>(e =>
        {
            e.HasKey(c => c.Id);
            e.HasIndex(c => new { c.DeviceId, c.Number }).IsUnique();
            e.HasIndex(c => c.Status);
            e.HasIndex(c => new { c.RequestedByUserId, c.RequestedAt });
            e.Property(c => c.Reason).HasMaxLength(500);
            e.Property(c => c.Incidents).HasMaxLength(200);
            e.Property(c => c.Note).HasMaxLength(500);
            e.Property(c => c.KeyId).HasMaxLength(8);
            e.Property(c => c.PermanentSignature).HasMaxLength(64);
            e.Property(c => c.PermanentCertificate).HasMaxLength(134);
            e.Property(c => c.Frame).HasMaxLength(161);
            e.Property(c => c.Version).IsRowVersion();
            e.HasOne(c => c.Device).WithMany().HasForeignKey(c => c.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<RemoteTowerState>(e =>
        {
            e.HasKey(s => s.DeviceId);
            e.Property(s => s.KeyId).HasMaxLength(8);
            e.Property(s => s.Version).IsRowVersion();
            e.HasOne(s => s.Device).WithMany().HasForeignKey(s => s.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<RemoteEvent>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.DeviceId, x.At });
            e.Property(x => x.What).HasMaxLength(200);
            e.Property(x => x.Detail).HasMaxLength(600);
            e.HasOne(x => x.Device).WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<RemoteFreeze>(e =>
        {
            e.HasKey(f => f.Id);
            e.Property(f => f.Id).ValueGeneratedNever();
            e.Property(f => f.Reason).HasMaxLength(500);
        });

        // Which towers of other families a family follows
        modelBuilder.Entity<FollowList>(e =>
        {
            e.HasKey(l => l.FamilyId);
            e.Property(l => l.Version).IsRowVersion();
            e.HasOne(l => l.Family).WithMany().HasForeignKey(l => l.FamilyId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<FollowEntry>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.FamilyId, x.SourceDeviceId }).IsUnique();
            e.HasIndex(x => x.SourceDeviceId);
            e.Property(x => x.PublicKey).HasMaxLength(64);
            e.Property(x => x.KeyId).HasMaxLength(8);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Label).HasMaxLength(15);
            e.HasOne(x => x.List).WithMany().HasForeignKey(x => x.FamilyId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<FollowTowerState>(e =>
        {
            e.HasKey(s => s.DeviceId);
            e.Property(s => s.KeyId).HasMaxLength(8);
            e.Property(s => s.Digest).HasMaxLength(32);
            e.Property(s => s.ReplaceDigest).HasMaxLength(32);
            e.Property(s => s.Version).IsRowVersion();
            e.HasOne(s => s.Device).WithMany().HasForeignKey(s => s.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });

        // DeviceStatus
        modelBuilder.Entity<DeviceStatus>(e =>
        {
            e.HasKey(s => s.Id);
            e.HasIndex(s => new { s.DeviceId, s.ReceivedAt });
            e.HasOne(s => s.Device)
                .WithMany(d => d.StatusHistory)
                .HasForeignKey(s => s.DeviceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // MaintenanceRecord
        modelBuilder.Entity<MaintenanceRecord>(e =>
        {
            e.HasKey(m => m.Id);
            e.HasIndex(m => new { m.DeviceId, m.PerformedAt });
            e.HasIndex(m => m.ServiceType);
            e.Property(m => m.PerformedBy).HasMaxLength(200);
            e.Property(m => m.Notes).HasMaxLength(2000);
            e.Property(m => m.FirmwareVersionBefore).HasMaxLength(50);
            e.Property(m => m.FirmwareVersionAfter).HasMaxLength(50);
            e.HasOne(m => m.Device)
                .WithMany(d => d.MaintenanceHistory)
                .HasForeignKey(m => m.DeviceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // AlertEvent
        modelBuilder.Entity<AlertEvent>(e =>
        {
            e.HasKey(a => a.Id);
            e.HasIndex(a => a.TriggeredAt);
            e.HasIndex(a => new { a.DeviceId, a.TriggeredAt });
            e.Property(a => a.Description).HasMaxLength(1000);
            e.HasOne(a => a.Device)
                .WithMany(d => d.Alerts)
                .HasForeignKey(a => a.DeviceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // AppUser
        modelBuilder.Entity<AppUser>(e =>
        {
            e.HasKey(u => u.Id);
            e.HasIndex(u => u.ExternalId).IsUnique();
            e.HasIndex(u => u.Email).IsUnique();
            e.Property(u => u.ExternalId).HasMaxLength(128).IsRequired();
            e.Property(u => u.Email).HasMaxLength(256).IsRequired();
            e.Property(u => u.DisplayName).HasMaxLength(200);
        });

        // Subscription
        modelBuilder.Entity<Subscription>(e =>
        {
            e.HasKey(s => s.Id);
            e.HasIndex(s => new { s.UserId, s.DeviceId }).IsUnique();
            e.HasOne(s => s.User)
                .WithMany(u => u.Subscriptions)
                .HasForeignKey(s => s.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(s => s.Device)
                .WithMany(d => d.Subscriptions)
                .HasForeignKey(s => s.DeviceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // DeviceRegistration (for push notifications)
        modelBuilder.Entity<DeviceRegistration>(e =>
        {
            e.HasKey(d => d.Id);
            e.HasIndex(d => d.PushHandle).IsUnique();
            e.Property(d => d.PushHandle).HasMaxLength(512).IsRequired();
            e.HasOne(d => d.User)
                .WithMany(u => u.DeviceRegistrations)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Area
        modelBuilder.Entity<Area>(e =>
        {
            e.ToTable(t => t.IsTemporal());
            e.HasKey(a => a.Id);
            e.Property(a => a.Name).HasMaxLength(200).IsRequired();
            e.Property(a => a.Description).HasMaxLength(1000);
        });

        modelBuilder.Entity<AreaFamily>(e =>
        {
            e.ToTable(t => t.IsTemporal());
            e.HasKey(l => l.Id);
            e.HasIndex(l => new { l.AreaId, l.FamilyId }).IsUnique();
            e.HasOne(l => l.Area).WithMany(a => a.Families).HasForeignKey(l => l.AreaId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(l => l.Family).WithMany().HasForeignKey(l => l.FamilyId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // AccessGrant. Restrict everywhere: grant history must outlive a mistaken delete.
        modelBuilder.Entity<AccessGrant>(e =>
        {
            e.ToTable(t =>
            {
                t.IsTemporal();
                t.HasCheckConstraint("CK_AccessGrants_OneScope",
                    "([AreaId] IS NULL AND [FamilyId] IS NOT NULL) OR ([AreaId] IS NOT NULL AND [FamilyId] IS NULL)");
                t.HasCheckConstraint("CK_AccessGrants_Role", "[Role] IN (1, 2, 3)");
                t.HasCheckConstraint("CK_AccessGrants_Revocation", "[RevokedByUserId] IS NULL OR [RevokedAt] IS NOT NULL");
            });
            e.HasKey(g => g.Id);
            e.HasIndex(g => new { g.UserId, g.AreaId, g.Role }, "IX_AccessGrants_ActiveArea").IsUnique()
                .HasFilter("[RevokedAt] IS NULL AND [AreaId] IS NOT NULL");
            e.HasIndex(g => new { g.UserId, g.FamilyId, g.Role }, "IX_AccessGrants_ActiveFamily").IsUnique()
                .HasFilter("[RevokedAt] IS NULL AND [FamilyId] IS NOT NULL");
            e.HasIndex(g => g.UserId);
            e.HasOne(g => g.User).WithMany().HasForeignKey(g => g.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(g => g.Area).WithMany().HasForeignKey(g => g.AreaId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(g => g.Family).WithMany().HasForeignKey(g => g.FamilyId).OnDelete(DeleteBehavior.Restrict);
        });

        // Audit log: a trigger (see the migration) refuses updates and deletes.
        modelBuilder.Entity<AuditEntry>(e =>
        {
            e.ToTable(t => t.HasTrigger("TR_AuditEntries_AppendOnly"));
            e.HasKey(a => a.Id);
            e.HasIndex(a => a.OccurredAtUtc);
            e.HasIndex(a => new { a.EntityType, a.EntityKey });
            e.Property(a => a.ActorId).HasMaxLength(128);
            e.Property(a => a.Action).HasMaxLength(100).IsRequired();
            e.Property(a => a.EntityType).HasMaxLength(100).IsRequired();
            e.Property(a => a.EntityKey).HasMaxLength(200);
            e.Property(a => a.Source).HasMaxLength(300).IsRequired();
            e.Property(a => a.Reason).HasMaxLength(500);
        });

        modelBuilder.Entity<SeedBaseline>(e =>
        {
            e.HasKey(b => b.Id);
            e.HasIndex(b => new { b.EntityType, b.EntityKey }).IsUnique();
            e.Property(b => b.EntityType).HasMaxLength(50).IsRequired();
            e.Property(b => b.EntityKey).HasMaxLength(100).IsRequired();
        });

        // Tower uploads. Cascade from the tower: only a simulated tower is ever deleted.
        modelBuilder.Entity<TowerKey>(e =>
        {
            e.HasKey(k => k.Id);
            e.HasIndex(k => k.DeviceId);
            e.Property(k => k.SecretHash).HasMaxLength(64).IsRequired();
            e.HasOne(k => k.Device).WithMany().HasForeignKey(k => k.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<TowerEvent>(e =>
        {
            e.HasKey(t => t.Id);
            e.HasIndex(t => new { t.DeviceId, t.LogId, t.Sequence, t.Fingerprint }).IsUnique();
            e.HasIndex(t => new { t.DeviceId, t.ReceivedAt });
            e.Property(t => t.Fingerprint).HasMaxLength(64).IsRequired();
            e.Property(t => t.Record).HasMaxLength(64).IsRequired();
            e.HasOne(t => t.Device).WithMany().HasForeignKey(t => t.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<TowerLog>(e =>
        {
            e.HasKey(t => t.Id);
            e.HasIndex(t => new { t.DeviceId, t.LogId }).IsUnique();
            e.Property(t => t.Version).IsRowVersion();
            e.HasOne(t => t.Device).WithMany().HasForeignKey(t => t.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<TowerReport>(e =>
        {
            e.HasKey(t => t.Id);
            e.HasIndex(t => new { t.DeviceId, t.MeasuredAt });
            e.HasOne(t => t.Device).WithMany().HasForeignKey(t => t.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<Incident>(e =>
        {
            e.HasKey(i => i.Id);
            e.HasIndex(i => new { i.ScopeId, i.OriginNode, i.OriginSequence }).IsUnique();
            e.HasIndex(i => i.StartedAt);
        });
        modelBuilder.Entity<IncidentTower>(e =>
        {
            e.HasKey(t => t.Id);
            e.HasIndex(t => new { t.IncidentId, t.DeviceId }).IsUnique();
            e.HasIndex(t => new { t.DeviceId, t.IsActive });
            e.HasOne(t => t.Incident).WithMany(i => i.Towers).HasForeignKey(t => t.IncidentId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(t => t.Device).WithMany().HasForeignKey(t => t.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<TowerPhone>(e =>
        {
            e.HasKey(t => t.Id);
            e.HasIndex(t => new { t.DeviceId, t.LogId, t.Session }).IsUnique();
            foreach (var name in new[] { nameof(TowerPhone.InstallId), nameof(TowerPhone.Manufacturer),
                         nameof(TowerPhone.Model), nameof(TowerPhone.Os), nameof(TowerPhone.AppVersion),
                         nameof(TowerPhone.Person) })
                e.Property<string>(name).HasMaxLength(255);
            e.HasOne(t => t.Device).WithMany().HasForeignKey(t => t.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });

        // Tower identity
        modelBuilder.Entity<TowerIdentityKey>(e =>
        {
            e.HasKey(k => k.Id);
            e.Property(k => k.PublicKey).HasMaxLength(64).IsRequired();
            e.Property(k => k.SealingPublicKey).HasMaxLength(64).IsRequired();
            e.Property(k => k.KeyId).HasMaxLength(8).IsRequired();
            e.Property(k => k.PredecessorKeyId).HasMaxLength(8);
            e.Property(k => k.ReplacedKeyId).HasMaxLength(8);
            e.Property(k => k.Firmware).HasMaxLength(50);
            e.Property(k => k.RevokedReason).HasMaxLength(500);
            e.HasIndex(k => k.DeviceId);
            // A key belongs to one tower for good.
            e.HasIndex(k => k.PublicKey).IsUnique();
            e.HasIndex(k => k.ClientRequestId).IsUnique();
            e.HasIndex(k => k.DeviceId, "IX_TowerIdentityKeys_OneActive").IsUnique()
                .HasFilter($"[Status] = {(int)IdentityKeyStatus.Active}");
            e.HasOne(k => k.Device).WithMany().HasForeignKey(k => k.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<Issue>(e =>
        {
            e.HasKey(i => i.Id);
            e.HasIndex(i => i.Fingerprint).IsUnique();
            e.HasIndex(i => new { i.Status, i.Severity, i.LastSeenAt });
            e.Property(i => i.Fingerprint).HasMaxLength(32).IsRequired();
            e.Property(i => i.App).HasMaxLength(30).IsRequired();
            e.Property(i => i.ExceptionType).HasMaxLength(100).IsRequired();
            e.Property(i => i.Message).HasMaxLength(1100).IsRequired();
            e.Property(i => i.Operation).HasMaxLength(250).IsRequired();
            e.Property(i => i.Stack).HasMaxLength(8100);
            e.Property(i => i.FirstVersion).HasMaxLength(50);
            e.Property(i => i.LastVersion).HasMaxLength(50);
        });
        modelBuilder.Entity<IssueOccurrence>(e =>
        {
            e.HasKey(o => o.Id);
            e.HasIndex(o => new { o.IssueId, o.At });
            e.HasIndex(o => o.Reference);
            e.Property(o => o.Reference).HasMaxLength(32);
            e.Property(o => o.Version).HasMaxLength(50);
            e.HasOne<Issue>().WithMany().HasForeignKey(o => o.IssueId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<IssueEntry>(e =>
        {
            e.HasKey(h => h.Id);
            e.HasIndex(h => new { h.IssueId, h.At });
            e.Property(h => h.Kind).HasMaxLength(20).IsRequired();
            e.Property(h => h.Text).HasMaxLength(2000).IsRequired();
            e.HasOne<Issue>().WithMany().HasForeignKey(h => h.IssueId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<UserReport>(e =>
        {
            e.HasKey(r => r.Id);
            e.HasIndex(r => new { r.UserId, r.CreatedAt });
            e.HasIndex(r => new { r.Status, r.CreatedAt });
            e.Property(r => r.Text).HasMaxLength(2000).IsRequired();
            e.Property(r => r.Reply).HasMaxLength(2000);
            e.Property(r => r.Page).HasMaxLength(200);
            e.Property(r => r.Reference).HasMaxLength(32);
        });

        modelBuilder.Entity<AdminNotice>(e =>
        {
            e.HasKey(n => n.Id);
            e.Property(n => n.Kind).HasMaxLength(30).IsRequired();
            e.Property(n => n.TowerName).HasMaxLength(200);
            e.Property(n => n.PermanentId).HasMaxLength(20);
            e.Property(n => n.KeyId).HasMaxLength(16);
            e.Property(n => n.Reason).HasMaxLength(500);
            e.HasIndex(n => n.At);
        });
        modelBuilder.Entity<AdminNoticeAcknowledgement>(e =>
        {
            e.HasKey(a => a.Id);
            e.HasIndex(a => new { a.NoticeId, a.UserId }).IsUnique();
        });
        // Signatures are fixed lengths.
        modelBuilder.Entity<TowerEvent>(e =>
        {
            e.Property(t => t.Signature).HasMaxLength(64);
            e.Property(t => t.SignatureKeyId).HasMaxLength(8);
        });
        modelBuilder.Entity<TowerReport>(e =>
        {
            e.Property(t => t.Signature).HasMaxLength(64);
            e.Property(t => t.SignatureKeyId).HasMaxLength(8);
            e.Property(t => t.SignedStatus).HasMaxLength(64);
        });
        modelBuilder.Entity<TowerPhone>(e =>
        {
            e.Property(t => t.Signature).HasMaxLength(64);
            e.Property(t => t.SignatureKeyId).HasMaxLength(8);
            e.Property(t => t.ContentHash).HasMaxLength(32);
        });

        // Phone certificates
        modelBuilder.Entity<PhoneCredential>(e =>
        {
            e.HasKey(c => c.Id);
            e.Property(c => c.DeviceName).HasMaxLength(100).IsRequired();
            e.Property(c => c.Platform).HasMaxLength(10).IsRequired();
            e.Property(c => c.PublicKey).HasMaxLength(64).IsRequired();
            e.Property(c => c.GuardedPublicKey).HasMaxLength(64);
            e.Property(c => c.RevokeReason).HasMaxLength(500);
            e.Property(c => c.Version).IsRowVersion();
            e.HasIndex(c => c.UserId);
            e.HasIndex(c => c.Serial).IsUnique().HasFilter("[Serial] IS NOT NULL");
            // A key is enrolled once; only a rejected request frees it.
            e.HasIndex(c => c.PublicKey).IsUnique().HasFilter($"[Status] <> {(int)PhoneCredentialStatus.Rejected}");
            e.HasOne(c => c.User).WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<PhoneRevocationList>(e =>
        {
            e.HasKey(l => l.Id);
            e.Property(l => l.Id).ValueGeneratedNever();
            e.Property(l => l.Signed).HasMaxLength(586).IsRequired();
            e.Property(l => l.Version).IsRowVersion();
        });

        // Licensed API
        modelBuilder.Entity<ApiClient>(e =>
        {
            e.ToTable(t => t.IsTemporal());
            e.HasKey(c => c.Id);
            e.Property(c => c.Name).HasMaxLength(200).IsRequired();
        });
        modelBuilder.Entity<ApiClientKey>(e =>
        {
            e.HasKey(k => k.Id);
            e.HasIndex(k => k.ClientId);
            e.Property(k => k.SecretHash).HasMaxLength(64).IsRequired();
            e.HasOne(k => k.Client).WithMany(c => c.Keys).HasForeignKey(k => k.ClientId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ApiClientGrant>(e =>
        {
            // A grant taken away is deleted; the temporal history keeps it.
            e.ToTable(t =>
            {
                t.IsTemporal();
                t.HasCheckConstraint("CK_ApiClientGrants_OneScope",
                    "([AreaId] IS NULL AND [FamilyId] IS NOT NULL) OR ([AreaId] IS NOT NULL AND [FamilyId] IS NULL)");
            });
            e.HasKey(g => g.Id);
            e.HasIndex(g => g.ClientId);
            e.HasOne(g => g.Client).WithMany(c => c.Grants).HasForeignKey(g => g.ClientId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne(g => g.Area).WithMany().HasForeignKey(g => g.AreaId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(g => g.Family).WithMany().HasForeignKey(g => g.FamilyId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<LicensedEvent>(e =>
        {
            e.HasKey(v => v.Id);
            e.Property(v => v.Version).IsRowVersion();
            e.HasIndex(v => v.Version).IsUnique();
            e.HasOne(v => v.Device).WithMany().HasForeignKey(v => v.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<Webhook>(e =>
        {
            e.HasKey(w => w.Id);
            e.HasIndex(w => w.ClientId);
            e.Property(w => w.Url).HasMaxLength(500).IsRequired();
            e.Property(w => w.SecretProtected).HasMaxLength(1000).IsRequired();
            e.Property(w => w.DisabledReason).HasMaxLength(200);
            e.Property(w => w.Version).IsRowVersion();
            e.HasOne(w => w.Client).WithMany().HasForeignKey(w => w.ClientId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<WebhookDelivery>(e =>
        {
            e.HasKey(d => d.Id);
            e.HasIndex(d => new { d.WebhookId, d.EventId }).IsUnique();
            e.HasIndex(d => new { d.Status, d.NextAttemptAt });
            e.HasIndex(d => new { d.WebhookId, d.CreatedAt });
            e.Property(d => d.LastError).HasMaxLength(200);
            e.HasOne(d => d.Webhook).WithMany().HasForeignKey(d => d.WebhookId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(d => d.Event).WithMany().HasForeignKey(d => d.EventId).OnDelete(DeleteBehavior.Cascade);
        });

        // Following and notifications
        modelBuilder.Entity<Follow>(e =>
        {
            e.ToTable(t => t.HasCheckConstraint("CK_Follows_OneScope",
                "(CASE WHEN [DeviceId] IS NULL THEN 0 ELSE 1 END) + (CASE WHEN [FamilyId] IS NULL THEN 0 ELSE 1 END)"
                + " + (CASE WHEN [AreaId] IS NULL THEN 0 ELSE 1 END) = 1"));
            e.HasKey(f => f.Id);
            e.HasIndex(f => new { f.UserId, f.DeviceId }).IsUnique().HasFilter("[DeviceId] IS NOT NULL");
            e.HasIndex(f => new { f.UserId, f.FamilyId }).IsUnique().HasFilter("[FamilyId] IS NOT NULL");
            e.HasIndex(f => new { f.UserId, f.AreaId }).IsUnique().HasFilter("[AreaId] IS NOT NULL");
            e.HasOne(f => f.User).WithMany().HasForeignKey(f => f.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(f => f.Device).WithMany().HasForeignKey(f => f.DeviceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(f => f.Family).WithMany().HasForeignKey(f => f.FamilyId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(f => f.Area).WithMany().HasForeignKey(f => f.AreaId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<UserNotification>(e =>
        {
            e.HasKey(n => n.Id);
            e.HasIndex(n => new { n.UserId, n.DedupKey }).IsUnique();
            e.HasIndex(n => new { n.UserId, n.CreatedAt });
            e.HasIndex(n => n.CreatedAt);
            e.Property(n => n.DedupKey).HasMaxLength(120).IsRequired();
            e.Property(n => n.Title).HasMaxLength(300).IsRequired();
            e.Property(n => n.Body).HasMaxLength(600).IsRequired();
            e.HasOne(n => n.User).WithMany().HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(n => n.Device).WithMany().HasForeignKey(n => n.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<TowerWatch>(e =>
        {
            e.HasKey(w => w.DeviceId);
            e.Property(w => w.DeviceId).ValueGeneratedNever();
            e.Property(w => w.Version).IsRowVersion();
            e.HasOne(w => w.Device).WithMany().HasForeignKey(w => w.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<TowerHistory>(e =>
        {
            e.HasKey(h => h.Id);
            e.HasIndex(h => new { h.DeviceId, h.At });
            e.HasIndex(h => h.At);
            e.HasOne(h => h.Device).WithMany().HasForeignKey(h => h.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });

        // Reference and tower data is applied at startup by DatabaseSeeder, not by migrations:
        // a generated migration would overwrite what people have edited.
    }
}
