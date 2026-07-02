using Microsoft.Extensions.Logging;
using WgObfuscator.Core.Transforms;

namespace WgObfuscator.Core;

/// <summary>Entry point for embedding the proxy: picks the right forwarder and runs it until cancelled.</summary>
public sealed class UdpProxy
{
    private readonly ProxyOptions _options;
    private readonly ILogger _logger;

    public UdpProxy(ProxyOptions options, ILogger logger)
    {
        _options = options;
        _logger = logger;
    }

    public Task RunAsync(CancellationToken cancellationToken)
    {
        _options.Validate();
        var transform = TransformFactory.Create(_options);

        IForwarder forwarder = _options.Mode == ProxyMode.Server
            ? new ServerForwarder(_options, transform, _logger)
            : new ClientForwarder(_options, transform, _logger);

        return forwarder.RunAsync(cancellationToken);
    }
}
