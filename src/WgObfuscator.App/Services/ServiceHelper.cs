namespace WgObfuscator.App.Services;

/// <summary>
/// Bridges MAUI's DI container to places that don't get constructor injection
/// (e.g. an Android <c>Service</c>). Initialized in MauiProgram.
/// </summary>
public static class ServiceHelper
{
    public static IServiceProvider? Services { get; set; }

    public static T? GetService<T>() where T : class
        => Services?.GetService(typeof(T)) as T;
}
