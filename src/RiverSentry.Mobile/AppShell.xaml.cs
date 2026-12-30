using RiverSentry.Mobile.Pages;

namespace RiverSentry.Mobile;

public partial class AppShell : Shell
{
    public AppShell(MapPage mapPage)
    {
        InitializeComponent();

#if RS_PLATFORM_UI
        BuildPlatformTabs(mapPage);
#else
        // Set the singleton MapPage instance to preserve state
        mapShellContent.Content = mapPage;
#endif

        // Register routes for push navigation
        Routing.RegisterRoute("locations", typeof(LocationsPage));
        Routing.RegisterRoute("about", typeof(AboutPage));
    }
}
