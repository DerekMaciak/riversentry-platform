using RiverSentry.Mobile.Core;
using RiverSentry.Mobile.Pages;
using RiverSentry.Mobile.PlatformUi;

namespace RiverSentry.Mobile;

/// <summary>Map, Towers, Alarms and More (docs/ux/design.md, section 5). All but the map are the website.</summary>
public partial class AppShell
{
    private TabBar _tabs = null!;
    private MapPage _map = null!;
#if WINDOWS
    private WebTabPage? _webMap;
#endif

    private void BuildPlatformTabs(MapPage mapPage)
    {
        _map = mapPage;
        Look.TabBar(this);
#if WINDOWS
        // MAUI has no native map on Windows.
        ContentPage map = _webMap = new WebTabPage("map");
#else
        ContentPage map = mapPage;
#endif
        _tabs = new TabBar();
        // In the order of AppTab.
        _tabs.Items.Add(Tab("Map", "tab_map.png", new ShellContent { Content = map }));
        _tabs.Items.Add(Tab("Towers", "tab_devices.png", Web("towers")));
        _tabs.Items.Add(Tab("Alarms", "tab_alerts.png", Web("alerts")));
        _tabs.Items.Add(Tab("More", "tab_more.png", Web("more")));

        var released = Items[0];
        Items.Add(_tabs);
        CurrentItem = _tabs;
        Items.Remove(released);
    }

    private static ShellContent Web(string path) =>
        new() { ContentTemplate = new DataTemplate(() => new WebTabPage(path)) };

    private static Tab Tab(string title, string icon, ShellContent content)
    {
        var tab = new Tab { Title = title, Icon = icon };
        tab.Items.Add(content);
        return tab;
    }

    public void ShowTab(string name, string? family = null, Guid? deviceId = null)
    {
        var target = AppTabs.For(name);
        _tabs.CurrentItem = _tabs.Items[(int)target];

        if (target != AppTab.Map || string.IsNullOrEmpty(family)) return;
#if WINDOWS
        _webMap?.Load($"map?family={Uri.EscapeDataString(family)}" + (deviceId is null ? "" : $"&deviceId={deviceId}"));
#else
        _map.SelectFamily(family, deviceId);
#endif
    }
}
