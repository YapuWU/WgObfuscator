using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using WgObfuscator.Core.Transforms;

namespace WgObfuscator.Core;

/// <summary>
/// Client-side forwarder (Service1), runs next to WireGuard client A.
///
///   local WireGuard  --(plain)-->  [Listen socket]  --encode-->  [Upstream socket]  --(wire)-->  Server proxy
///   local WireGuard  &lt;-(plain)--  [Listen socket]  &lt;-decode--  [Upstream socket]  &lt;-(wire)--  Server proxy
///
/// There is a single local WireGuard peer, so we remember the most recent local sender and
/// deliver decoded replies back to it (last-sender-wins).
/// </summary>
public sealed class ClientForwarder : IForwarder
{
    private readonly ProxyOptions _options;
    private readonly IPacketTransform _transform;
    private readonly ILogger _logger;

    private readonly object _epLock = new();
    private IPEndPoint? _lastLocalEndpoint;

    public ClientForwarder(ProxyOptions options, IPacketTransform transform, ILogger logger)
    {
        _options = options;
        _transform = transform;
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var localEp = _options.ListenEndPoint;
        var upstreamEp = _options.RemoteEndPoint;

        using var localSocket = new Socket(localEp.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
        SocketUtils.ConfigureUdp(localSocket, _options);
        localSocket.Bind(localEp);

        using var upstreamSocket = new Socket(upstreamEp.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
        SocketUtils.ConfigureUdp(upstreamSocket, _options);
        upstreamSocket.Connect(upstreamEp); // "connect" a UDP socket: fixes destination + local port

        _logger.LogInformation("Client listening on {Local}, tunnelling to {Upstream} (transform={Transform})",
            localEp, upstreamEp, _options.Transform);

        var toUpstream = LocalToUpstreamAsync(localSocket, upstreamSocket, cancellationToken);
        var toLocal = UpstreamToLocalAsync(localSocket, upstreamSocket, cancellationToken);
        await Task.WhenAll(toUpstream, toLocal).ConfigureAwait(false);
    }

    private async Task LocalToUpstreamAsync(Socket local, Socket upstream, CancellationToken ct)
    {
        int cap = _options.MaxDatagramSize + _transform.MaxOverhead;
        var recvBuf = new byte[cap];
        var encBuf = new byte[cap];
        EndPoint any = new IPEndPoint(
            local.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0);

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var recv = await local.ReceiveFromAsync(recvBuf, SocketFlags.None, any, ct).ConfigureAwait(false);
                var from = (IPEndPoint)recv.RemoteEndPoint;
                lock (_epLock) _lastLocalEndpoint = from;

                int n = _transform.Encode(recvBuf.AsSpan(0, recv.ReceivedBytes), encBuf);
                try
                {
                    await upstream.SendAsync(encBuf.AsMemory(0, n), SocketFlags.None, ct).ConfigureAwait(false);
                }
                catch (SocketException ex)
                {
                    _logger.LogDebug(ex, "Send to upstream failed");
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is ObjectDisposedException) { }
    }

    private async Task UpstreamToLocalAsync(Socket local, Socket upstream, CancellationToken ct)
    {
        int cap = _options.MaxDatagramSize + _transform.MaxOverhead;
        var recvBuf = new byte[cap];
        var decBuf = new byte[cap];

        try
        {
            while (!ct.IsCancellationRequested)
            {
                int received;
                try
                {
                    received = await upstream.ReceiveAsync(recvBuf, SocketFlags.None, ct).ConfigureAwait(false);
                }
                catch (SocketException ex)
                {
                    _logger.LogDebug(ex, "Receive from upstream failed");
                    continue;
                }
                if (received <= 0) continue;

                int n = _transform.Decode(recvBuf.AsSpan(0, received), decBuf);
                if (n < 0)
                {
                    _logger.LogDebug("Dropped undecodable packet from upstream");
                    continue;
                }

                IPEndPoint? target;
                lock (_epLock) target = _lastLocalEndpoint;
                if (target is null) continue; // no local peer has spoken yet

                try
                {
                    await local.SendToAsync(decBuf.AsMemory(0, n), SocketFlags.None, target, ct).ConfigureAwait(false);
                }
                catch (SocketException ex)
                {
                    _logger.LogDebug(ex, "Send to local WireGuard failed");
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is ObjectDisposedException) { }
    }
}
