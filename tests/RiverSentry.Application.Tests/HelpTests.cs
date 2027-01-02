using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using RiverSentry.Domain.Enums;
using RiverSentry.Help;
using Xunit;

namespace RiverSentry.Application.Tests;

public class HelpTests
{
    private static readonly HelpService Help = new();

    // Every @page of the website. A new page without help fails here.
    private static readonly List<string> Routes = new[]
        {
            typeof(RiverSentry.Web.Services.Session).Assembly,
            typeof(RiverSentry.UI.Shared.Components.Icon).Assembly,
            typeof(RiverSentry.UI.Admin.AdminUi).Assembly
        }
        .SelectMany(a => a.GetTypes())
        .SelectMany(t => t.GetCustomAttributes<RouteAttribute>())
        .Select(r => Regex.Replace(r.Template, @"\{(\w+)[^}]*\}", "{id}"))
        .Distinct().ToList();

    private static readonly HelpAudience Nobody = HelpAudience.Public;
    private static readonly HelpAudience Plain = Of();
    private static readonly HelpAudience Viewer = Of(grants: (AccessRole.Viewer, false));
    private static readonly HelpAudience AreaViewer = Of(grants: (AccessRole.Viewer, true));
    private static readonly HelpAudience Owner = Of(grants: (AccessRole.Owner, false));
    private static readonly HelpAudience Technician = Of(technician: true);
    private static readonly HelpAudience Admin = Of(admin: true);

    private static HelpAudience Of(
        bool admin = false, bool technician = false, params (AccessRole, bool)[] grants) =>
        HelpAudience.Of(admin, technician, grants);

    private static readonly string[] Open =
    [
        "overview", "monitor", "towers", "tower", "map", "alarms", "locations", "maintenance", "account", "more",
        "help", "assistant", "page-problem", "alarm-meanings", "why-unknown", "disabled-disarmed",
        "notifications-limits", "signing-in"
    ];

    private static readonly string[] SignedIn =
        ["roles", "events", "following", "notifications", "triggers", "trigger-towers", "report"];

    public static TheoryData<string, string[]> WhoSees => new()
    {
        { "nobody", [] },
        { "plain", SignedIn },
        { "viewer", [.. SignedIn, "families", "family"] },
        { "area viewer", [.. SignedIn, "families", "family", "areas", "area"] },
        { "owner", [.. SignedIn, "families", "family", "follow-list", "users", "edit-tower", "remote-records"] },
        { "technician", [.. SignedIn, "family", "follow-list", "river-map", "tower-keys", "tower-key"] }
    };

    [Theory]
    [MemberData(nameof(WhoSees))]
    public void Each_kind_of_person_sees_exactly_their_topics(string who, string[] beyondOpen)
    {
        var audience = who switch
        {
            "nobody" => Nobody, "plain" => Plain, "viewer" => Viewer, "area viewer" => AreaViewer,
            "owner" => Owner, _ => Technician
        };
        var expected = Open.Concat(beyondOpen).Order().ToList();
        Assert.Equal(expected, Help.All(audience).Select(t => t.Id).Order());
    }

    [Fact]
    public void No_way_of_reading_returns_a_topic_the_person_may_not_see()
    {
        foreach (var audience in new[] { Nobody, Plain, Viewer, AreaViewer, Owner, Technician })
        {
            var allowed = Help.All(audience).Select(t => t.Id).ToHashSet();
            foreach (var topic in Help.All(Admin))
            {
                Assert.Equal(allowed.Contains(topic.Id), Help.Get(topic.Id, audience) is not null);
                Assert.All(Help.Search(topic.Title, audience, anyWord: true), t => Assert.Contains(t.Id, allowed));
            }
            foreach (var route in Routes)
                Assert.All(Help.ForRoute(route.Replace("{id}", "x1"), audience), t => Assert.Contains(t.Id, allowed));
        }
    }

    [Fact]
    public void Every_page_has_help_and_no_topic_names_a_page_that_is_gone()
    {
        var pageRoutes = Help.All(Admin).Where(t => t.IsPage).SelectMany(t => t.Routes).ToList();
        Assert.Empty(Routes.Except(pageRoutes, StringComparer.OrdinalIgnoreCase));
        Assert.Empty(Help.All(Admin).SelectMany(t => t.Routes).Except(Routes, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_fixed_address_is_not_taken_for_an_id()
    {
        Assert.Equal("register-tower", Help.ForRoute("/towers/register", Admin)[0].Id);
        Assert.Equal("tower", Help.ForRoute("/device/abc?shell=mobile", Nobody)[0].Id);
    }

    [Fact]
    public void Search_finds_the_words_and_a_whole_question()
    {
        Assert.Equal("why-unknown", Help.Search("unknown", Nobody)[0].Id);
        Assert.Contains(Help.Search("why does my tower say unknown?", Nobody, anyWord: true), t => t.Id == "why-unknown");
        Assert.Empty(Help.Search("zzzz", Admin));
    }

    [Fact]
    public void Text_is_plain_and_no_topic_promises_safety()
    {
        foreach (var topic in Help.All(Admin))
        {
            Assert.DoesNotContain("**", topic.Text);
            Assert.False(Regex.IsMatch(topic.Text, @"you are safe|will keep you safe|guarantee", RegexOptions.IgnoreCase), topic.Id);
        }
    }
}
