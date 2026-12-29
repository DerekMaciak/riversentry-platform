using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Security;

/// <summary>
/// Turns a validated token into our own user row, created with no grants at first sign-in. Accounts are
/// matched on the sign-in object id only, never on email.
/// </summary>
public sealed class SignedInUserMiddleware(RequestDelegate next)
{
    private const string UserIdItem = "RiverSentry.UserId";

    /// <summary>"Admin:FirstAdminEmail". Never logged.</summary>
    public const string FirstAdminSetting = "Admin:FirstAdminEmail";

    public static Guid? UserIdOf(HttpContext context) => context.Items[UserIdItem] as Guid?;

    public async Task InvokeAsync(
        HttpContext context, RiverSentryDbContext db, IOptions<EntraOptions> entra, IConfiguration configuration)
    {
        var externalId = context.User.Identity?.IsAuthenticated == true ? context.User.FindFirst("oid")?.Value : null;
        if (externalId is { Length: > 0 and <= 128 })
        {
            var email = AuthenticationSetup.VerifiedEmail(context.User, entra.Value);
            var name = context.User.FindFirst("name")?.Value;
            if (name?.Length > 200) name = name[..200];
            var firstAdmin = configuration[FirstAdminSetting];
            var isFirstAdmin = email is not null && !string.IsNullOrWhiteSpace(firstAdmin)
                && email.Equals(firstAdmin.Trim(), StringComparison.OrdinalIgnoreCase);

            try
            {
                await ProvisionAsync(context, db, externalId, email, name, isFirstAdmin);
            }
            catch (DbUpdateException)
            {
                // Two first requests at once: the other one made the row.
                db.ChangeTracker.Clear();
                context.Items.Remove(UserIdItem);
                await ProvisionAsync(context, db, externalId, email, name, isFirstAdmin);
            }
        }

        await next(context);
    }

    private static async Task ProvisionAsync(
        HttpContext context, RiverSentryDbContext db, string externalId, string? email, string? name, bool isFirstAdmin)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.ExternalId == externalId, context.RequestAborted);
        var isNew = user is null;
        user ??= new AppUser { Id = Guid.CreateVersion7(), ExternalId = externalId, Email = NoEmail(externalId) };

        // Set before saving, so the audit log names the person as the one who made the change.
        context.Items[UserIdItem] = user.Id;

        if (email is not null && !email.Equals(user.Email, StringComparison.OrdinalIgnoreCase)
            && !await db.Users.AnyAsync(u => u.Email == email && u.Id != user.Id, context.RequestAborted))
            user.Email = email;
        if (name is not null) user.DisplayName = name;

        // The first River Sentry administrator, only while there is none.
        if (isFirstAdmin && !user.IsPlatformAdmin
            && !await db.Users.AnyAsync(u => u.IsPlatformAdmin, context.RequestAborted))
            user.IsPlatformAdmin = true;

        if (isNew) db.Users.Add(user);
        if (user.LastLoginAt is not { } last || DateTime.UtcNow - last > TimeSpan.FromHours(1))
            user.LastLoginAt = DateTime.UtcNow;

        db.ChangeTracker.DetectChanges();
        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(context.RequestAborted);
    }

    /// <summary>The column is required and unique; this stands for "no verified email".</summary>
    private static string NoEmail(string externalId) => $"{externalId}@no-email.invalid";

    public static string? RealEmail(string email) => email.EndsWith(".invalid", StringComparison.Ordinal) ? null : email;
}
