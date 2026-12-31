using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Media;
using Android.OS;
using System.Runtime.Versioning;

namespace RiverSentry.Mobile;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    private const string HighWaterAlertChannelId = "high_water_alerts";
    private const string FloodDangerAlertChannelId = "flood_danger_alerts";
    private const string TestAlertChannelId = "test_alerts";

#if RS_PLATFORM_UI
    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        Microsoft.Identity.Client.AuthenticationContinuationHelper
            .SetAuthenticationContinuationEventArgs(requestCode, resultCode, data);
    }

#endif
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        CreateNotificationChannels();
#if RS_PLATFORM_UI
        OnBackPressedDispatcher.AddCallback(this, new WebBackCallback(this));
        SystemBars.Theme(this, Resources?.Configuration);
#endif
    }

#if RS_PLATFORM_UI
    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        SystemBars.Theme(this, newConfig);
    }
#endif

    private void CreateNotificationChannels()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            return;
        }

        var notificationManager = GetSystemService(NotificationService) as NotificationManager;
        if (notificationManager is null)
        {
            return;
        }

        notificationManager.DeleteNotificationChannel("flood_alerts");
        notificationManager.DeleteNotificationChannel("flood_alerts_silent");
        notificationManager.DeleteNotificationChannel(HighWaterAlertChannelId);
        notificationManager.DeleteNotificationChannel(FloodDangerAlertChannelId);
        notificationManager.DeleteNotificationChannel(TestAlertChannelId);

        notificationManager.CreateNotificationChannel(CreateChannel(
            HighWaterAlertChannelId,
            "High Water Alerts",
            "High water alert test notifications",
            "high_water_alarm"));

        notificationManager.CreateNotificationChannel(CreateChannel(
            FloodDangerAlertChannelId,
            "Flood Danger Alerts",
            "Flood danger alert test notifications",
            "flood_warning"));

        notificationManager.CreateNotificationChannel(CreateChannel(
            TestAlertChannelId,
            "Test Alerts",
            "General River Sentry test notifications",
            soundName: null));
    }

    [SupportedOSPlatform("android26.0")]
    private NotificationChannel CreateChannel(string channelId, string name, string description, string? soundName)
    {
        var channel = new NotificationChannel(
            channelId,
            name,
            NotificationImportance.Max)
        {
            Description = description,
            LockscreenVisibility = NotificationVisibility.Public
        };

        if (soundName is null)
        {
            channel.SetSound(null, null);
        }
        else
        {
            var packageName = PackageName
                ?? throw new InvalidOperationException("Android package name is unavailable.");
            var soundUri = Android.Net.Uri.Parse($"android.resource://{packageName}/raw/{soundName}")
                ?? throw new InvalidOperationException($"Failed to parse notification sound URI for '{soundName}'.");
            var audioAttributes = new AudioAttributes.Builder()
                .SetUsage(AudioUsageKind.Notification)!
                .SetContentType(AudioContentType.Sonification)!
                .Build()
                ?? throw new InvalidOperationException("Failed to build AudioAttributes.");

            channel.SetSound(soundUri, audioAttributes);
        }

        channel.EnableVibration(true);
        channel.EnableLights(true);
        channel.LightColor = unchecked((int)0xFFFF0000); // Red
        channel.SetBypassDnd(true); // Bypass Do Not Disturb

        return channel;
    }
}
