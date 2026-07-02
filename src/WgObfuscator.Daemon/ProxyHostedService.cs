using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WgObfuscator.Core;

namespace WgObfuscator.Daemon;

public sealed class ProxyHostedService : BackgroundService
{
    private readonly ProxyOptions _options;
    private readonly ILogger<ProxyHostedService> _logger;

    public ProxyHostedService(IOptions<ProxyOptions> options, ILogger<ProxyHostedService> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var proxy = new UdpProxy(_options, _logger);
        try
        {
            await proxy.RunAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // graceful shutdown
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Proxy terminated with an unhandled error");
            throw;
        }
    }
}
