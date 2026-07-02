using System.Net.Sockets;

namespace WgObfuscator.Core;

public interface IForwarder
{
    Task RunAsync(CancellationToken cancellationToken);
}

internal static class SocketUtils
{
    // SIO_UDP_CONNRESET (Windows only): stop UDP recv from throwing ConnectionReset
    // when a previous send elicited an ICMP port-unreachable.
    private const int SIO_UDP_CONNRESET = unchecked((int)0x9800000C);

    public static void ConfigureUdp(Socket socket, ProxyOptions options)
    {
        try { socket.ReceiveBufferSize = options.SocketBufferSize; } catch { /* best effort */ }
        try { socket.SendBufferSize = options.SocketBufferSize; } catch { /* best effort */ }

        // Accept both IPv4 and IPv6 when bound to an IPv6 address.
        if (socket.AddressFamily == AddressFamily.InterNetworkV6)
        {
            try { socket.DualMode = true; } catch { /* not supported everywhere */ }
        }

        if (OperatingSystem.IsWindows())
        {
            try { socket.IOControl(SIO_UDP_CONNRESET, [0, 0, 0, 0], null); } catch { /* ignore */ }
        }
    }
}
