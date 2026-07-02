using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace WgObfuscator.Core.Transforms;

/// <summary>
/// "Simple XOR" — a length-preserving, self-inverse obfuscation.
///
/// Idea: pick one or more <b>key positions</b> inside the packet (chosen deterministically from the
/// packet length and the pre-shared key). The bytes AT those positions are left untouched; every OTHER
/// byte is XOR-ed with a value derived from the key-position bytes. Because the key bytes never change,
/// both ends recompute the exact same mask, so applying the operation a second time restores the
/// original packet — <see cref="Encode"/> and <see cref="Decode"/> are literally the same operation.
///
/// The number of key positions scales with the packet length (1..4), so different-sized packets are
/// masked differently. This does NOT change the packet length (MaxOverhead = 0) and adds no per-packet
/// nonce, which makes it cheaper and MTU-neutral than the stream cipher — but also weaker: identical
/// input packets produce identical output. It's a lightweight structural scrambler, not a cipher.
/// (WireGuard already provides the real encryption.)
/// </summary>
public sealed class SimpleXorTransform : IPacketTransform
{
    private const int MaxPositions = 4;

    private readonly uint _posSeed;   // seeds key-position selection
    private readonly byte _keyConst;  // folded into every mask byte

    public SimpleXorTransform(string? preSharedKey)
    {
        // A key is optional here; when absent we fall back to a fixed seed so both ends still agree.
        var material = string.IsNullOrEmpty(preSharedKey) ? "wgobfs-simplexor-default" : preSharedKey;
        var h = SHA256.HashData(Encoding.UTF8.GetBytes(material));
        _posSeed = BinaryPrimitives.ReadUInt32LittleEndian(h);
        _keyConst = h[7];
    }

    public int MaxOverhead => 0; // length preserving

    public int Encode(ReadOnlySpan<byte> input, Span<byte> output)
    {
        input.CopyTo(output);
        Apply(output.Slice(0, input.Length));
        return input.Length;
    }

    public int Decode(ReadOnlySpan<byte> input, Span<byte> output)
    {
        // Self-inverse: decoding is the same operation as encoding.
        input.CopyTo(output);
        Apply(output.Slice(0, input.Length));
        return input.Length;
    }

    private void Apply(Span<byte> data)
    {
        int len = data.Length;
        if (len < 2)
            return; // nothing meaningful to scramble

        Span<int> pos = stackalloc int[MaxPositions];
        int k = ComputePositions(len, pos);

        // Derive the per-position key values from the untouched key bytes.
        Span<byte> keyv = stackalloc byte[MaxPositions];
        for (int i = 0; i < k; i++)
            keyv[i] = (byte)(data[pos[i]] ^ _keyConst);

        // XOR every non-key byte with a key value (rotating through the key positions).
        for (int j = 0; j < len; j++)
        {
            bool isKey = false;
            for (int i = 0; i < k; i++)
            {
                if (pos[i] == j) { isKey = true; break; }
            }
            if (isKey)
                continue;

            data[j] ^= keyv[j % k];
        }
    }

    /// <summary>
    /// Deterministically choose <c>k</c> distinct key positions in [0, len), where k grows with length.
    /// Depends only on <paramref name="len"/> and the key seed, so both ends compute the same set.
    /// </summary>
    private int ComputePositions(int len, Span<int> pos)
    {
        int k = len >= 1024 ? 4 : len >= 256 ? 3 : len >= 16 ? 2 : 1;
        if (k > len) k = len;

        int filled = 0;
        uint x = _posSeed ^ ((uint)len * 2654435761u);

        // Hash-and-probe for distinct positions.
        for (int guard = 0; filled < k && guard < k * 64; guard++)
        {
            x = Mix(x + (uint)filled * 40503u + (uint)guard * 2246822519u);
            int p = (int)(x % (uint)len);

            bool dup = false;
            for (int i = 0; i < filled; i++)
            {
                if (pos[i] == p) { dup = true; break; }
            }
            if (!dup)
                pos[filled++] = p;
        }

        // Fallback (extremely unlikely): fill any remaining slots sequentially.
        for (int p = 0; filled < k && p < len; p++)
        {
            bool dup = false;
            for (int i = 0; i < filled; i++)
            {
                if (pos[i] == p) { dup = true; break; }
            }
            if (!dup)
                pos[filled++] = p;
        }

        return k;
    }

    // A good integer bit-mixer (variant of the murmur/lowbias finalizer).
    private static uint Mix(uint x)
    {
        x ^= x >> 16;
        x *= 0x7feb352du;
        x ^= x >> 15;
        x *= 0x846ca68bu;
        x ^= x >> 16;
        return x;
    }
}
