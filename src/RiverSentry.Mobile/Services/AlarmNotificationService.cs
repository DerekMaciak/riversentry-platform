using Plugin.LocalNotification;
using Plugin.LocalNotification.AndroidOption;

namespace RiverSentry.Mobile.Services;

/// <summary>
/// Service to send test local notifications for flood alerts.
/// In the mobile app, the notification itself provides the selected alert sound
/// while this service manages notification display and vibration behavior.
/// </summary>
public partial class AlarmNotificationService
{
    private const string HighWaterAlertChannelId = "high_water_alerts";
    private const string FloodDangerAlertChannelId = "flood_danger_alerts";
    private const string TestAlertChannelId = "test_alerts";
    private int _notificationId = 100;
    private int? _activeNotificationId;
    private CancellationTokenSource? _alarmCts;
    private bool _isAlarming;

    public bool IsAlarming => _isAlarming;

    partial void StartForegroundAlarmSound(string alarmType);
    partial void StopForegroundAlarmSound();

    public async Task SendAlarmNotificationAsync(string title, string message, string alarmType)
    {
        StopAlarmCore(clearNotification: true);

        if (!await LocalNotificationCenter.Current.AreNotificationsEnabled())
        {
            await LocalNotificationCenter.Current.RequestNotificationPermission();
        }

        var isUrgent = alarmType is "water" or "upstream";
        var notificationId = _notificationId++;
        var notificationSound = GetNotificationSound(alarmType);

        var notification = new NotificationRequest
        {
            NotificationId = notificationId,
            Title = title,
            Description = message,
            CategoryType = NotificationCategoryType.Alarm,
            Android = new AndroidOptions
            {
                ChannelId = GetAlertChannelId(alarmType),
                Priority = AndroidPriority.High,
                VisibilityType = AndroidVisibilityType.Public,
                Ongoing = isUrgent,
                AutoCancel = true,
                VibrationPattern = GetVibrationPattern(alarmType),
            },
            iOS = new Plugin.LocalNotification.iOSOption.iOSOptions
            {
                HideForegroundAlert = false,
                PlayForegroundSound = true,
            }
        };

        if (notificationSound is not null)
        {
            notification.Sound = notificationSound;
        }

        await LocalNotificationCenter.Current.Show(notification);
        _activeNotificationId = notificationId;

        if (isUrgent)
        {
            StartForegroundAlarmSound(alarmType);
            _ = RunAlarmAsync(alarmType);
        }
        else
        {
            VibrateOnce();
        }
    }

    private async Task RunAlarmAsync(string alarmType)
    {
        _alarmCts?.Cancel();
        _alarmCts?.Dispose();
        _alarmCts = new CancellationTokenSource();
        _isAlarming = true;
        var ct = _alarmCts.Token;

        var vibeDuration = alarmType == "water"
            ? TimeSpan.FromMilliseconds(800)
            : TimeSpan.FromMilliseconds(500);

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

        try { Vibration.Default.Cancel(); } catch { }
        StopForegroundAlarmSound();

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

    public async Task SendWaterAlarmAsync(string deviceName)
    {
        await SendAlarmNotificationAsync(
            "⚠️ High Water Alert Test",
            $"{deviceName} triggered a test High Water Alert. Tap the active alert button again to stop.",
            "water");
    }

    public async Task SendUpstreamAlarmAsync(string deviceName)
    {
        await SendAlarmNotificationAsync(
            "🚨 Flood Danger Alert Test",
            $"{deviceName} triggered a test Flood Danger Alert. Tap the active alert button again to stop.",
            "upstream");
    }

    public async Task SendTestAlarmAsync()
    {
        await SendAlarmNotificationAsync(
            "🔔 Alert Test",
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

    private static string GetAlertChannelId(string alarmType)
    {
        return alarmType switch
        {
            "water" => HighWaterAlertChannelId,
            "upstream" => FloodDangerAlertChannelId,
            _ => TestAlertChannelId
        };
    }

    private static string? GetNotificationSound(string alarmType)
    {
        string? soundName = alarmType switch
        {
            "water" => "high_water_alarm",
            "upstream" => "flood_warning",
            _ => null
        };

        if (soundName is null)
        {
            return null;
        }

#if ANDROID
        // Android notification sound is owned by the channel created in MainActivity.
        // Do not also set NotificationRequest.Sound here, or the plugin/device can play
        // the same MP3 through a second notification sound path.
        return null;
#elif IOS
        return $"{soundName}.wav";
#else
        return null;
#endif
    }
}
