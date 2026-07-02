#if ANDROID
using Android.App;
using Android.Content;
using Android.OS;
using AndroidX.Core.App;
using Microsoft.Extensions.Logging.Abstractions;
using WgObfuscator.App.Services;
using WgObfuscator.Core;

namespace WgObfuscator.App.Platforms.Android;

/// <summary>
/// Long-running foreground service that hosts the UDP proxy so it keeps forwarding
/// while the app is in the background or the screen is off.
/// </summary>
[Service(
    Name = "com.example.wgobfuscator.ForwarderService",
    Exported = false,
    ForegroundServiceType = global::Android.Content.PM.ForegroundService.TypeSpecialUse)]
public sealed class ForwarderService : Service
{
    public const string ActionStart = "com.example.wgobfuscator.action.START";
    public const string ActionStop = "com.example.wgobfuscator.action.STOP";

    private const string ChannelId = "wgobfs_channel";
    private const int NotificationId = 0xB0F5;

    private CancellationTokenSource? _cts;
    private Task? _task;

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        var action = intent?.Action;

        if (action == ActionStop)
        {
            StopForwarding();
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        // Default / ActionStart: bring up the foreground notification then start forwarding.
        CreateChannelIfNeeded();
        StartForegroundCompat();

        if (intent is not null && _cts is null)
        {
            var options = ProxyOptionsSerializer.Read(intent);
            StartForwarding(options);
        }

        // Restart with the last intent if the OS kills us for memory.
        return StartCommandResult.RedeliverIntent;
    }

    private void StartForwarding(ProxyOptions options)
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var state = ServiceHelper.GetService<ProxyState>();

        _task = Task.Run(async () =>
        {
            try
            {
                state?.Set(true, $"Running ({options.Mode})");
                var proxy = new UdpProxy(options, NullLogger.Instance);
                await proxy.RunAsync(ct).ConfigureAwait(false);
            }
            catch (System.OperationCanceledException) { }
            catch (Exception ex)
            {
                state?.Set(false, "Error: " + ex.Message);
            }
            finally
            {
                state?.Set(false, "Stopped");
            }
        }, ct);
    }

    private void StopForwarding()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        _cts = null;
        var state = ServiceHelper.GetService<ProxyState>();
        state?.Set(false, "Stopped");
    }

    public override void OnDestroy()
    {
        StopForwarding();
        base.OnDestroy();
    }

    private void CreateChannelIfNeeded()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O)
            return;

        var manager = (NotificationManager?)GetSystemService(NotificationService);
        if (manager is null) return;

        var channel = new NotificationChannel(ChannelId, "WG Obfuscator", NotificationImportance.Low)
        {
            Description = "Keeps the UDP obfuscation proxy running."
        };
        manager.CreateNotificationChannel(channel);
    }

    private void StartForegroundCompat()
    {
        var tapIntent = new Intent(this, typeof(MainActivity));
        var flags = Build.VERSION.SdkInt >= BuildVersionCodes.S
            ? PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent
            : PendingIntentFlags.UpdateCurrent;
        var pending = PendingIntent.GetActivity(this, 0, tapIntent, flags);

        var notification = new NotificationCompat.Builder(this, ChannelId)
            .SetContentTitle("WG Obfuscator")
            .SetContentText("Forwarding traffic")
            .SetSmallIcon(global::Android.Resource.Drawable.IcDialogInfo)
            .SetOngoing(true)
            .SetContentIntent(pending)
            .SetPriority((int)NotificationPriority.Low)
            .Build();

        if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
        {
            StartForeground(
                NotificationId,
                notification,
                global::Android.Content.PM.ForegroundService.TypeSpecialUse);
        }
        else
        {
            StartForeground(NotificationId, notification);
        }
    }
}
#endif
