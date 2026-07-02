using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using WgObfuscator.Core.Transforms;

namespace WgObfuscator.Core;

/// <summary>
/// Server-side forwarder (Service2), runs next to WireGuard server B. Handles many clients at once.
///
/// A single public listen socket receives obfuscated datagrams from any number of remote clients.
/// For every distinct remote endpoint we create a <see cref="Session"/> that owns its OWN UDP socket
/// towards the local WireGuard server. That dedicated socket gives each client a unique source port,
/// so WireGuard sees every client as a separate peer endpoint (this is exactly what a NAT does) and
/// its replies can be routed back to the correct remote client. Idle sessions are reaped.
///
///   remote client  --(wire)-->  [Listen socket] --decode--> [Session socket] --> local WireGuard (B)
///   remote client  &lt;-(wire)--  [Listen socket] &lt;-encode-- [Session socket] &lt;-- local WireGuard (B)
/// </summary>
public sealed class ServerForwarder : IForwarder
{
    private readonly ProxyOptions _options;
    private readonly IPacketTransform _transform;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<IPEndPoint, Session> _sessions = new();

    private Socket? _listenSocket;

    public ServerForwarder(ProxyOptions options, IPacketTransform transform, ILogger logger)
    {
        _options = options;
        _transform = transform;
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var listenEp = _options.ListenEndPoint;
        _listenSocket = new Socket(listenEp.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
        SocketUtils.ConfigureUdp(_listenSocket, _options);
        _listenSocket.Bind(listenEp);

        _logger.LogInformation("Server listening on {Listen}, forwarding to {Target} (transform={Transform})",
            listenEp, _options.RemoteEndPoint, _options.Transform);

        var sweeper = Task.Run(() => SweepLoopAsync(cancellationToken), CancellationToken.None);

        int cap = _options.MaxDatagramSize + _transform.MaxOverhead;
        var recvBuf = new byte[cap];
        var decBuf = new byte[cap];
        EndPoint any = new IPEndPoint(
            listenEp.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                SocketReceiveFromResult recv;
                try
                {
                    recv = await _listenSocket.ReceiveFromAsync(recvBuf, SocketFlags.None, any, cancellationToken)
                                              .ConfigureAwait(false);
                }
                catch (SocketException ex)
                {
                    _logger.LogDebug(ex, "ReceiveFrom on listen socket failed (ignored)");
                    continue;
                }

                var clientEp = (IPEndPoint)recv.RemoteEndPoint;
                int n = _transform.Decode(recvBuf.AsSpan(0, recv.ReceivedBytes), decBuf);
                if (n < 0)
                {
                    _logger.LogDebug("Dropped undecodable packet from {Client}", clientEp);
                    continue;
                }

                var session = GetOrCreateSession(clientEp, cancellationToken);
                await session.SendToTargetAsync(decBuf.AsMemory(0, n), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is ObjectDisposedException) { }
        finally
        {
            foreach (var s in _sessions.Values) s.Dispose();
            _sessions.Clear();
            _listenSocket.Dispose();
            try { await sweeper.ConfigureAwait(false); } catch { }
        }
    }

    private Session GetOrCreateSession(IPEndPoint clientEp, CancellationToken ct)
    {
        if (_sessions.TryGetValue(clientEp, out var existing))
        {
            existing.Touch();
            return existing;
        }

        // Use an independent copy as the dictionary key.
        var key = new IPEndPoint(clientEp.Address, clientEp.Port);
        var session = new Session(key, _options, _transform, _listenSocket!, _logger);
        if (_sessions.TryAdd(key, session))
        {
            session.Start(ct);
            _logger.LogInformation("New session {Client} -> {Target} (active={Count})",
                key, _options.RemoteEndPoint, _sessions.Count);
            return session;
        }

        session.Dispose();
        return _sessions[key];
    }

    private async Task SweepLoopAsync(CancellationToken ct)
    {
        var idleTicks = TimeSpan.FromSeconds(_options.IdleTimeoutSeconds).Ticks;
        var period = TimeSpan.FromSeconds(_options.SessionSweepSeconds);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(period, ct).ConfigureAwait(false);
                long now = DateTime.UtcNow.Ticks;
                foreach (var kv in _sessions)
                {
                    if (now - kv.Value.LastActivityTicks > idleTicks && _sessions.TryRemove(kv.Key, out var dead))
                    {
                        dead.Dispose();
                        _logger.LogInformation("Session {Client} timed out (active={Count})", kv.Key, _sessions.Count);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Per-client NAT state: owns a dedicated socket to the WireGuard target and a receive pump.</summary>
    private sealed class Session : IDisposable
    {
        private readonly IPEndPoint _clientEp;
        private readonly ProxyOptions _options;
        private readonly IPacketTransform _transform;
        private readonly Socket _listenSocket;   // shared; used to send replies back to the client
        private readonly Socket _targetSocket;   // dedicated; connected to the WireGuard server
        private readonly ILogger _logger;

        private long _lastActivityTicks;
        private CancellationTokenSource? _cts;
        private Task? _pump;

        public Session(IPEndPoint clientEp, ProxyOptions options, IPacketTransform transform,
                       Socket listenSocket, ILogger logger)
        {
            _clientEp = clientEp;
            _options = options;
            _transform = transform;
            _listenSocket = listenSocket;
            _logger = logger;

            var target = options.RemoteEndPoint;
            _targetSocket = new Socket(target.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            SocketUtils.ConfigureUdp(_targetSocket, options);
            _targetSocket.Connect(target);
            Touch();
        }

        public long LastActivityTicks => Interlocked.Read(ref _lastActivityTicks);

        public void Touch() => Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);

        public void Start(CancellationToken parent)
        {
            _cts = CancellationTokenSource.CreateLinkedTokenSource(parent);
            _pump = Task.Run(() => TargetToClientAsync(_cts.Token), CancellationToken.None);
        }

        public async ValueTask SendToTargetAsync(ReadOnlyMemory<byte> payload, CancellationToken ct)
        {
            Touch();
            try
            {
                await _targetSocket.SendAsync(payload, SocketFlags.None, ct).ConfigureAwait(false);
            }
            catch (SocketException ex)
            {
                _logger.LogDebug(ex, "Send to target failed for {Client}", _clientEp);
            }
        }

        private async Task TargetToClientAsync(CancellationToken ct)
        {
            int cap = _options.MaxDatagramSize + _transform.MaxOverhead;
            var recvBuf = new byte[cap];
            var encBuf = new byte[cap];
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    int received;
                    try
                    {
                        received = await _targetSocket.ReceiveAsync(recvBuf, SocketFlags.None, ct).ConfigureAwait(false);
                    }
                    catch (SocketException ex)
                    {
                        _logger.LogDebug(ex, "Receive from target failed for {Client}", _clientEp);
                        continue;
                    }
                    if (received <= 0) continue;

                    Touch();
                    int n = _transform.Encode(recvBuf.AsSpan(0, received), encBuf);
                    try
                    {
                        await _listenSocket.SendToAsync(encBuf.AsMemory(0, n), SocketFlags.None, _clientEp, ct)
                                           .ConfigureAwait(false);
                    }
                    catch (SocketException ex)
                    {
                        _logger.LogDebug(ex, "Send back to client {Client} failed", _clientEp);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is ObjectDisposedException) { }
        }

        public void Dispose()
        {
            try { _cts?.Cancel(); } catch { }
            try { _targetSocket.Dispose(); } catch { }
            _cts?.Dispose();
        }
    }
}
