using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace RiverSentry.Api.Security;

/// <summary>
/// Requires the X-Api-Key header to match the "Maintenance:ApiKey" setting.
/// With no key configured, every request is refused.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireMaintenanceKeyAttribute : Attribute, IAsyncAuthorizationFilter
{
    public const string HeaderName = "X-Api-Key";
    public const string SettingName = "Maintenance:ApiKey";
    public const string PassedItem = "RiverSentry.MaintenanceKeyPassed";

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var configured = context.HttpContext.RequestServices
            .GetRequiredService<IConfiguration>()[SettingName];
        var supplied = context.HttpContext.Request.Headers[HeaderName].ToString();

        if (!IsValid(configured, supplied))
        {
            await Refusals.RecordAsync(context.HttpContext, "MaintenanceRecord", null, "No valid maintenance key");
            context.Result = new UnauthorizedResult();
        }
        else
            context.HttpContext.Items[PassedItem] = true;
    }

    public static bool IsValid(string? configured, string? supplied) =>
        !string.IsNullOrWhiteSpace(configured)
        && !string.IsNullOrEmpty(supplied)
        && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(configured),
            Encoding.UTF8.GetBytes(supplied));
}
