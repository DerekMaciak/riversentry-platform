using RiverSentry.Application.Interfaces;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Api.Security;

/// <summary>
/// The caller of the current request, for the audit log: a signed-in user by our own id. Outside a request it is the program itself.
/// </summary>
public sealed class HttpCurrentActor(IHttpContextAccessor http) : ICurrentActor
{
    /// <summary>Set once a tower's key has been checked.</summary>
    public const string TowerItem = "RiverSentry.Tower";

    /// <summary>Set for work that outlasts the request that asked for it: still that person's doing.</summary>
    public Actor? ActingFor { get; set; }

    public Actor Current
    {
        get
        {
            if (ActingFor is { } asked) return asked;

            var context = http.HttpContext;
            if (context is null) return new Actor(ActorType.System, null, "system");

            // The path only: query strings can carry values that must not be logged.
            var source = $"{context.Request.Method} {context.Request.Path}";
            if (source.Length > 280) source = source[..280];
            // A label the assistant service puts on what it does for a person. It gives nothing: the request is
            // still that person's, with their token and their permissions.
            if (context.Request.Headers["X-RiverSentry-Via"] == "assistant") source += " via assistant";

            if (SignedInUserMiddleware.UserIdOf(context) is { } user)
                return new Actor(ActorType.User, user.ToString(), source);

            if (context.Items[TowerItem] is Guid tower)
                return new Actor(ActorType.Tower, tower.ToString(), source);

            if (context.Items[Licensing.ApiKeyMiddleware.CallerItem] is Licensing.LicensedCaller client)
                return new Actor(ActorType.Client, client.ClientId.ToString(), source);

            var type = context.Items.ContainsKey(RequireMaintenanceKeyAttribute.PassedItem)
                ? ActorType.MaintenanceKey
                : ActorType.Anonymous;
            return new Actor(type, null, source);
        }
    }
}
