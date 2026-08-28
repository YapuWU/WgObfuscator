#if ANDROID
using Android.Content;
using WgObfuscator.Core;

namespace WgObfuscator.App.Platforms.Android;

/// <summary>Marshals <see cref="ProxyOptions"/> into Intent extras and back.</summary>
internal static class ProxyOptionsSerializer
{
    private const string E_Mode = "mode";
    private const string E_ListenAddr = "listenAddress";
    private const string E_ListenPort = "listenPort";
    private const string E_RemoteAddr = "remoteAddress";
    private const string E_RemotePort = "remotePort";
    private const string E_Transform = "transform";
    private const string E_Key = "key";
    private const string E_Padding = "maxPadding";
    private const string E_Idle = "idleTimeout";
    private const string E_Name = "profileName";

    public static void Write(Intent intent, ProxyOptions o, string? profileName = null)
    {
        intent.PutExtra(E_Name, profileName ?? "");
        intent.PutExtra(E_Mode, o.Mode.ToString());
        intent.PutExtra(E_ListenAddr, o.ListenAddress ?? "");
        intent.PutExtra(E_ListenPort, o.ListenPort);
        intent.PutExtra(E_RemoteAddr, o.RemoteAddress ?? "");
        intent.PutExtra(E_RemotePort, o.RemotePort);
        intent.PutExtra(E_Transform, o.Transform ?? "xor");
        intent.PutExtra(E_Key, o.PreSharedKey ?? "");
        intent.PutExtra(E_Padding, o.MaxPadding);
        intent.PutExtra(E_Idle, o.IdleTimeoutSeconds);
    }

    public static string ReadName(Intent intent) => intent.GetStringExtra(E_Name) ?? "";

    public static ProxyOptions Read(Intent intent)
    {
        return new ProxyOptions
        {
            Mode = Enum.TryParse<ProxyMode>(intent.GetStringExtra(E_Mode), out var m) ? m : ProxyMode.Client,
            ListenAddress = intent.GetStringExtra(E_ListenAddr) ?? "127.0.0.1",
            ListenPort = intent.GetIntExtra(E_ListenPort, 51820),
            RemoteAddress = intent.GetStringExtra(E_RemoteAddr) ?? "",
            RemotePort = intent.GetIntExtra(E_RemotePort, 443),
            Transform = intent.GetStringExtra(E_Transform) ?? "xor",
            PreSharedKey = intent.GetStringExtra(E_Key) ?? "",
            MaxPadding = intent.GetIntExtra(E_Padding, 0),
            IdleTimeoutSeconds = intent.GetIntExtra(E_Idle, 120),
        };
    }
}
#endif
