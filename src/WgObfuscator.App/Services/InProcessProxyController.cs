#if !ANDROID
using Microsoft.Extensions.Logging.Abstractions;
using WgObfuscator.Core;

namespace WgObfuscator.App.Services;

/// <summary>
/// Runs the proxy inside the app process. Used on desktop heads (Windows/macOS) and as a fallback.
/// On Android we use a foreground Service instead (see AndroidProxyController).
/// </summary>
public sealed class InProcessProxyController : IProxyController
{
    private readonly ProxyState _state;
    private CancellationTokenSource? _cts;
    private Task? _task;

    public InProcessProxyController(ProxyState state) => _state = state;

    public bool IsRunning => _cts is { IsCancellationRequested: false };

    public void Start(ProxyOptions options, string? profileName = null)
    {
        if (IsRunning) return;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        var label = string.IsNullOrWhiteSpace(profileName) ? "" : $"[{profileName}] ";

        _task = Task.Run(async () =>
        {
            try
            {
                _state.Set(true, $"{label}Running ({options.Mode}) {options.ListenAddress}:{options.ListenPort} -> {options.RemoteAddress}:{options.RemotePort}");
                var proxy = new UdpProxy(options, NullLogger.Instance);
                await proxy.RunAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // expected on Stop()
            }
            catch (Exception ex)
            {
                _state.Set(false, "Error: " + ex.Message);
                return;
            }
            _state.Set(false, "Stopped");
        }, ct);
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        _state.Set(false, "Stopped");
    }
}
#endif
