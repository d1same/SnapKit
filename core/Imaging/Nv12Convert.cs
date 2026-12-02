namespace SnapKit;

/// <summary>
/// Fast pure-C# BGRA32 (top-down) to NV12 (4:2:0 Y + interleaved UV) converter
/// for universal top-down H.264 Media Foundation hardware & software encoding.
/// </summary>
public static class Nv12Convert
{
    public static int BufferSize(int width, int height)
    {
        int w = Math.Max(2, width & ~1);
        int h = Math.Max(2, height & ~1);
        long yBytes = (long)w * h;
        return checked((int)(yBytes + (yBytes >> 1)));
    }

    public static byte[] FromBgra(PixelBuffer source, int targetWidth, int targetHeight)
    {
        int w = Math.Max(2, targetWidth & ~1);
        int h = Math.Max(2, targetHeight & ~1);
        var nv12 = new byte[BufferSize(w, h)];
        FromBgraInto(source, w, h, nv12);
        return nv12;
    }

    public static void FromBgraInto(PixelBuffer source, int targetWidth, int targetHeight, byte[] dest)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(dest);
        int w = Math.Max(2, targetWidth & ~1);
        int h = Math.Max(2, targetHeight & ~1);
        int required = BufferSize(w, h);
        if (dest.Length < required)
            throw new ArgumentException($"Destination buffer must be at least {required} bytes.", nameof(dest));

        int uvStart = w * h;
        byte[] src = source.Pixels;
        int srcW = source.Width;
        int srcH = source.Height;
        int srcStride = source.Stride;

        // Single-pass 2x2 fused BT.601 studio-range (16..235 Y, 16..240 UV) conversion.
        // Reads each BGRA pixel once instead of twice, with a branchless fast path when unclipped.
        if (w <= srcW && h <= srcH)
        {
            for (int y = 0; y < h; y += 2)
            {
                int row0 = y * srcStride;
                int row1 = row0 + srcStride;
                int yRow0 = y * w;
                int yRow1 = yRow0 + w;
                int uvRow = uvStart + (y >> 1) * w;

                for (int x = 0; x < w; x += 2)
                {
                    int i00 = row0 + (x << 2);
                    int i01 = i00 + 4;
                    int i10 = row1 + (x << 2);
                    int i11 = i10 + 4;

                    int b00 = src[i00], g00 = src[i00 + 1], r00 = src[i00 + 2];
                    int b01 = src[i01], g01 = src[i01 + 1], r01 = src[i01 + 2];
                    int b10 = src[i10], g10 = src[i10 + 1], r10 = src[i10 + 2];
                    int b11 = src[i11], g11 = src[i11 + 1], r11 = src[i11 + 2];

                    dest[yRow0 + x] = (byte)(((66 * r00 + 129 * g00 + 25 * b00 + 128) >> 8) + 16);
                    dest[yRow0 + x + 1] = (byte)(((66 * r01 + 129 * g01 + 25 * b01 + 128) >> 8) + 16);
                    dest[yRow1 + x] = (byte)(((66 * r10 + 129 * g10 + 25 * b10 + 128) >> 8) + 16);
                    dest[yRow1 + x + 1] = (byte)(((66 * r11 + 129 * g11 + 25 * b11 + 128) >> 8) + 16);

                    int b = (b00 + b01 + b10 + b11 + 2) >> 2;
                    int g = (g00 + g01 + g10 + g11 + 2) >> 2;
                    int r = (r00 + r01 + r10 + r11 + 2) >> 2;

                    dest[uvRow + x] = (byte)((( -38 * r - 74 * g + 112 * b + 128) >> 8) + 128);
                    dest[uvRow + x + 1] = (byte)(((112 * r - 94 * g - 18 * b + 128) >> 8) + 128);
                }
            }
            return;
        }

        int maxSrcX = srcW - 1;
        int maxSrcY = srcH - 1;
        for (int y = 0; y < h; y += 2)
        {
            int sy0 = Math.Min(y, maxSrcY);
            int sy1 = Math.Min(y + 1, maxSrcY);
            int row0 = sy0 * srcStride;
            int row1 = sy1 * srcStride;
            int yRow0 = y * w;
            int yRow1 = yRow0 + w;
            int uvRow = uvStart + (y >> 1) * w;

            for (int x = 0; x < w; x += 2)
            {
                int sx0 = Math.Min(x, maxSrcX);
                int sx1 = Math.Min(x + 1, maxSrcX);

                int i00 = row0 + (sx0 << 2);
                int i01 = row0 + (sx1 << 2);
                int i10 = row1 + (sx0 << 2);
                int i11 = row1 + (sx1 << 2);

                int b00 = src[i00], g00 = src[i00 + 1], r00 = src[i00 + 2];
                int b01 = src[i01], g01 = src[i01 + 1], r01 = src[i01 + 2];
                int b10 = src[i10], g10 = src[i10 + 1], r10 = src[i10 + 2];
                int b11 = src[i11], g11 = src[i11 + 1], r11 = src[i11 + 2];

                dest[yRow0 + x] = (byte)(((66 * r00 + 129 * g00 + 25 * b00 + 128) >> 8) + 16);
                dest[yRow0 + x + 1] = (byte)(((66 * r01 + 129 * g01 + 25 * b01 + 128) >> 8) + 16);
                dest[yRow1 + x] = (byte)(((66 * r10 + 129 * g10 + 25 * b10 + 128) >> 8) + 16);
                dest[yRow1 + x + 1] = (byte)(((66 * r11 + 129 * g11 + 25 * b11 + 128) >> 8) + 16);

                int b = (b00 + b01 + b10 + b11 + 2) >> 2;
                int g = (g00 + g01 + g10 + g11 + 2) >> 2;
                int r = (r00 + r01 + r10 + r11 + 2) >> 2;

                dest[uvRow + x] = (byte)(((-38 * r - 74 * g + 112 * b + 128) >> 8) + 128);
                dest[uvRow + x + 1] = (byte)(((112 * r - 94 * g - 18 * b + 128) >> 8) + 128);
            }
        }
    }
}
