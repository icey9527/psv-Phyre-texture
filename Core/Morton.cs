namespace ps3_Phyre_texture.Core;

internal static class Morton
{
    public enum Order
    {
        Yx,
        Xy
    }

    public static byte[] Unswizzle(ReadOnlySpan<byte> payload, int width, int height, int bytesPerPixel)
    {
        var output = new byte[width * height * bytesPerPixel];
        UnswizzleUnits(payload, output, width, height, bytesPerPixel, Order.Yx);
        return output;
    }

    public static byte[] Unswizzle(ReadOnlySpan<byte> payload, int width, int height, int bytesPerPixel, Order order)
    {
        var output = new byte[width * height * bytesPerPixel];
        UnswizzleUnits(payload, output, width, height, bytesPerPixel, order);
        return output;
    }

    public static byte[] Swizzle(ReadOnlySpan<byte> linear, int width, int height, int bytesPerPixel)
    {
        var output = new byte[width * height * bytesPerPixel];
        SwizzleUnits(linear, output, width, height, bytesPerPixel, Order.Yx);
        return output;
    }

    public static byte[] Swizzle(ReadOnlySpan<byte> linear, int width, int height, int bytesPerPixel, Order order)
    {
        var output = new byte[width * height * bytesPerPixel];
        SwizzleUnits(linear, output, width, height, bytesPerPixel, order);
        return output;
    }

    public static byte[] UnswizzleBlocks(ReadOnlySpan<byte> payload, int width, int height, int blockBytes)
    {
        var blockWidth = Math.Max(1, (width + 3) / 4);
        var blockHeight = Math.Max(1, (height + 3) / 4);
        var output = new byte[blockWidth * blockHeight * blockBytes];
        UnswizzleUnits(payload, output, blockWidth, blockHeight, blockBytes, Order.Yx);
        return output;
    }

    public static byte[] SwizzleBlocks(ReadOnlySpan<byte> linear, int width, int height, int blockBytes)
    {
        var blockWidth = Math.Max(1, (width + 3) / 4);
        var blockHeight = Math.Max(1, (height + 3) / 4);
        var output = new byte[blockWidth * blockHeight * blockBytes];
        SwizzleUnits(linear, output, blockWidth, blockHeight, blockBytes, Order.Yx);
        return output;
    }


    public static byte[] SwizzleBlocks(ReadOnlySpan<byte> linear, int width, int height, int blockBytes, Order order)
    {
        var blockWidth = Math.Max(1, (width + 3) / 4);
        var blockHeight = Math.Max(1, (height + 3) / 4);
        var output = new byte[blockWidth * blockHeight * blockBytes];
        SwizzleUnits(linear, output, blockWidth, blockHeight, blockBytes, order);
        return output;
    }
    public static byte[] UnswizzleBlocks(ReadOnlySpan<byte> payload, int width, int height, int blockBytes, Order order)
    {
        var blockWidth = Math.Max(1, (width + 3) / 4);
        var blockHeight = Math.Max(1, (height + 3) / 4);
        var output = new byte[blockWidth * blockHeight * blockBytes];
        UnswizzleUnits(payload, output, blockWidth, blockHeight, blockBytes, order);
        return output;
    }

    private static void UnswizzleUnits(ReadOnlySpan<byte> payload, Span<byte> output, int width, int height, int unitBytes, Order order)
    {
        if (!IsPowerOfTwo(width) || !IsPowerOfTwo(height))
            throw new InvalidDataException("Swizzled textures must be power-of-two in each dimension.");

        if (order == Order.Yx)
            UnswizzleUnitsYx(payload, output, width, height, unitBytes);
        else
            UnswizzleUnitsXy(payload, output, width, height, unitBytes);
    }

    private static void SwizzleUnits(ReadOnlySpan<byte> linear, Span<byte> output, int width, int height, int unitBytes, Order order)
    {
        if (!IsPowerOfTwo(width) || !IsPowerOfTwo(height))
            throw new InvalidDataException("Swizzled textures must be power-of-two in each dimension.");

        if (order == Order.Yx)
            SwizzleUnitsYx(linear, output, width, height, unitBytes);
        else
            SwizzleUnitsXy(linear, output, width, height, unitBytes);
    }

