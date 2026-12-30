using System.Security.Claims;

namespace RiverSentry.Api.Security;

/// <summary>
/// Whether registering, replacing or revoking a tower key needs a second sign-in step. It is read from the
/// token's <c>amr</c> claim, which Entra puts "mfa" in only after that step was completed. The claim is optional:
/// the API's app registration must ask for it (docs/tower-identity.md). Without it everything is refused.
/// </summary>
public sealed class MfaPolicy(bool required)
{
    public const string Setting = "Authentication:RequireMfaForTowerKeys";
    public const string Refusal =
        "This needs a second sign-in step, and your sign-in does not show one. Sign out, sign in again with your "
        + "second step, and retry. If you are not asked for one, ask an administrator to set it up.";

    public bool Required => required;

    public bool Satisfies(ClaimsPrincipal user) =>
        !required || user.FindAll("amr").Any(c => c.Value is "mfa" or "ngcmfa");

    /// <summary>On unless the setting says otherwise, except on a developer's machine and in tests.</summary>
    public static MfaPolicy From(IConfiguration configuration, IHostEnvironment environment) => new(
        configuration.GetValue<bool?>(Setting)
        ?? !(environment.IsDevelopment() || environment.IsEnvironment("Testing")));
}
