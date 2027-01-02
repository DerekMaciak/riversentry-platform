using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using RiverSentry.Diagnostics;

namespace RiverSentry.Api.Security;

/// <summary>
/// Requires the shared report key, before the body is looked at. With no key configured, every request is refused.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RequireReportKeyAttribute : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var key = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>()[ErrorReporting.KeySetting];
        var given = context.HttpContext.Request.Headers[ErrorReporting.KeyHeader].ToString();
        if (!string.IsNullOrWhiteSpace(key)
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(given)))
            return;

        await Refusals.RecordAsync(context.HttpContext, "Diagnostics", null, "No valid report key");
        context.Result = new UnauthorizedResult();
    }
}
