using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Extensions.Logging;
using WgObfuscator.App.Services;

namespace WgObfuscator.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        builder.Services.AddMauiBlazorWebView();

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        // Shared singletons
        builder.Services.AddSingleton<ProxyState>();
        builder.Services.AddSingleton<ProxySettingsStore>();

        // Platform-specific controller
#if ANDROID
        builder.Services.AddSingleton<IProxyController, AndroidProxyController>();
#else
        builder.Services.AddSingleton<IProxyController, InProcessProxyController>();
#endif

        var app = builder.Build();

        // Expose the container to non-injected code (Android Service).
        ServiceHelper.Services = app.Services;

        return app;
    }
}
