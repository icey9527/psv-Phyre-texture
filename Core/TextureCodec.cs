﻿using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;

namespace ps3_Phyre_texture.Core;

internal static class TextureCodec
{
    private const uint GxmTextureSwizzleMask = 0x00007000u;
    private static bool IsPowerOfTwo(int x) => x > 0 && (x & (x - 1)) == 0;

    public static Bitmap DecodeToBitmap(PhyreTextureFile file, PhyreTextureEntry entry)
    {
        if (!GcmTextureFormats.TryGet(entry.Format, out var spec))
            throw new NotSupportedException($"不支持格式 0x{entry.Format:X2}");

        var payload = file.GetBaseLevelPayload(entry).ToArray();
        // PSV/GXM: many textures are stored swizzled when flags1==0. For non-square/padded cases, the engine uses linear.
        if (entry.GxtFlags1 == 0 && IsPowerOfTwo(entry.Width) && IsPowerOfTwo(entry.Height))
        {
            if (spec.BlockBytes != 0)
                payload = Morton.UnswizzleBlocks(payload, entry.Width, entry.Height, spec.BlockBytes, Morton.Order.Xy);
            else if (spec.BytesPerPixel > 0)
                payload = Morton.Unswizzle(payload, entry.Width, entry.Height, spec.BytesPerPixel, Morton.Order.Xy);
        }

        var rgba = spec.Kind switch
        {
            GcmTextureKind.Argb8 => DecodeArgb8(payload, entry.Width, entry.Height, entry.FormatWord),
            GcmTextureKind.Packed16 => DecodePacked16(payload, entry.Width, entry.Height, GcmTextureFormats.BaseFormat(entry.Format)),
            GcmTextureKind.U8 => DecodeU8(payload, entry.Width, entry.Height),
            GcmTextureKind.U8x2 => DecodeU8x2(payload, entry.Width, entry.Height),
            GcmTextureKind.U16 => DecodeU16(payload, entry.Width, entry.Height),
            GcmTextureKind.U16x2 => DecodeU16x2(payload, entry.Width, entry.Height),
            GcmTextureKind.Dxt1 or GcmTextureKind.Dxt3 or GcmTextureKind.Dxt5 => DecodeBcWithLibrary(entry.Format, payload, entry.Width, entry.Height),
            _ => throw new NotSupportedException($"已识别但暂不能预览：{entry.FormatName}")
        };

        return BitmapFromRgba(rgba, entry.Width, entry.Height);
    }

    public static byte[] EncodeFromBitmap(Bitmap bitmap, PhyreTextureEntry entry)
    {
        if (bitmap.Width != entry.Width || bitmap.Height != entry.Height)
            throw new InvalidDataException($"尺寸必须一致：图片 {bitmap.Width}x{bitmap.Height}，原图 {entry.Width}x{entry.Height}");
        if (!GcmTextureFormats.TryGet(entry.Format, out var spec))
            throw new NotSupportedException($"不支持格式 0x{entry.Format:X2}");
        var rgba = BitmapToRgba(bitmap);
        if (spec.BlockBytes != 0)
        {
            // PSV/GXM: BCn payload may also be stored swizzled at block granularity when flags1==0.
            // We already unswizzle on decode; encode must mirror that to roundtrip correctly.
            var bc = DxtEncoder.Encode(entry.Format, rgba, entry.Width, entry.Height);
            if (entry.GxtFlags1 == 0 && IsPowerOfTwo(entry.Width) && IsPowerOfTwo(entry.Height))
                bc = Morton.SwizzleBlocks(bc, entry.Width, entry.Height, spec.BlockBytes, Morton.Order.Xy);
            return bc;
        }

        var payload = spec.Kind switch
        {
            GcmTextureKind.Argb8 => EncodeArgb8(rgba, entry.FormatWord),
            GcmTextureKind.Packed16 => EncodePacked16(rgba, GcmTextureFormats.BaseFormat(entry.Format)),
            GcmTextureKind.U8 => EncodeU8(rgba),
            GcmTextureKind.U8x2 => EncodeU8x2(rgba),
            GcmTextureKind.U16 => EncodeU16(rgba),
            GcmTextureKind.U16x2 => EncodeU16x2(rgba),
            _ => throw new NotSupportedException($"该格式暂不能从 PNG 导入：{entry.FormatName}")
        };

        if (ShouldSwizzleTexture(entry, spec, entry.Width, entry.Height))
            payload = Morton.Swizzle(payload, entry.Width, entry.Height, spec.BytesPerPixel, Morton.Order.Xy);
        return payload;
    }

