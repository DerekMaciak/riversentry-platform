using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Web.Services;

/// <summary>Who is using this page, and what the API says they may reach. The API still decides every request.</summary>
public sealed class Session(AuthenticationStateProvider authentication, PlatformApi api)
{
    private MeDto? _me;
    private DateTime _meAt;

    public async Task<ClaimsPrincipal> UserAsync() => (await authentication.GetAuthenticationStateAsync()).User;

    public async Task<bool> IsSignedInAsync() => (await UserAsync()).Identity?.IsAuthenticated == true;

    /// <summary>Null when signed out. Read again after half a minute, so a removed grant leaves the screens soon.</summary>
    public async Task<MeDto?> MeAsync(bool refresh = false)
    {
        if (!await IsSignedInAsync()) return null;
        if (!refresh && _me is not null && DateTime.UtcNow - _meAt < TimeSpan.FromSeconds(30)) return _me;

        _me = await api.GetAsync<MeDto>("api/v1/me");
        _meAt = DateTime.UtcNow;
        return _me;
    }

    public static bool ManagesUsers(MeDto? me) =>
        me is not null && (me.IsPlatformAdmin || me.Grants.Any(g => g.Role >= AccessRole.Administrator));

    public static bool SeesFamilies(MeDto? me) => me is not null && (me.IsPlatformAdmin || me.Grants.Count > 0);

    public static bool SeesAreas(MeDto? me) =>
        me is not null && (me.IsPlatformAdmin || me.Grants.Any(g => g.AreaId is not null));
}