    // Ported from PhyreTextureSwizzle.cpp scanning order. O(n) total, not O(n^2).
    private static void UnswizzleUnitsYx(ReadOnlySpan<byte> payload, Span<byte> output, int width, int height, int unitBytes)
    {
        var xAdd = width > height ? 1 : 0;
        var yAdd = 1 - xAdd;
        var overflowMask = SpreadBits(Math.Min(width, height)) << xAdd;
        var curPos = 0;
        var curX = 0;
        var curY = 0;
        var total = width * height;
        for (var i = 0; i < total; i++)
        {
            if ((overflowMask & curPos) != 0)
            {
                curX += xAdd;
                curX &= ~(xAdd - 1);
                curY += yAdd;
                curY &= ~(yAdd - 1);
                curPos = SpreadBits(curX) | (SpreadBits(curY) << 1);
            }

            curX = PackBits(curPos);
            curY = PackBits(curPos >> 1);

            payload.Slice(i * unitBytes, unitBytes)
                .CopyTo(output.Slice((curY * width + curX) * unitBytes, unitBytes));

            curPos++;
        }
    }

    private static void SwizzleUnitsYx(ReadOnlySpan<byte> linear, Span<byte> output, int width, int height, int unitBytes)
    {
        var xAdd = width > height ? 1 : 0;
        var yAdd = 1 - xAdd;
        var overflowMask = SpreadBits(Math.Min(width, height)) << xAdd;
        var curPos = 0;
        var curX = 0;
        var curY = 0;
        var total = width * height;
        for (var i = 0; i < total; i++)
        {
            if ((overflowMask & curPos) != 0)
            {
                curX += xAdd;
                curX &= ~(xAdd - 1);
                curY += yAdd;
                curY &= ~(yAdd - 1);
                curPos = SpreadBits(curX) | (SpreadBits(curY) << 1);
            }

            curX = PackBits(curPos);
            curY = PackBits(curPos >> 1);

            linear.Slice((curY * width + curX) * unitBytes, unitBytes)
                .CopyTo(output.Slice(i * unitBytes, unitBytes));

            curPos++;
        }
    }

    private static void UnswizzleUnitsXy(ReadOnlySpan<byte> payload, Span<byte> output, int width, int height, int unitBytes)
    {
        var yAdd = height > width ? 1 : 0;
        var xAdd = 1 - yAdd;
        var overflowMask = SpreadBits(Math.Min(width, height)) << yAdd;
        var curPos = 0;
        var curX = 0;
        var curY = 0;
        var total = width * height;
        for (var i = 0; i < total; i++)
        {
            if ((overflowMask & curPos) != 0)
            {
                curX += xAdd;
                curX &= ~(xAdd - 1);
                curY += yAdd;
                curY &= ~(yAdd - 1);
                curPos = (SpreadBits(curX) << 1) | SpreadBits(curY);
            }

            curX = PackBits(curPos >> 1);
            curY = PackBits(curPos);

            payload.Slice(i * unitBytes, unitBytes)
                .CopyTo(output.Slice((curY * width + curX) * unitBytes, unitBytes));

            curPos++;
        }
    }

    private static void SwizzleUnitsXy(ReadOnlySpan<byte> linear, Span<byte> output, int width, int height, int unitBytes)
    {
        var yAdd = height > width ? 1 : 0;
        var xAdd = 1 - yAdd;
        var overflowMask = SpreadBits(Math.Min(width, height)) << yAdd;
        var curPos = 0;
        var curX = 0;
        var curY = 0;
        var total = width * height;
        for (var i = 0; i < total; i++)
        {
            if ((overflowMask & curPos) != 0)
            {
                curX += xAdd;
                curX &= ~(xAdd - 1);
                curY += yAdd;
                curY &= ~(yAdd - 1);
                curPos = (SpreadBits(curX) << 1) | SpreadBits(curY);
            }

            curX = PackBits(curPos >> 1);
            curY = PackBits(curPos);

            linear.Slice((curY * width + curX) * unitBytes, unitBytes)
                .CopyTo(output.Slice(i * unitBytes, unitBytes));

            curPos++;
        }
    }

    private static bool IsPowerOfTwo(int x) => x > 0 && (x & (x - 1)) == 0;

    private static int SpreadBits(int bits)
    {
        bits &= 0xFFFF;
        bits = (bits | (bits << 8)) & 0x00FF00FF;
        bits = (bits | (bits << 4)) & 0x0F0F0F0F;
        bits = (bits | (bits << 2)) & 0x33333333;
        bits = (bits | (bits << 1)) & 0x55555555;
        return bits;
    }

    private static int PackBits(int bits)
    {
        bits &= 0x55555555;
        bits = (bits | (bits >> 1)) & 0x33333333;
        bits = (bits | (bits >> 2)) & 0x0F0F0F0F;
        bits = (bits | (bits >> 4)) & 0x00FF00FF;
        bits = (bits | (bits >> 8)) & 0x0000FFFF;
        return bits;
    }
}
