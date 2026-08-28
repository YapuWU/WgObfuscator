using System.Text.Json;
using Microsoft.Maui.Storage;
using WgObfuscator.Core;

namespace WgObfuscator.App.Services;

/// <summary>
/// Loads/saves the set of named <see cref="ProxyProfile"/>s to platform key-value storage
/// (MAUI Preferences). The whole list is persisted as a single JSON blob, plus the id of the
/// currently selected profile. On first run it migrates the old single-config layout (flat
/// <c>proxy.*</c> keys) into one profile so existing users keep their settings.
/// </summary>
public sealed class ProxySettingsStore
{
    // New layout.
    private const string K_Profiles = "proxy.profiles";
    private const string K_Selected = "proxy.selectedId";

    // Legacy single-config keys (read once for migration).
    private const string K_Mode = "proxy.mode";
    private const string K_ListenAddr = "proxy.listenAddress";
    private const string K_ListenPort = "proxy.listenPort";
    private const string K_RemoteAddr = "proxy.remoteAddress";
    private const string K_RemotePort = "proxy.remotePort";
    private const string K_Transform = "proxy.transform";
    private const string K_Key = "proxy.key";
    private const string K_Padding = "proxy.maxPadding";
    private const string K_Idle = "proxy.idleTimeout";

    /// <summary>
    /// Returns the saved profiles. Never empty: if nothing is stored yet, a single default
    /// profile is created (migrating any legacy single-config values), persisted, and returned.
    /// </summary>
    public List<ProxyProfile> LoadProfiles()
    {
        var json = Preferences.Get(K_Profiles, "");
        if (!string.IsNullOrEmpty(json))
        {
            try
            {
                var list = JsonSerializer.Deserialize(json, ProfileJsonContext.Default.ProfileList);
                if (list is { Count: > 0 })
                {
                    foreach (var p in list)
                        p.Options ??= new ProxyOptions();
                    return list;
                }
            }
            catch
            {
                // Corrupt/incompatible blob — fall through and rebuild from defaults/legacy.
            }
        }

        var profiles = new List<ProxyProfile> { MigrateLegacyOrDefault() };
        SaveProfiles(profiles);
        return profiles;
    }

    public void SaveProfiles(List<ProxyProfile> profiles)
    {
        var json = JsonSerializer.Serialize(profiles, ProfileJsonContext.Default.ProfileList);
        Preferences.Set(K_Profiles, json);
    }

    /// <summary>Id of the profile the user last selected, or <c>null</c> if unset.</summary>
    public string? SelectedProfileId
    {
        get
        {
            var s = Preferences.Get(K_Selected, "");
            return string.IsNullOrEmpty(s) ? null : s;
        }
        set => Preferences.Set(K_Selected, value ?? "");
    }

    /// <summary>
    /// Builds the first profile from the legacy flat keys if any were written by an older
    /// version; otherwise returns a profile with the standard defaults.
    /// </summary>
    private static ProxyProfile MigrateLegacyOrDefault()
    {
        var options = new ProxyOptions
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

        return new ProxyProfile { Name = "Default", Options = options };
    }
}
