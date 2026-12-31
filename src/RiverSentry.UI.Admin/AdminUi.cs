using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace RiverSentry.UI.Admin;

public static class AdminUi
{
    /// <summary>Where the website serves MudBlazor's style sheet, limited to <c>.rs-mud</c>.</summary>
    public const string ScopedMudPath = "_rs-admin/mud.css";

    public static IServiceCollection AddRsAdminUi(this IServiceCollection services) => services.AddMudServices();
}