    public static byte[] EncodeMipChainFromBitmap(Bitmap bitmap, PhyreTextureEntry entry)
    {
        if (!GcmTextureFormats.TryGet(entry.Format, out var spec))
            throw new NotSupportedException($"不支持格式 0x{entry.Format:X2}");
        if (bitmap.Width != entry.Width || bitmap.Height != entry.Height)
            throw new InvalidDataException($"尺寸必须一致：图片 {bitmap.Width}x{bitmap.Height}，原图 {entry.Width}x{entry.Height}");

        using var stream = new MemoryStream(entry.PlatformSize);
        using var baseBitmap = new Bitmap(bitmap);
        for (var level = 0; level < Math.Max(1, (int)entry.Mipmap); level++)
        {
            using var levelBitmap = level == 0 ? new Bitmap(baseBitmap) : ResizeBitmap(baseBitmap, Math.Max(1, entry.Width >> level), Math.Max(1, entry.Height >> level));
            var payload = EncodeLevel(levelBitmap, entry.Format, spec);
            if (spec.BlockBytes != 0)
            {
                if (entry.GxtFlags1 == 0 && IsPowerOfTwo(levelBitmap.Width) && IsPowerOfTwo(levelBitmap.Height))
                    payload = Morton.SwizzleBlocks(payload, levelBitmap.Width, levelBitmap.Height, spec.BlockBytes, Morton.Order.Xy);
            }
            else
            {
                if (ShouldSwizzleTexture(entry, spec, levelBitmap.Width, levelBitmap.Height))
                    payload = Morton.Swizzle(payload, levelBitmap.Width, levelBitmap.Height, spec.BytesPerPixel, Morton.Order.Xy);
            }
            stream.Write(payload, 0, payload.Length);
        }
        while (stream.Length < entry.PlatformSize)
            stream.WriteByte(0);
        if (stream.Length != entry.PlatformSize)
            throw new InvalidDataException($"生成 mipmap 数据大小不匹配：got=0x{stream.Length:X}, expected=0x{entry.PlatformSize:X}");
        return stream.ToArray();
    }

    public static string ExportName(string phyrePath, int index)
    {
        var name = Path.GetFileName(phyrePath);
        if (name.EndsWith(".png.phyre", StringComparison.OrdinalIgnoreCase))
            name = name[..^".png.phyre".Length];
        else if (name.EndsWith(".dds.phyre", StringComparison.OrdinalIgnoreCase))
            name = name[..^".dds.phyre".Length];
        else
            name = Path.GetFileNameWithoutExtension(name);
        return $"{name}.{index}.png";
    }

    private static byte[] DecodeArgb8(byte[] payload, int width, int height, uint formatWord)
    {
        var rgba = new byte[width * height * 4];
        var swizzle = formatWord & GxmTextureSwizzleMask;
        for (var i = 0; i < width * height; i++)
        {
            // Interpret payload bytes as (A,B,G,R) then apply swizzle to obtain desired memory read order.
            var a = payload[i * 4 + 0];
            var b = payload[i * 4 + 1];
            var g = payload[i * 4 + 2];
            var r = payload[i * 4 + 3];

            // SDK meaning: "Texture format read in XXXX order from memory".
            // So we need to output RGBA corresponding to that read order.
            (byte rr, byte gg, byte bb, byte aa) = swizzle switch
            {
                0x00000000u => (r, g, b, a),       // ABGR
                0x00001000u => (g, b, a, r),       // ARGB
                0x00002000u => (a, b, g, r),       // RGBA
                0x00003000u => (b, g, r, a),       // BGRA
                0x00004000u => (g, b, (byte)0xFF, r), // 1BGR (force A=1.0)
                0x00005000u => (b, (byte)0xFF, a, r), // 1RGB (force A=1.0)
                0x00006000u => ((byte)0xFF, b, g, r), // RGB1 (force A=1.0)
                0x00007000u => (b, g, r, (byte)0xFF), // BGR1 (force A=1.0)
                _ => (r, g, b, a)
            };

            rgba[i * 4 + 0] = rr;
            rgba[i * 4 + 1] = gg;
            rgba[i * 4 + 2] = bb;
            rgba[i * 4 + 3] = aa;
        }
        return rgba;
    }

    private static byte[] EncodeArgb8(byte[] rgba, uint formatWord)
    {
        var payload = new byte[rgba.Length];
        var swizzle = formatWord & GxmTextureSwizzleMask;
        for (var i = 0; i < rgba.Length / 4; i++)
        {
            var r = rgba[i * 4 + 0];
            var g = rgba[i * 4 + 1];
            var b = rgba[i * 4 + 2];
            var a = rgba[i * 4 + 3];
            // Store as (A,B,G,R) but swizzled in the inverse sense of Decode above.
            // For forced-alpha formats, keep alpha at 0xFF in output.
            (byte aa, byte bb, byte gg, byte rr) = swizzle switch
            {
                0x00000000u => (a, b, g, r),       // ABGR
                0x00001000u => (b, a, r, g),       // ARGB
                0x00002000u => (r, g, b, a),       // RGBA
                0x00003000u => (a, r, g, b),       // BGRA
                0x00004000u => ((byte)0xFF, b, g, r), // 1BGR
                0x00005000u => ((byte)0xFF, b, r, a), // 1RGB
                0x00006000u => ((byte)0xFF, b, g, a), // RGB1
                0x00007000u => (b, g, r, (byte)0xFF), // BGR1
                _ => (a, b, g, r)
            };
            payload[i * 4 + 0] = aa;
            payload[i * 4 + 1] = bb;
            payload[i * 4 + 2] = gg;
            payload[i * 4 + 3] = rr;
        }
        return payload;
    }

