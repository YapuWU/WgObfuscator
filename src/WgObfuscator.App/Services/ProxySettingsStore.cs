using Microsoft.Maui.Storage;
using WgObfuscator.Core;

namespace WgObfuscator.App.Services;

/// <summary>Loads/saves <see cref="ProxyOptions"/> to platform key-value storage (MAUI Preferences).</summary>
public sealed class ProxySettingsStore
{
    private const string K_Mode = "proxy.mode";
    private const string K_ListenAddr = "proxy.listenAddress";
    private const string K_ListenPort = "proxy.listenPort";
    private const string K_RemoteAddr = "proxy.remoteAddress";
    private const string K_RemotePort = "proxy.remotePort";
    private const string K_Transform = "proxy.transform";
    private const string K_Key = "proxy.key";
    private const string K_Padding = "proxy.maxPadding";
    private const string K_Idle = "proxy.idleTimeout";

    public ProxyOptions Load()
    {
        var o = new ProxyOptions
        {
            Mode = Enum.TryParse<ProxyMode>(Preferences.Get(K_Mode, ProxyMode.Client.ToString()), out var m) ? m : ProxyMode.Client,
            ListenAddress = Preferences.Get(K_ListenAddr, "127.0.0.1"),
            ListenPort = Preferences.Get(K_ListenPort, 51820),
            RemoteAddress = Preferences.Get(K_RemoteAddr, ""),
            RemotePort = Preferences.Get(K_RemotePort, 443),
            Transform = Preferences.Get(K_Transform, "xor"),
            PreSharedKey = Preferences.Get(K_Key, ""),
            MaxPadding = Preferences.Get(K_Padding, 0),
            IdleTimeoutSeconds = Preferences.Get(K_Idle, 120),
        };
        return o;
    }

    public void Save(ProxyOptions o)
    {
        Preferences.Set(K_Mode, o.Mode.ToString());
        Preferences.Set(K_ListenAddr, o.ListenAddress ?? "");
        Preferences.Set(K_ListenPort, o.ListenPort);
        Preferences.Set(K_RemoteAddr, o.RemoteAddress ?? "");
        Preferences.Set(K_RemotePort, o.RemotePort);
        Preferences.Set(K_Transform, o.Transform ?? "xor");
        Preferences.Set(K_Key, o.PreSharedKey ?? "");
        Preferences.Set(K_Padding, o.MaxPadding);
        Preferences.Set(K_Idle, o.IdleTimeoutSeconds);
    }
}
