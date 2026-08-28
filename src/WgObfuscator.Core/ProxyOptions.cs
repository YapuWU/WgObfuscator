using System.Net;
using System.Net.Sockets;
using System.Text.Json.Serialization;

namespace WgObfuscator.Core;

/// <summary>
/// Whether this instance runs next to the WireGuard client (A) or the WireGuard server (B).
/// </summary>
public enum ProxyMode
{
    /// <summary>Runs on node A (Service1). Local WireGuard -> obfuscate -> remote Server proxy.</summary>
    Client,

    /// <summary>Runs on node B (Service2). Remote clients -> de-obfuscate -> local WireGuard. Multi-client.</summary>
    Server
}

/// <summary>
/// All runtime configuration for a single proxy instance. Bound from appsettings.json / env / CLI.
/// </summary>
public sealed class ProxyOptions
{
    public ProxyMode Mode { get; set; } = ProxyMode.Client;

    /// <summary>
    /// Local UDP endpoint this instance binds and listens on.
    ///  - Client mode: the address the local WireGuard sends to (usually 127.0.0.1).
    ///  - Server mode: the public bind address (usually 0.0.0.0 or ::).
    /// </summary>
    public string ListenAddress { get; set; } = "127.0.0.1";

    public int ListenPort { get; set; } = 51820;

    /// <summary>
    /// Where decoded/encoded packets are forwarded.
    ///  - Client mode: the remote Server proxy (Service2) public host:port.
    ///  - Server mode: the local WireGuard server (usually 127.0.0.1:&lt;wg-port&gt;).
    /// </summary>
    public string RemoteAddress { get; set; } = "127.0.0.1";

    public int RemotePort { get; set; } = 51820;

    /// <summary>"xor" (default, keyed stream obfuscation) or "none" (plain relay, for debugging).</summary>
    public string Transform { get; set; } = "xor";

    /// <summary>Pre-shared secret. Must be identical on both ends. Required for the "xor" transform.</summary>
    public string PreSharedKey { get; set; } = "";

    /// <summary>Upper bound (bytes) of random padding added per packet to defeat size-based DPI. 0 = disabled.</summary>
    public int MaxPadding { get; set; } = 0;

    /// <summary>Server mode: drop a client session after this many seconds of inactivity.</summary>
    public int IdleTimeoutSeconds { get; set; } = 120;

    /// <summary>Server mode: how often the idle-session sweeper runs.</summary>
    public int SessionSweepSeconds { get; set; } = 15;

    /// <summary>OS socket receive/send buffer size in bytes.</summary>
    public int SocketBufferSize { get; set; } = 1 << 20; // 1 MiB

    /// <summary>Maximum size of a single (decoded) datagram we handle.</summary>
    public int MaxDatagramSize { get; set; } = 4096;

    [JsonIgnore]
    public IPEndPoint ListenEndPoint => new(ResolveAddress(ListenAddress), ListenPort);

    [JsonIgnore]
    public IPEndPoint RemoteEndPoint => new(ResolveAddress(RemoteAddress), RemotePort);

    public void Validate()
    {
        if (ListenPort is <= 0 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(ListenPort), ListenPort, "ListenPort must be 1..65535.");
        if (RemotePort is <= 0 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(RemotePort), RemotePort, "RemotePort must be 1..65535.");
        if (string.IsNullOrWhiteSpace(RemoteAddress))
            throw new InvalidOperationException("RemoteAddress must be set.");

        var t = (Transform ?? "").Trim().ToLowerInvariant();
        if (t is "xor" or "xorstream" && string.IsNullOrEmpty(PreSharedKey))
            throw new InvalidOperationException("PreSharedKey is required when Transform is 'xor'.");

        if (MaxDatagramSize < 1500) MaxDatagramSize = 1500;
        if (IdleTimeoutSeconds < 5) IdleTimeoutSeconds = 5;
        if (SessionSweepSeconds < 1) SessionSweepSeconds = 1;
        if (MaxPadding < 0) MaxPadding = 0;
    }

    private static IPAddress ResolveAddress(string address)
    {
        if (IPAddress.TryParse(address, out var ip))
            return ip;

        var entries = Dns.GetHostAddresses(address);
        foreach (var e in entries)
            if (e.AddressFamily == AddressFamily.InterNetwork)
                return e;
        if (entries.Length > 0)
            return entries[0];

        throw new ArgumentException($"Cannot resolve host '{address}'.");
    }
}
