using Plugin.LocalNotification;
using Plugin.LocalNotification.AndroidOption;

namespace RiverSentry.Mobile.Services;

/// <summary>
/// Service to send test local notifications for flood alerts.
/// The selected alert sound is played by the alert page itself; this service shows
/// the native notification and vibration behavior without layering a second sound on top.
/// </summary>
public partial class AlarmNotificationService
{
    private int _notificationId = 100;
    private int? _activeNotificationId;
    private CancellationTokenSource? _alarmCts;
    private bool _isAlarming;

    public bool IsAlarming => _isAlarming;

    public async Task SendAlarmNotificationAsync(string title, string message, string alarmType)
    {
        StopAlarmCore(clearNotification: true);

        if (!await LocalNotificationCenter.Current.AreNotificationsEnabled())
        {
            await LocalNotificationCenter.Current.RequestNotificationPermission();
        }

        var isUrgent = alarmType is "water" or "upstream";
        var notificationId = _notificationId++;

        var notification = new NotificationRequest
        {
            NotificationId = notificationId,
            Title = title,
            Description = message,
            CategoryType = NotificationCategoryType.Alarm,
            Android = new AndroidOptions
            {
                ChannelId = "flood_alerts",
                Priority = AndroidPriority.High,
                VisibilityType = AndroidVisibilityType.Public,
                Ongoing = isUrgent,
                AutoCancel = true,
                VibrationPattern = GetVibrationPattern(alarmType),
            },
            iOS = new Plugin.LocalNotification.iOSOption.iOSOptions
            {
                PlayForegroundSound = true,
            }
        };

        await LocalNotificationCenter.Current.Show(notification);
        _activeNotificationId = notificationId;

        if (isUrgent)
        {
            _ = RunAlarmAsync(alarmType);
        }
        else
        {
            VibrateOnce();
        }
    }

    private async Task RunAlarmAsync(string alarmType)
    {
        StopAlarmCore(clearNotification: false);
        _alarmCts = new CancellationTokenSource();
        _isAlarming = true;
        var ct = _alarmCts.Token;

        var vibeDuration = alarmType == "water"
            ? TimeSpan.FromMilliseconds(800)
            : TimeSpan.FromMilliseconds(500);

        // Native notification keeps vibrating while the alert page plays the selected sound.
        StartAlarmAudio();

        try
        {
            for (var i = 0; i < 15 && !ct.IsCancellationRequested; i++)
            {
                Vibration.Default.Vibrate(vibeDuration);
                await Task.Delay(1000, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (FeatureNotSupportedException) { }
        finally
        {
            StopAlarmAudio();
            _isAlarming = false;
        }
    }

    private static void VibrateOnce()
    {
        try { Vibration.Default.Vibrate(TimeSpan.FromMilliseconds(500)); }
        catch (FeatureNotSupportedException) { }
    }

    public void StopAlarm()
    {
        StopAlarmCore(clearNotification: true);
    }

    private void StopAlarmCore(bool clearNotification)
    {
        _alarmCts?.Cancel();
        _alarmCts?.Dispose();
        _alarmCts = null;
        _isAlarming = false;
        StopAlarmAudio();

        try { Vibration.Default.Cancel(); } catch { }

        if (!clearNotification || _activeNotificationId is not int notificationId)
        {
            return;
        }

        try
        {
            LocalNotificationCenter.Current.Cancel(notificationId);
            LocalNotificationCenter.Current.Clear(notificationId);
        }
        catch
        {
            // Best effort only; stopping alarm state is more important than notification cleanup.
        }

        _activeNotificationId = null;
    }

    // Platform-specific audio hooks — currently no-op so the alert page sound remains the only audio source.
    partial void StartAlarmAudio();
    partial void StopAlarmAudio();

    public async Task SendWaterAlarmAsync(string deviceName)
    {
        await SendAlarmNotificationAsync(
            "⚠️ Test High Water Alert",
            $"{deviceName} triggered a test High Water Alert. Tap the active alert button again to stop.",
            "water");
    }

    public async Task SendUpstreamAlarmAsync(string deviceName)
    {
        await SendAlarmNotificationAsync(
            "🚨 Test Flood Danger Alert",
            $"{deviceName} triggered a test Flood Danger Alert. Tap the active alert button again to stop.",
            "upstream");
    }

    public async Task SendTestAlarmAsync()
    {
        await SendAlarmNotificationAsync(
            "🔔 Test Alert",
            "This is a test alert notification from River Sentry.",
            "test");
    }

    private static long[] GetVibrationPattern(string alarmType)
    {
        return alarmType switch
        {
            "water" => [0, 1000, 200, 1000, 200, 1000, 200, 1000, 200, 1000],
            "upstream" => [0, 800, 200, 800, 200, 800, 200, 800, 200, 800],
            _ => [0, 500, 250, 500]
        };
    }
}