    private static byte[] DecodePacked16(byte[] payload, int width, int height, byte baseFormat)
    {
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            var v = (payload[i * 2] << 8) | payload[i * 2 + 1];
            (rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2], rgba[i * 4 + 3]) = baseFormat switch
            {
                0x82 => Decode1555(v),
                0x83 => Decode4444(v),
                0x84 => Decode565(v),
                _ => ((byte)0, (byte)0, (byte)0, (byte)255)
            };
        }
        return rgba;
    }

    private static byte[] EncodePacked16(byte[] rgba, byte baseFormat)
    {
        var payload = new byte[rgba.Length / 2];
        for (var i = 0; i < rgba.Length / 4; i++)
        {
            var r = rgba[i * 4 + 0];
            var g = rgba[i * 4 + 1];
            var b = rgba[i * 4 + 2];
            var a = rgba[i * 4 + 3];
            var v = baseFormat switch
            {
                0x82 => ((a >= 128 ? 1 : 0) << 15) | ((r * 31 / 255) << 10) | ((g * 31 / 255) << 5) | (b * 31 / 255),
                0x83 => ((a * 15 / 255) << 12) | ((r * 15 / 255) << 8) | ((g * 15 / 255) << 4) | (b * 15 / 255),
                0x84 => ((r * 31 / 255) << 11) | ((g * 63 / 255) << 5) | (b * 31 / 255),
                _ => 0
            };
            payload[i * 2] = (byte)(v >> 8);
            payload[i * 2 + 1] = (byte)v;
        }
        return payload;
    }

    private static (byte R, byte G, byte B, byte A) Decode1555(int v)
    {
        return ((byte)(((v >> 10) & 0x1F) * 255 / 31), (byte)(((v >> 5) & 0x1F) * 255 / 31), (byte)((v & 0x1F) * 255 / 31), (byte)((v & 0x8000) != 0 ? 255 : 0));
    }

    private static (byte R, byte G, byte B, byte A) Decode4444(int v)
    {
        return ((byte)(((v >> 8) & 0x0F) * 17), (byte)(((v >> 4) & 0x0F) * 17), (byte)((v & 0x0F) * 17), (byte)(((v >> 12) & 0x0F) * 17));
    }

    private static (byte R, byte G, byte B, byte A) Decode565(int v)
    {
        return ((byte)(((v >> 11) & 0x1F) * 255 / 31), (byte)(((v >> 5) & 0x3F) * 255 / 63), (byte)((v & 0x1F) * 255 / 31), (byte)255);
    }

    private static byte[] DecodeU8(byte[] payload, int width, int height)
    {
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
            rgba[i * 4 + 0] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = rgba[i * 4 + 3] = payload[i];
        return rgba;
    }

    private static byte[] EncodeU8(byte[] rgba)
    {
        var payload = new byte[rgba.Length / 4];
        for (var i = 0; i < payload.Length; i++)
            payload[i] = rgba[i * 4 + 3];
        return payload;
    }

    private static byte[] DecodeU8x2(byte[] payload, int width, int height)
    {
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            rgba[i * 4 + 0] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = payload[i * 2];
            rgba[i * 4 + 3] = payload[i * 2 + 1];
        }
        return rgba;
    }

    private static byte[] EncodeU8x2(byte[] rgba)
    {
        var payload = new byte[rgba.Length / 2];
        for (var i = 0; i < rgba.Length / 4; i++)
        {
            payload[i * 2] = rgba[i * 4];
            payload[i * 2 + 1] = rgba[i * 4 + 3];
        }
        return payload;
    }

    private static byte[] DecodeU16(byte[] payload, int width, int height)
    {
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            var v = payload[i * 2];
            rgba[i * 4 + 0] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = rgba[i * 4 + 3] = v;
        }
        return rgba;
    }

    private static byte[] EncodeU16(byte[] rgba)
    {
        var payload = new byte[rgba.Length / 2];
        for (var i = 0; i < rgba.Length / 4; i++)
        {
            payload[i * 2] = rgba[i * 4 + 3];
            payload[i * 2 + 1] = 0;
        }
        return payload;
    }

    private static byte[] DecodeU16x2(byte[] payload, int width, int height)
    {
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            rgba[i * 4 + 0] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = payload[i * 4];
            rgba[i * 4 + 3] = payload[i * 4 + 2];
        }
        return rgba;
    }

    private static byte[] EncodeU16x2(byte[] rgba)
    {
        var payload = new byte[rgba.Length];
        for (var i = 0; i < rgba.Length / 4; i++)
        {
            payload[i * 4] = rgba[i * 4];
            payload[i * 4 + 1] = 0;
            payload[i * 4 + 2] = rgba[i * 4 + 3];
            payload[i * 4 + 3] = 0;
        }
        return payload;
    }

    private static byte[] EncodeLevel(Bitmap bitmap, byte format, GcmTextureFormat spec)
    {
        var rgba = BitmapToRgba(bitmap);
        if (spec.BlockBytes != 0)
            return DxtEncoder.Encode(format, rgba, bitmap.Width, bitmap.Height);

        var payload = spec.Kind switch
        {
            // For mip building we don't have per-entry swizzle bits; use the common ARGB layout.
            GcmTextureKind.Argb8 => EncodeArgb8(rgba, 0x00001000u),
            GcmTextureKind.Packed16 => EncodePacked16(rgba, GcmTextureFormats.BaseFormat(format)),
            GcmTextureKind.U8 => EncodeU8(rgba),
            GcmTextureKind.U8x2 => EncodeU8x2(rgba),
            GcmTextureKind.U16 => EncodeU16(rgba),
            GcmTextureKind.U16x2 => EncodeU16x2(rgba),
            _ => throw new NotSupportedException($"该格式暂不能从 PNG 导入：{GcmTextureFormats.DisplayName(format)}")
        };
        return payload;
    }

    private static bool ShouldSwizzleTexture(PhyreTextureEntry entry, GcmTextureFormat spec, int width, int height)
    {
        return entry.GxtFlags1 == 0 && spec.BlockBytes == 0 && spec.BytesPerPixel > 0 && IsPowerOfTwo(width) && IsPowerOfTwo(height);
    }

    private static byte[] DecodeBcWithLibrary(byte format, byte[] payload, int width, int height)
    {
        var compressionFormat = GcmTextureFormats.BaseFormat(format) switch
        {
            0x85 => CompressionFormat.Bc1,
            0x86 => CompressionFormat.Bc2,
            0x87 => CompressionFormat.Bc3,
            _ => throw new NotSupportedException($"不支持压缩格式 0x{format:X2}")
        };

        var decoder = new BcDecoder();
        var pixels = decoder.DecodeRaw(payload, width, height, compressionFormat);
        var rgba = new byte[pixels.Length * 4];
        for (var i = 0; i < pixels.Length; i++)
        {
            rgba[i * 4 + 0] = pixels[i].r;
            rgba[i * 4 + 1] = pixels[i].g;
            rgba[i * 4 + 2] = pixels[i].b;
            rgba[i * 4 + 3] = pixels[i].a;
        }
        return rgba;
    }


    private static Bitmap ResizeBitmap(Bitmap source, int width, int height)
    {
        var dest = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(dest);
        g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
        g.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighQuality;
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        g.DrawImage(source, 0, 0, width, height);
        return dest;
    }

    private static Bitmap BitmapFromRgba(byte[] rgba, int width, int height)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var rect = new Rectangle(0, 0, width, height);
        var bits = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            var bgra = new byte[rgba.Length];
            for (var i = 0; i < width * height; i++)
            {
                bgra[i * 4 + 0] = rgba[i * 4 + 2];
                bgra[i * 4 + 1] = rgba[i * 4 + 1];
                bgra[i * 4 + 2] = rgba[i * 4 + 0];
                bgra[i * 4 + 3] = rgba[i * 4 + 3];
            }
            Marshal.Copy(bgra, 0, bits.Scan0, bgra.Length);
        }
        finally
        {
            bmp.UnlockBits(bits);
        }
        return bmp;
    }

    private static byte[] BitmapToRgba(Bitmap source)
    {
        using var bmp = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
            g.DrawImage(source, 0, 0, source.Width, source.Height);

        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var bits = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var bgra = new byte[bmp.Width * bmp.Height * 4];
            Marshal.Copy(bits.Scan0, bgra, 0, bgra.Length);
            var rgba = new byte[bgra.Length];
            for (var i = 0; i < bmp.Width * bmp.Height; i++)
            {
                rgba[i * 4 + 0] = bgra[i * 4 + 2];
                rgba[i * 4 + 1] = bgra[i * 4 + 1];
                rgba[i * 4 + 2] = bgra[i * 4 + 0];
                rgba[i * 4 + 3] = bgra[i * 4 + 3];
            }
            return rgba;
        }
        finally
        {
            bmp.UnlockBits(bits);
        }
    }
}


