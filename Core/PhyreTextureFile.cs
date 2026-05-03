namespace ps3_Phyre_texture.Core;

internal sealed record PhyreTextureEntry(
    int Index,
    int TextureStructOffset,
    byte Format,
    byte Mipmap,
    byte Dimension,
    uint Remap,
    uint FormatWord,
    int Width,
    int Height,
    int Depth,
    uint GxtFlags1,
    int PlatformOffset,
    int PlatformSize)
{
    public string FormatName => GcmTextureFormats.DisplayName(Format);
}

internal enum PsvPlatformDataKind
{
    Gxt,
    Rawl,
    Raws,
    Unknown
}

internal sealed class PhyreTextureFile
{
    public required string Path { get; init; }
    public required byte[] Data { get; init; }
    public required int ObjectDataOffset { get; init; }
    public required int PlatformDataOffset { get; init; }
    public required int PlatformDataSize { get; init; }
    public required PsvPlatformDataKind PlatformDataKind { get; init; }
    public required List<PhyreTextureEntry> Textures { get; init; }

    public static PhyreTextureFile Load(string path)
    {
        var data = File.ReadAllBytes(path);
        if (data.Length < 0x60 || data[0] != 'R' || data[1] != 'Y' || data[2] != 'H' || data[3] != 'P')
            throw new InvalidDataException("不是 PSV/GXM 小端 RYHP Phyre 文件。");

        ComputeGxmLayout(data, out var objectDataOffset, out var platformOffset, out var platformSize);
        var platformDataKind = DetectPlatformDataKind(data, platformOffset, platformSize);
        if (platformDataKind != PsvPlatformDataKind.Gxt)
            throw new InvalidDataException($"当前 platform_data 类型暂不支持：{platformDataKind}");

        var textures = FindGxtTextures(data, platformOffset, platformSize);
        if (textures.Count == 0)
            throw new InvalidDataException("没有找到当前支持的 PSV GXT 纹理。");

        return new PhyreTextureFile
        {
            Path = path,
            Data = data,
            ObjectDataOffset = objectDataOffset,
            PlatformDataOffset = platformOffset,
            PlatformDataSize = platformSize,
            PlatformDataKind = platformDataKind,
            Textures = textures
        };
    }

    public ReadOnlySpan<byte> GetPayload(PhyreTextureEntry entry)
    {
        return Data.AsSpan(entry.PlatformOffset, entry.PlatformSize);
    }

    public ReadOnlySpan<byte> GetBaseLevelPayload(PhyreTextureEntry entry)
    {
        if (!GcmTextureFormats.TryGet(entry.Format, out var spec))
            throw new NotSupportedException($"不支持 GXM 格式 0x{entry.Format:X2}");
        // Prefer tight size, but if the stored size is stride-padded (implicit stride 8) use the full stored base level.
        var tight = GcmTextureFormats.BaseLevelPayloadSize(entry.Width, entry.Height, spec);
        if (entry.Mipmap == 1 && tight != entry.PlatformSize && spec.BlockBytes == 0 && spec.BytesPerPixel > 0)
            return Data.AsSpan(entry.PlatformOffset, entry.PlatformSize);
        return Data.AsSpan(entry.PlatformOffset, tight);
    }

    public void ReplacePayload(PhyreTextureEntry entry, byte[] payload)
    {
        if (payload.Length != entry.PlatformSize)
            throw new InvalidDataException($"导入数据大小不匹配：got=0x{payload.Length:X}, expected=0x{entry.PlatformSize:X}");
        Buffer.BlockCopy(payload, 0, Data, entry.PlatformOffset, payload.Length);
    }

    public void ReplaceBaseLevelPayload(PhyreTextureEntry entry, byte[] payload)
    {
        if (!GcmTextureFormats.TryGet(entry.Format, out var spec))
            throw new NotSupportedException($"不支持 GXM 格式 0x{entry.Format:X2}");
        var expected = GcmTextureFormats.BaseLevelPayloadSize(entry.Width, entry.Height, spec);
        if (payload.Length != expected)
            throw new InvalidDataException($"基础层数据大小不匹配：got=0x{payload.Length:X}, expected=0x{expected:X}");
        Buffer.BlockCopy(payload, 0, Data, entry.PlatformOffset, payload.Length);
    }

    public void SaveWithOneTimeBackup()
    {
        var bak = Path + ".bak";
        if (!File.Exists(bak))
            File.Copy(Path, bak);
        File.WriteAllBytes(Path, Data);
    }

