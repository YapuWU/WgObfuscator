using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace WgObfuscator.Core.Transforms;

/// <summary>
/// Keyed stream-cipher obfuscation.
///
/// Wire format:  [ nonce (8 bytes, random per packet) ][ ciphertext ]
/// where ciphertext = keystream XOR ( padLen(1) || pad(padLen) || payload ).
///
/// The keystream is generated in counter mode:
///     block_i = HMAC-SHA256( key , nonce || counter_i_LE32 )
///     key     = SHA-256( preSharedKey )
///
/// Because the nonce is random per packet, identical WireGuard packets produce completely
/// different wire bytes, defeating signature/pattern based DPI. This is obfuscation, not the
/// security layer — WireGuard already encrypts and authenticates the inner traffic.
/// </summary>
public sealed class XorStreamTransform : IPacketTransform
{
    private const int NonceSize = 8;
    private const int BlockSize = 32; // HMAC-SHA256 output size

    private readonly byte[] _key;      // 32 bytes
    private readonly int _maxPadding;

    [ThreadStatic] private static Random? _padRng;

    public XorStreamTransform(string preSharedKey, int maxPadding = 0)
    {
        if (string.IsNullOrEmpty(preSharedKey))
            throw new ArgumentException("A pre-shared key is required.", nameof(preSharedKey));

        _key = SHA256.HashData(Encoding.UTF8.GetBytes(preSharedKey));
        _maxPadding = Math.Max(0, maxPadding);
    }

    public int MaxOverhead => NonceSize + 1 + _maxPadding;

    public int Encode(ReadOnlySpan<byte> input, Span<byte> output)
    {
        var rng = _padRng ??= new Random();
        int pad = _maxPadding > 0 ? rng.Next(0, _maxPadding + 1) : 0;

        int bodyLen = 1 + pad + input.Length;
        int total = NonceSize + bodyLen;
        if (output.Length < total)
            throw new ArgumentException("Output buffer too small for Encode.", nameof(output));

        // Random per-packet nonce.
        Span<byte> nonce = output.Slice(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);

        // Assemble the plaintext body directly in the output buffer.
        Span<byte> body = output.Slice(NonceSize, bodyLen);
        body[0] = (byte)pad;
        if (pad > 0)
            RandomNumberGenerator.Fill(body.Slice(1, pad));
        input.CopyTo(body.Slice(1 + pad));

        // Encrypt in place.
        ApplyKeystream(nonce, body);
        return total;
    }

    public int Decode(ReadOnlySpan<byte> input, Span<byte> output)
    {
        if (input.Length < NonceSize + 1)
            return -1;

        ReadOnlySpan<byte> nonce = input.Slice(0, NonceSize);
        int bodyLen = input.Length - NonceSize;

        // Copy the ciphertext into a writable scratch buffer, then decrypt in place.
        byte[]? rented = bodyLen > 4096 ? System.Buffers.ArrayPool<byte>.Shared.Rent(bodyLen) : null;
        Span<byte> body = rented is null ? stackalloc byte[bodyLen] : rented.AsSpan(0, bodyLen);
        try
        {
            input.Slice(NonceSize).CopyTo(body);
            ApplyKeystream(nonce, body);

            int pad = body[0];
            int payloadStart = 1 + pad;
            if (payloadStart > bodyLen)
                return -1; // corrupt / wrong key

            int payloadLen = bodyLen - payloadStart;
            if (output.Length < payloadLen)
                return -1;

            body.Slice(payloadStart, payloadLen).CopyTo(output);
            return payloadLen;
        }
        finally
        {
            if (rented is not null)
                System.Buffers.ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private void ApplyKeystream(ReadOnlySpan<byte> nonce, Span<byte> data)
    {
        Span<byte> counterInput = stackalloc byte[NonceSize + 4];
        nonce.CopyTo(counterInput);
        Span<byte> block = stackalloc byte[BlockSize];

        uint counter = 0;
        int offset = 0;
        while (offset < data.Length)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(counterInput.Slice(NonceSize), counter);
            HMACSHA256.HashData(_key, counterInput, block);

            int n = Math.Min(BlockSize, data.Length - offset);
            for (int i = 0; i < n; i++)
                data[offset + i] ^= block[i];

            offset += n;
            counter++;
        }
    }
}
