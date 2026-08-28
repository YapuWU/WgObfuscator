using System.Text.Json.Serialization;
using WgObfuscator.Core;

namespace WgObfuscator.App.Services;

/// <summary>
/// A named, saved configuration. The user can keep several of these and pick which
/// one to start, instead of re-typing the listen/remote/obfuscation settings each time.
/// </summary>
public sealed class ProxyProfile
{
    /// <summary>Stable identifier used to remember the current selection across restarts.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>User-facing label shown in the profile picker.</summary>
    public string Name { get; set; } = "New profile";

    /// <summary>The forwarding/obfuscation settings this profile starts with.</summary>
    public ProxyOptions Options { get; set; } = new();
}

/// <summary>
/// Source-generated (de)serialization metadata for the saved profile list. Using the
/// source generator keeps profile persistence working under the trimming/AOT that
/// Android release builds enable, where reflection-based serialization can be stripped.
/// </summary>
[JsonSourceGenerationOptions(
    WriteIndented = false,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(List<ProxyProfile>), TypeInfoPropertyName = "ProfileList")]
internal partial class ProfileJsonContext : JsonSerializerContext
{
}
