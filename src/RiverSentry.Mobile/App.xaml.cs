using Plugin.LocalNotification;
using RiverSentry.Mobile.Pages;
using RiverSentry.Mobile.Services;

namespace RiverSentry.Mobile;

public partial class App : Application
{
    private readonly AppShell _appShell;
    private readonly AlarmNotificationService _alarmService;
    private readonly StartupWarningPage _startupWarningPage;
    private bool _notificationPermissionRequested;

    public App(
        AppShell appShell,
        AlarmNotificationService alarmService,
        StartupWarningPage startupWarningPage)
    {
        InitializeComponent();
        _appShell = appShell;
        _alarmService = alarmService;
        _startupWarningPage = startupWarningPage;
        _startupWarningPage.Acknowledged += OnStartupWarningAcknowledged;

        // Stop alarm when user taps the notification
        LocalNotificationCenter.Current.NotificationActionTapped += OnNotificationActionTapped;
#if RS_PLATFORM_UI
        var dressed = new System.Runtime.CompilerServices.ConditionalWeakTable<Page, object>();
        PageAppearing += (_, page) =>
        {
            if (!dressed.TryAdd(page, page)) return;
            PlatformUi.Look.Theme(page);
            PlatformUi.Accessible.Apply(page);
        };
#endif
    }

    private void OnNotificationActionTapped(Plugin.LocalNotification.EventArgs.NotificationActionEventArgs e)
    {
        _alarmService.StopAlarm();
    }

    private void OnStartupWarningAcknowledged(object? sender, EventArgs e)
    {
        if (Windows.Count > 0)
        {
            Windows[0].Page = _appShell;
        }

        _ = RequestNotificationPermissionAsync();
    }

    private async Task RequestNotificationPermissionAsync()
    {
        if (_notificationPermissionRequested)
        {
            return;
        }

        _notificationPermissionRequested = true;

        try
        {
            if (!await LocalNotificationCenter.Current.AreNotificationsEnabled())
            {
                await LocalNotificationCenter.Current.RequestNotificationPermission();
            }
        }
        catch
        {
            // Best effort only. Sending an alert still checks/request permission again.
        }
    }

#if RS_PLATFORM_UI
    protected override void OnResume()
    {
        base.OnResume();
        PlatformUi.AppSession.Current.Resume();
    }

#endif
    protected override Window CreateWindow(IActivationState? activationState)
    {
#if RS_DEV
        return new Window(_startupWarningPage) { Title = "River Sentry DEV" };
#else
        return new Window(_startupWarningPage) { Title = "River Sentry" };
#endif
    }
}
