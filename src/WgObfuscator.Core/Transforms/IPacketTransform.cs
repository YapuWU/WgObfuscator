namespace WgObfuscator.Core.Transforms;

/// <summary>
/// A reversible, symmetric byte transform applied to packets travelling over the "wire"
/// between the two proxy instances. It obfuscates the (already encrypted) WireGuard traffic
/// so that middleboxes cannot fingerprint it. It is NOT a security boundary — WireGuard
/// itself provides confidentiality and authentication.
/// </summary>
public interface IPacketTransform
{
    /// <summary>Maximum number of extra bytes this transform may add to a packet.</summary>
    int MaxOverhead { get; }

    /// <summary>
    /// Encode a plaintext WireGuard packet into wire bytes.
    /// Returns the number of bytes written to <paramref name="output"/>.
    /// </summary>
    int Encode(ReadOnlySpan<byte> input, Span<byte> output);

    /// <summary>
    /// Decode wire bytes back into the original packet.
    /// Returns the number of bytes written, or -1 if the input is invalid/corrupt (packet dropped).
    /// </summary>
    int Decode(ReadOnlySpan<byte> input, Span<byte> output);
}
