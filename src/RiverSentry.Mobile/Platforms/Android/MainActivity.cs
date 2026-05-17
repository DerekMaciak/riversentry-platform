using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Media;
using Android.OS;

namespace RiverSentry.Mobile;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    private const string HighWaterAlertChannelId = "high_water_alerts";
    private const string FloodDangerAlertChannelId = "flood_danger_alerts";
    private const string TestAlertChannelId = "test_alerts";

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        CreateNotificationChannels();
    }

    private void CreateNotificationChannels()
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
#pragma warning disable CA1416 // Validate platform compatibility - guarded by API level check above
            var notificationManager = GetSystemService(NotificationService) as NotificationManager;
            notificationManager?.DeleteNotificationChannel("flood_alerts");
            notificationManager?.DeleteNotificationChannel("flood_alerts_silent");
            notificationManager?.DeleteNotificationChannel(HighWaterAlertChannelId);
            notificationManager?.DeleteNotificationChannel(FloodDangerAlertChannelId);
            notificationManager?.DeleteNotificationChannel(TestAlertChannelId);

            notificationManager?.CreateNotificationChannel(CreateChannel(
                HighWaterAlertChannelId,
                "High Water Alerts",
                "High water alert test notifications",
                "high_water_alarm"));

            notificationManager?.CreateNotificationChannel(CreateChannel(
                FloodDangerAlertChannelId,
                "Flood Danger Alerts",
                "Flood danger alert test notifications",
                "flood_warning"));

            notificationManager?.CreateNotificationChannel(CreateChannel(
                TestAlertChannelId,
                "Test Alerts",
                "General River Sentry test notifications",
                soundName: null));
#pragma warning restore CA1416
        }
    }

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
            var soundUri = Android.Net.Uri.Parse($"{ContentResolver.SchemeAndroidResource}://{PackageName}/raw/{soundName}");
            var audioAttributes = new AudioAttributes.Builder()
                .SetUsage(AudioUsageKind.Notification)
                .SetContentType(AudioContentType.Sonification)
                .Build();

            channel.SetSound(soundUri, audioAttributes);
        }

        channel.EnableVibration(true);
        channel.EnableLights(true);
        channel.LightColor = unchecked((int)0xFFFF0000); // Red
        channel.SetBypassDnd(true); // Bypass Do Not Disturb

        return channel;
    }
}
