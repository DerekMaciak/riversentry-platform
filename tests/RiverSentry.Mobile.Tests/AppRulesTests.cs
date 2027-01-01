using System.Net;
using RiverSentry.Domain.Enums;
using RiverSentry.Mobile.Core;

namespace RiverSentry.Mobile.Tests;

public class AppRulesTests
{
    private const string Web = "https://riversentry-web-dev.azurewebsites.net";
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("alerts", Web + "/alerts?shell=mobile&appv=2")]
    [InlineData("/", Web + "/?shell=mobile&appv=2")]
    [InlineData("towers?state=alarm", Web + "/towers?state=alarm&shell=mobile&appv=2")]
    [InlineData("account?shell=mobile&appv=2", Web + "/account?shell=mobile&appv=2")]
    [InlineData("device/1#health", Web + "/device/1?shell=mobile&appv=2#health")]
    public void Pages_say_they_are_in_the_platform_app(string path, string expected) =>
        Assert.Equal(expected, AppPages.Url(Web, path));

    [Theory]
    [InlineData("app://close", NavigationKind.Bridge)]
    [InlineData("app://signin", NavigationKind.Bridge)]
    [InlineData(Web + "/towers?shell=mobile", NavigationKind.Load)]
    [InlineData(Web + "/towers/6f9619ff-8b86-d011-b42d-00c04fc964ff/edit", NavigationKind.Load)]
    [InlineData(Web + "/auth/sign-in?returnUrl=%2F", NavigationKind.SignIn)]
    [InlineData(Web + "/auth/reset", NavigationKind.SignIn)]
    [InlineData("https://tenant.ciamlogin.com/x/oauth2/v2.0/authorize", NavigationKind.SignIn)]
    [InlineData("https://login.microsoftonline.com/x", NavigationKind.SignIn)]
    [InlineData("https://ciamlogin.com.example.org/", NavigationKind.Outside)]
    [InlineData("https://www.openstreetmap.org/copyright", NavigationKind.Outside)]
    [InlineData("http://riversentry-web-dev.azurewebsites.net/", NavigationKind.Outside)]
    [InlineData("tel:5550100", NavigationKind.Outside)]
    public void Addresses_are_sorted(string url, NavigationKind kind) =>
        Assert.Equal(kind, Navigating.Decide(url, Web).Kind);

    [Fact]
    public void A_tower_page_opens_its_own_window_except_inside_one()
    {
        var id = Guid.NewGuid();
        var url = $"{Web}/device/{id}?shell=mobile&appv=2";

        Assert.Equal(new Navigation(NavigationKind.Tower, id), Navigating.Decide(url, Web));
        Assert.Equal(NavigationKind.Load, Navigating.Decide(url, Web, towersOpenTheirOwnWindow: false).Kind);
    }

    [Fact]
    public void Bridge_calls_are_read_as_the_website_writes_them()
    {
        var call = BridgeCall.Parse("app://tab/map?family=Camp%20A%26B&deviceId=1")!;
        Assert.Equal(("tab", "map"), (call.Action, call.Argument));
        Assert.Equal("Camp A&B", call.Query["family"]);

        Assert.Equal("Test Device", BridgeCall.Parse("app://notification/upstream?device=Test%20Device")!.Query["device"]);
        Assert.Null(BridgeCall.Parse("https://example.org/"));
    }

    [Theory]
    [InlineData("map", AppTab.Map)]
    [InlineData("devices", AppTab.Towers)]
    [InlineData("alarms", AppTab.Alarms)]
    [InlineData("more", AppTab.More)]
    [InlineData("home", AppTab.More)]
    public void Tab_names_keep_their_meaning(string name, AppTab tab) => Assert.Equal(tab, AppTabs.For(name));

    [Fact]
    public void Nothing_is_armed_before_a_read_or_after_reads_stop()
    {
        var feed = new TowerFeed();
        Assert.Equal(DeviceState.Unknown, feed.Shown(DeviceState.Armed, Now, Now));

        feed.Succeeded(Now);
        Assert.Equal(DeviceState.Armed, feed.Shown(DeviceState.Armed, Now.AddMinutes(-1), Now));

        var later = Now + TowerFeed.CurrentFor + TimeSpan.FromSeconds(1);
        feed.Failed();
        Assert.Equal(DeviceState.Unknown, feed.Shown(DeviceState.Armed, later, later));
    }

    [Theory]
    [InlineData(DeviceState.AlarmWater)]
    [InlineData(DeviceState.AlarmDrill)]
    public void An_alarm_stays_however_old(DeviceState state) =>
        Assert.Equal(state, new TowerFeed().Shown(state, Now.AddDays(-3), Now));

    [Theory]
    [InlineData(null)]
    [InlineData(-31)]
    public void A_tower_not_heard_from_is_unknown(int? minutes)
    {
        var feed = new TowerFeed();
        feed.Succeeded(Now);
        Assert.Equal(DeviceState.Unknown,
            feed.Shown(DeviceState.Armed, minutes is { } m ? Now.AddMinutes(m) : null, Now));
    }

    [Fact]
    public void A_tower_with_no_software_shows_what_the_server_says_while_it_is_read()
    {
        var feed = new TowerFeed();
        Assert.Equal(DeviceState.Unknown, feed.Shown(DeviceState.Armed, null, Now, reports: false));

        feed.Succeeded(Now);
        Assert.Equal(DeviceState.Armed, feed.Shown(DeviceState.Armed, null, Now, reports: false));
        Assert.Equal(DeviceState.Offline, feed.Shown(DeviceState.Offline, null, Now, reports: false));

        var later = Now + TowerFeed.CurrentFor + TimeSpan.FromSeconds(1);
        Assert.Equal(DeviceState.Unknown, feed.Shown(DeviceState.Armed, null, later, reports: false));
    }

    // The page is in the app head, which these tests cannot load, so its source is read.
    [Fact]
    public void The_warning_can_be_acknowledged_again_after_the_app_is_reopened()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "docs", "platform-app.md"))) root = root.Parent!;
        var page = File.ReadAllText(Path.Combine(
            root.FullName, "src", "RiverSentry.Mobile", "Pages", "StartupWarningPage.xaml.cs"));

        Assert.Contains("override void OnAppearing()", page);
        Assert.Contains("AcknowledgeButton.IsEnabled = true;", page);
    }

    [Fact]
    public void The_map_line_says_what_is_and_is_not_known()
    {
        static string Time(DateTime t) => t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var feed = new TowerFeed();

        Assert.Contains("not known yet", feed.Describe(Now, TimeSpan.Zero, true, Time).Text);
        Assert.Contains("few minutes", feed.Describe(Now, TimeSpan.FromMinutes(1), true, Time).Text);
        Assert.Contains("No internet", feed.Describe(Now, TimeSpan.Zero, false, Time).Text);

        feed.Failed();
        var failed = feed.Describe(Now, TimeSpan.Zero, true, Time);
        Assert.True(failed.Failing);
        Assert.Contains("does not mean there are no alarms", failed.Text);

        feed.Succeeded(Now);
        Assert.Equal(new FeedLine("Updated 12:00", false), feed.Describe(Now, TimeSpan.Zero, true, Time));
        Assert.True(feed.Describe(Now, TimeSpan.Zero, false, Time).Failing);
        feed.Failed();
        Assert.StartsWith("Not updating since 12:00", feed.Describe(Now, TimeSpan.Zero, true, Time).Text);
    }

    [Fact]
    public void Waiting_for_a_cold_server_is_explained()
    {
        Assert.Equal("Loading…", ServerWait.Message(true, TimeSpan.FromSeconds(2)));
        Assert.Contains("2 min 5 s", ServerWait.Message(true, TimeSpan.FromSeconds(125)));
        Assert.Contains("No internet", ServerWait.Message(false, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(true, null, true)]
    [InlineData(true, 3, true)]
    [InlineData(true, 30, false)]
    public void A_web_session_is_renewed_before_it_ends(bool signedIn, int? minutes, bool expected)
    {
        var now = new DateTimeOffset(Now);
        Assert.Equal(expected, WebSessionRule.NeedsHandOff(signedIn, minutes is { } m ? now.AddMinutes(m) : null, now));
    }

    private sealed class Fake(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Sent { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Sent = request;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json")
            });
        }
    }

    [Fact]
    public async Task The_token_goes_in_a_header_and_never_in_the_address()
    {
        var fake = new Fake(HttpStatusCode.OK, """{"code":"abc","sessionEnds":"2026-06-01T13:00:00+00:00"}""");

        var code = await HandOffClient.RequestAsync(new HttpClient(fake), Web, "the-token");

        Assert.Equal("abc", code!.Code);
        Assert.Equal(Web + "/auth/app/code", fake.Sent!.RequestUri!.ToString());
        Assert.Equal("the-token", fake.Sent.Headers.Authorization!.Parameter);
        Assert.DoesNotContain("abc", HandOffClient.OpenUrl(Web, "/towers?shell=mobile"));
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        // What Android's handler throws; it is not an HttpRequestException.
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new WebException("Unable to resolve host");
    }

    [Fact]
    public async Task No_network_gives_no_code_and_no_crash() =>
        Assert.Null(await HandOffClient.RequestAsync(new HttpClient(new NoNetwork()), Web, "t"));

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "{}")]
    [InlineData(HttpStatusCode.OK, "{}")]
    [InlineData(HttpStatusCode.OK, "<html>starting</html>")]
    public async Task A_refusal_or_nonsense_gives_no_code(HttpStatusCode status, string body) =>
        Assert.Null(await HandOffClient.RequestAsync(new HttpClient(new Fake(status, body)), Web, "t"));
}
