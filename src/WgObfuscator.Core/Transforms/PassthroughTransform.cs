namespace WgObfuscator.Core.Transforms;

/// <summary>Plain relay: copies bytes through unchanged. Useful for debugging / measuring raw throughput.</summary>
public sealed class PassthroughTransform : IPacketTransform
{
    public int MaxOverhead => 0;

    public int Encode(ReadOnlySpan<byte> input, Span<byte> output)
    {
        input.CopyTo(output);
        return input.Length;
    }

    public int Decode(ReadOnlySpan<byte> input, Span<byte> output)
    {
        input.CopyTo(output);
        return input.Length;
    }
}
