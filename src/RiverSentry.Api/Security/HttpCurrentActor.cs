using RiverSentry.Application.Interfaces;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Api.Security;

/// <summary>
/// The caller of the current request, for the audit log. Sign-in (phase 2) adds users here.
/// Outside a request it is the program itself.
/// </summary>
public sealed class HttpCurrentActor(IHttpContextAccessor http) : ICurrentActor
{
    public Actor Current
    {
        get
        {
            var context = http.HttpContext;
            if (context is null) return new Actor(ActorType.System, null, "system");

            // The path only: query strings can carry values that must not be logged.
            var source = $"{context.Request.Method} {context.Request.Path}";
            if (source.Length > 300) source = source[..300];

            var type = context.Items.ContainsKey(RequireMaintenanceKeyAttribute.PassedItem)
                ? ActorType.MaintenanceKey
                : ActorType.Anonymous;
            return new Actor(type, null, source);
        }
    }
}
