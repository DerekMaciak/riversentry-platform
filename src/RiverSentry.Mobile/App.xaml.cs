using Plugin.LocalNotification;
using RiverSentry.Mobile.Pages;
using RiverSentry.Mobile.Services;

namespace RiverSentry.Mobile;

public partial class App : Application
{
    private readonly AppShell _appShell;
    private readonly AlarmNotificationService _alarmService;
    private readonly StartupWarningPage _startupWarningPage;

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
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        return new Window(_startupWarningPage) { Title = "River Sentry" };
    }
}
