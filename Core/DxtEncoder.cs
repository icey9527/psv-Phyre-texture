using BCnEncoder.Encoder;
using BCnEncoder.Shared;

namespace ps3_Phyre_texture.Core;

internal static class DxtEncoder
{
    public static byte[] Encode(byte format, byte[] rgba, int width, int height)
    {
        var compressionFormat = GcmTextureFormats.BaseFormat(format) switch
        {
            0x85 => HasAlpha(rgba) ? CompressionFormat.Bc1WithAlpha : CompressionFormat.Bc1,
            0x86 => CompressionFormat.Bc2,
            0x87 => CompressionFormat.Bc3,
            _ => throw new NotSupportedException("不是 DXT 格式。")
        };

        var encoder = new BcEncoder(compressionFormat)
        {
            OutputOptions =
            {
                GenerateMipMaps = false,
                Format = compressionFormat,
                Quality = CompressionQuality.Balanced
            },
            Options =
            {
                // 批量导入本身已经并行；这里避免每张图内部再抢线程。
                IsParallel = false
            }
        };

        var levels = encoder.EncodeToRawBytes(rgba, width, height, PixelFormat.Rgba32);
        if (levels.Length != 1)
            throw new InvalidDataException($"DXT 编码级数异常：{levels.Length}");
        return levels[0];
    }

    private static bool HasAlpha(byte[] rgba)
    {
        for (var i = 3; i < rgba.Length; i += 4)
        {
            if (rgba[i] < 255)
                return true;
        }
        return false;
    }
}

