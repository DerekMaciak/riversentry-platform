using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Help;

/// <summary>
/// Who is asking, as the role names used in a topic's front matter. Worked out on the server from what the
/// platform knows about the signed-in person; never from anything the browser or a model sends.
/// </summary>
public sealed class HelpAudience
{
    public const string Everyone = "everyone";
    public const string SignedIn = "signed-in";
    /// <summary>Holds any role on a family or area.</summary>
    public const string Member = "member";
    /// <summary>Holds a role on an area.</summary>
    public const string AreaMember = "area-member";
    /// <summary>Administrator or owner of a family or area.</summary>
    public const string Manager = "manager";
    public const string Technician = "technician";
    public const string Admin = "admin";

    public static readonly IReadOnlyList<string> AllRoles =
        [Everyone, SignedIn, Member, AreaMember, Manager, Technician, Admin];

    private readonly HashSet<string> _roles;

    private HelpAudience(IEnumerable<string> roles) => _roles = [.. roles];

    /// <summary>Nobody signed in, and the answer to any doubt.</summary>
    public static HelpAudience Public { get; } = new([Everyone]);

    /// <summary>Signed in, but their access could not be read: only what every signed-in person may see.</summary>
    public static HelpAudience AnySignedIn { get; } = new([Everyone, SignedIn]);

    public static HelpAudience From(MeDto? me) => me is null ? Public : Of(
        me.IsPlatformAdmin, me.IsPlatformTechnician,
        me.Grants.Select(g => (g.Role, OnArea: g.AreaId is not null)));

    public static HelpAudience Of(
        bool isAdmin, bool isTechnician, IEnumerable<(AccessRole Role, bool OnArea)> grants)
    {
        // River Sentry administrators see every screen, so every topic.
        if (isAdmin) return new(AllRoles);

        var held = grants.ToList();
        var roles = new List<string> { Everyone, SignedIn };
        if (held.Count > 0) roles.Add(Member);
        if (held.Any(g => g.OnArea)) roles.Add(AreaMember);
        if (held.Any(g => g.Role >= AccessRole.Administrator)) roles.Add(Manager);
        if (isTechnician) roles.Add(Technician);
        return new(roles);
    }

    public bool MaySee(HelpTopic topic) => topic.Roles.Any(_roles.Contains);
}
