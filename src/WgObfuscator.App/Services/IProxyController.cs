using WgObfuscator.Core;

namespace WgObfuscator.App.Services;

/// <summary>
/// Platform-agnostic handle the UI uses to start/stop the proxy.
/// On Android this delegates to a foreground <c>Service</c>; elsewhere it runs in-process.
/// </summary>
public interface IProxyController
{
    bool IsRunning { get; }

    /// <summary>Start forwarding with the given options. No-op if already running.</summary>
    void Start(ProxyOptions options);

    /// <summary>Stop forwarding. No-op if not running.</summary>
    void Stop();
}