    public void SaveAs(string path)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Data);
    }

    private static void ComputeGxmLayout(byte[] data, out int objectDataOffset, out int platformOffset, out int platformSize)
    {
        var headerSize = checked((int)Endian.U32LE(data, 4));
        var packedSize = checked((int)Endian.U32LE(data, 8));
        var platformId = Endian.U32LE(data, 12);
        if (platformId != 0x47584D01u) // bytes: 01 4D 58 47, reversed text GXM\x01.
            throw new InvalidDataException($"不是 GXM/PSV 平台文件：platform=0x{platformId:X8}");

        var instanceCount = checked((int)Endian.U32LE(data, 16));
        var arrayFixupSize = checked((int)Endian.U32LE(data, 20));
        var pointerFixupSize = checked((int)Endian.U32LE(data, 28));
        var pointerArrayFixupSize = checked((int)Endian.U32LE(data, 36));
        var userFixupCount = checked((int)Endian.U32LE(data, 48));
        var userFixupDataSize = checked((int)Endian.U32LE(data, 52));
        var headerClassInstanceCount = checked((int)Endian.U32LE(data, 60));
        var headerClassChildCount = checked((int)Endian.U32LE(data, 64));

        var cur = headerSize + packedSize;
        if (cur < 0 || cur > data.Length)
            throw new InvalidDataException("Phyre 头部大小异常。");

        var objectDataSize = 0;
        for (var i = 0; i < instanceCount; i++)
        {
            var rec = cur + i * 36;
            if (rec + 36 > data.Length)
                throw new InvalidDataException("实例表越界。");
            objectDataSize += checked((int)Endian.U32LE(data, rec + 8));
        }

        cur += instanceCount * 36;
        objectDataOffset = cur;
        cur += objectDataSize;
        cur += userFixupDataSize;
        cur += userFixupCount * 12;
        cur += headerClassInstanceCount * 4;
        cur += headerClassChildCount * 16;
        cur += pointerArrayFixupSize;
        cur += pointerFixupSize;
        cur += arrayFixupSize;

        if (cur < 0 || cur > data.Length)
            throw new InvalidDataException("计算出的 platform_data 偏移越界。");
        platformOffset = cur;
        platformSize = data.Length - cur;
    }

    private static List<PhyreTextureEntry> FindGxtTextures(byte[] data, int gxtOffset, int gxtSize)
    {
        if (gxtSize < 0x40 || gxtOffset + gxtSize > data.Length)
            throw new InvalidDataException("GXT 数据区大小异常。");
        if (data[gxtOffset] != 'G' || data[gxtOffset + 1] != 'X' || data[gxtOffset + 2] != 'T' || data[gxtOffset + 3] != 0)
            throw new InvalidDataException("platform_data 不是 GXT 容器。");

        var textureCount = checked((int)Endian.U32LE(data, gxtOffset + 8));
        var gxtDataOffset = checked((int)Endian.U32LE(data, gxtOffset + 12));
        var gxtDataSize = checked((int)Endian.U32LE(data, gxtOffset + 16));
        var tableOffset = gxtOffset + 0x20;
        if (textureCount <= 0 || tableOffset + textureCount * 0x20 > gxtOffset + gxtSize)
            throw new InvalidDataException("GXT 纹理表越界。");
        if (gxtDataOffset < 0x20 || gxtDataOffset + gxtDataSize > gxtSize)
            throw new InvalidDataException("GXT texture data 区越界。");

        var list = new List<PhyreTextureEntry>();
        for (var i = 0; i < textureCount; i++)
        {
            var entryOff = tableOffset + i * 0x20;
            var dataOffRel = checked((int)Endian.U32LE(data, entryOff + 0));
            var dataSize = checked((int)Endian.U32LE(data, entryOff + 4));
            var formatWord = Endian.U32LE(data, entryOff + 20);
            var flags1 = Endian.U32LE(data, entryOff + 16);
            var whWord = Endian.U32LE(data, entryOff + 24);
            var mipWord = Endian.U32LE(data, entryOff + 28);
            var fmt = (byte)(formatWord >> 24);
            var width = (int)(whWord & 0xFFFF);
            var height = (int)((whWord >> 16) & 0xFFFF);
            var mip = (byte)(mipWord & 0xFF);

            if (!GcmTextureFormats.TryGet(fmt, out var spec))
                continue;
            if (width <= 0 || height <= 0 || width > 16384 || height > 16384 || mip == 0 || mip > 16)
                continue;
            if (dataOffRel < gxtDataOffset || dataOffRel + dataSize > gxtSize)
                continue;

            // Don't require exact mip-chain sizing here.
            // In real game data we see stride padding and mip packing differences.
            // For export/preview we only need the base level, so just require that base level fits.
            var minBase = spec.BlockBytes != 0
                ? GcmTextureFormats.BaseLevelPayloadSize(width, height, spec)
                : Math.Min(
                    GcmTextureFormats.BaseLevelPayloadSize(width, height, spec),
                    GcmTextureFormats.BaseLevelPayloadSizeImplicitStride8(width, height, spec));
            if (dataSize < minBase)
                continue;

            list.Add(new PhyreTextureEntry(
                list.Count,
                entryOff,
                fmt,
                mip,
                2,
                0,
                formatWord,
                width,
                height,
                1,
                flags1,
                gxtOffset + dataOffRel,
                dataSize));
        }

        return list;
    }

    private static PsvPlatformDataKind DetectPlatformDataKind(byte[] data, int offset, int size)
    {
        if (size >= 4)
        {
            if (data[offset] == 'G' && data[offset + 1] == 'X' && data[offset + 2] == 'T' && data[offset + 3] == 0)
                return PsvPlatformDataKind.Gxt;
            if (data[offset] == 'R' && data[offset + 1] == 'A' && data[offset + 2] == 'W' && data[offset + 3] == 'L')
                return PsvPlatformDataKind.Rawl;
            if (data[offset] == 'R' && data[offset + 1] == 'A' && data[offset + 2] == 'W' && data[offset + 3] == 'S')
                return PsvPlatformDataKind.Raws;
        }
        return PsvPlatformDataKind.Unknown;
    }
}
