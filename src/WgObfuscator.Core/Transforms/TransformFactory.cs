namespace WgObfuscator.Core.Transforms;

public static class TransformFactory
{
    public static IPacketTransform Create(ProxyOptions options)
    {
        var name = (options.Transform ?? "xor").Trim().ToLowerInvariant();
        return name switch
        {
            "none" or "passthrough" or "plain" => new PassthroughTransform(),
            "simplexor" or "simple" or "sxor" => new SimpleXorTransform(options.PreSharedKey),
            "xor" or "xorstream" => new XorStreamTransform(options.PreSharedKey, options.MaxPadding),
            _ => throw new ArgumentException($"Unknown transform '{options.Transform}'. Use 'xor', 'simplexor' or 'none'.")
        };
    }
}
