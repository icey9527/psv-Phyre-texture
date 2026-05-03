using System.Drawing;

namespace ps3_Phyre_texture.Core;

internal static class DxtDecoder
{
    public static byte[] Decode(byte format, ReadOnlySpan<byte> blocks, int width, int height)
    {
        return GcmTextureFormats.BaseFormat(format) switch
        {
            0x85 => DecodeDxt1(blocks, width, height),
            0x86 => DecodeDxt3(blocks, width, height),
            0x87 => DecodeDxt5(blocks, width, height),
            _ => throw new NotSupportedException("不是 DXT 格式。")
        };
    }

    private static byte[] DecodeDxt1(ReadOnlySpan<byte> data, int width, int height)
    {
        var rgba = new byte[width * height * 4];
        var offset = 0;
        for (var by = 0; by < height; by += 4)
        for (var bx = 0; bx < width; bx += 4)
        {
            DecodeColorBlock(data.Slice(offset, 8), Span<byte>.Empty, false, rgba, width, height, bx, by);
            offset += 8;
        }
        return rgba;
    }

    private static byte[] DecodeDxt3(ReadOnlySpan<byte> data, int width, int height)
    {
        var rgba = new byte[width * height * 4];
        var offset = 0;
        Span<byte> alpha = stackalloc byte[16];
        for (var by = 0; by < height; by += 4)
        for (var bx = 0; bx < width; bx += 4)
        {
            DecodeDxt3Alpha(data.Slice(offset, 8), alpha);
            DecodeColorBlock(data.Slice(offset + 8, 8), alpha, true, rgba, width, height, bx, by);
            offset += 16;
        }
        return rgba;
    }

    private static byte[] DecodeDxt5(ReadOnlySpan<byte> data, int width, int height)
    {
        var rgba = new byte[width * height * 4];
        var offset = 0;
        Span<byte> alpha = stackalloc byte[16];
        for (var by = 0; by < height; by += 4)
        for (var bx = 0; bx < width; bx += 4)
        {
            DecodeDxt5Alpha(data.Slice(offset, 8), alpha);
            DecodeColorBlock(data.Slice(offset + 8, 8), alpha, true, rgba, width, height, bx, by);
            offset += 16;
        }
        return rgba;
    }

    private static void DecodeColorBlock(ReadOnlySpan<byte> block, Span<byte> alpha, bool hasExplicitAlpha, byte[] rgba, int width, int height, int bx, int by)
    {
        var c0 = block[0] | (block[1] << 8);
        var c1 = block[2] | (block[3] << 8);
        var colors = new Color[4];
        colors[0] = Color565(c0);
        colors[1] = Color565(c1);
        if (c0 > c1 || hasExplicitAlpha)
        {
            colors[2] = Mix(colors[0], colors[1], 2, 1, 3);
            colors[3] = Mix(colors[0], colors[1], 1, 2, 3);
        }
        else
        {
            colors[2] = Mix(colors[0], colors[1], 1, 1, 2);
            colors[3] = Color.FromArgb(0, 0, 0, 0);
        }

        var bits = (uint)(block[4] | (block[5] << 8) | (block[6] << 16) | (block[7] << 24));
        for (var py = 0; py < 4; py++)
        for (var px = 0; px < 4; px++)
        {
            var x = bx + px;
            var y = by + py;
            if (x >= width || y >= height)
                continue;

            var idx = (int)(bits & 0x3);
            bits >>= 2;
            var color = colors[idx];
            var dst = (y * width + x) * 4;
            rgba[dst + 0] = color.R;
            rgba[dst + 1] = color.G;
            rgba[dst + 2] = color.B;
            rgba[dst + 3] = hasExplicitAlpha ? alpha[py * 4 + px] : color.A;
        }
    }

    private static void DecodeDxt3Alpha(ReadOnlySpan<byte> block, Span<byte> alpha)
    {
        for (var i = 0; i < 16; i++)
        {
            var value = (i & 1) == 0 ? block[i / 2] & 0x0F : block[i / 2] >> 4;
            alpha[i] = (byte)(value * 17);
        }
    }

    private static void DecodeDxt5Alpha(ReadOnlySpan<byte> block, Span<byte> alpha)
    {
        Span<byte> table = stackalloc byte[8];
        table[0] = block[0];
        table[1] = block[1];
        if (table[0] > table[1])
        {
            for (var i = 1; i <= 6; i++)
                table[i + 1] = (byte)(((7 - i) * table[0] + i * table[1]) / 7);
        }
        else
        {
            for (var i = 1; i <= 4; i++)
                table[i + 1] = (byte)(((5 - i) * table[0] + i * table[1]) / 5);
            table[6] = 0;
            table[7] = 255;
        }

        ulong bits = 0;
        for (var i = 0; i < 6; i++)
            bits |= (ulong)block[2 + i] << (8 * i);

        for (var i = 0; i < 16; i++)
        {
            alpha[i] = table[(int)(bits & 0x7)];
            bits >>= 3;
        }
    }

    private static Color Color565(int value)
    {
        var r = ((value >> 11) & 0x1F) * 255 / 31;
        var g = ((value >> 5) & 0x3F) * 255 / 63;
        var b = (value & 0x1F) * 255 / 31;
        return Color.FromArgb(255, r, g, b);
    }

    private static Color Mix(Color a, Color b, int aw, int bw, int div)
    {
        return Color.FromArgb(255, (a.R * aw + b.R * bw) / div, (a.G * aw + b.G * bw) / div, (a.B * aw + b.B * bw) / div);
    }
}

