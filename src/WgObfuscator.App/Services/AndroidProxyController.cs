#if ANDROID
using Android.Content;
using Android.OS;
using WgObfuscator.App.Platforms.Android;
using WgObfuscator.Core;
using Application = Android.App.Application;

namespace WgObfuscator.App.Services;

/// <summary>Android implementation: starts/stops <see cref="ForwarderService"/> as a foreground service.</summary>
public sealed class AndroidProxyController : IProxyController
{
    private readonly ProxyState _state;

    public AndroidProxyController(ProxyState state) => _state = state;

    public bool IsRunning => _state.Running;

    public void Start(ProxyOptions options, string? profileName = null)
    {
        var context = Application.Context;
        var intent = new Intent(context, typeof(ForwarderService));
        intent.SetAction(ForwarderService.ActionStart);
        ProxyOptionsSerializer.Write(intent, options, profileName);

        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            context.StartForegroundService(intent);
        else
            context.StartService(intent);
    }

    public void Stop()
    {
        var context = Application.Context;
        var intent = new Intent(context, typeof(ForwarderService));
        intent.SetAction(ForwarderService.ActionStop);
        context.StartService(intent);
        _state.Set(false, "Stopped");
    }
}
#endif
