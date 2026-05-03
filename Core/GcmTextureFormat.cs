namespace ps3_Phyre_texture.Core;

internal enum GcmTextureKind
{
    U8,
    Packed16,
    Argb8,
    Dxt1,
    Dxt3,
    Dxt5,
    U8x2,
    U16,
    U16x2,
    Unsupported
}

internal sealed record GcmTextureFormat(
    byte BaseFormat,
    string Name,
    GcmTextureKind Kind,
    int BytesPerPixel = 0,
    int BlockBytes = 0);

internal static class GcmTextureFormats
{
    private static readonly Dictionary<byte, GcmTextureFormat> Formats = new()
    {
        [0x02] = new(0x02, "GXM U4U4U4U4", GcmTextureKind.Packed16, BytesPerPixel: 2),
        [0x07] = new(0x07, "GXM U8U8", GcmTextureKind.U8x2, BytesPerPixel: 2),
        [0x0C] = new(0x0C, "GXM U8U8U8U8", GcmTextureKind.Argb8, BytesPerPixel: 4),
        [0x85] = new(0x85, "GXM UBC1 / BC1 / DXT1", GcmTextureKind.Dxt1, BlockBytes: 8),
        [0x86] = new(0x86, "GXM UBC2 / BC2 / DXT3", GcmTextureKind.Dxt3, BlockBytes: 16),
        [0x87] = new(0x87, "GXM UBC3 / BC3 / DXT5", GcmTextureKind.Dxt5, BlockBytes: 16),
    };

    public static byte BaseFormat(byte format) => format;

    public static bool IsLinear(byte format) => true;

    public static bool TryGet(byte format, out GcmTextureFormat spec)
    {
        return Formats.TryGetValue(format, out spec!);
    }

    public static int BaseLevelPayloadSize(int width, int height, GcmTextureFormat spec)
    {
        if (spec.BlockBytes != 0)
            return Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * spec.BlockBytes;
        return width * height * spec.BytesPerPixel;
    }

    // PSV/GXM linear textures often use implicit stride: width aligned to 8 texels.
    public static int BaseLevelPayloadSizeImplicitStride8(int width, int height, GcmTextureFormat spec)
    {
        if (spec.BlockBytes != 0)
            return BaseLevelPayloadSize(width, height, spec);
        var alignedWidth = (width + 7) & ~7;
        return alignedWidth * height * spec.BytesPerPixel;
    }

    public static int ExpectedPayloadSize(int width, int height, int mipmapCount, GcmTextureFormat spec)
    {
        var total = 0;
        var w = width;
        var h = height;
        var levels = Math.Max(1, mipmapCount);
        for (var i = 0; i < levels; i++)
        {
            total += BaseLevelPayloadSize(w, h, spec);
            w = Math.Max(1, w / 2);
            h = Math.Max(1, h / 2);
        }
        return total;
    }

    public static string DisplayName(byte format)
    {
        return TryGet(format, out var spec) ? spec.Name : $"未知 GXM 0x{format:X2}";
    }
}
