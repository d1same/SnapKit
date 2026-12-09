namespace SnapKit;

/// <summary>
/// Result of preparing a screenshot for Windows OCR: upscaled, ClearType-normalized grayscale,
/// auto-inverted for dark themes, gently sharpened, and surrounded by a quiet-zone border.
/// </summary>
public readonly record struct OcrPreparedImage(
    PixelBuffer Buffer,
    double ScaleX,
    double ScaleY,
    int PadX,
    int PadY,
    bool Inverted,
    bool IsMixedContrast);

/// <summary>
/// High-accuracy OCR image preprocessor designed for screen captures (small UI fonts, ClearType RGB
/// subpixel fringing, dark mode terminals, and tight crops) while bounding temporary RAM usage.
/// </summary>
public static class OcrPreprocess
{
    private const int DefaultMaxEdge = 3200;
    private const int MaxWorkingPixels = 7_500_000;

    public static OcrPreparedImage Prepare(
        PixelBuffer source,
        int engineMaxDimension = 4000,
        bool? forceInvert = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        int sw = source.Width;
        int sh = source.Height;
        int maxEdge = engineMaxDimension > 0 ? Math.Min(DefaultMaxEdge, engineMaxDimension) : DefaultMaxEdge;

        var stats = AnalyzeLuminance(source);
        bool invert = forceInvert ?? (stats.OverallMedian < 118 && stats.DarkRatio >= 0.58);
        bool isMixed = stats.DarkRatio >= 0.22 && stats.LightRatio >= 0.22;

        // Choose upscale factor so small 10-15px UI glyphs reach Windows OCR's ~28-40px sweet spot.
        int maxDim = Math.Max(sw, sh);
        int minDim = Math.Min(sw, sh);
        double desiredScale = (maxDim <= 500 || minDim <= 120) ? 3.0
            : maxDim <= 1400 ? 2.0
            : maxDim <= 2200 ? 1.5
            : 1.0;

        int padSrc = maxDim > maxEdge ? 0 : Math.Clamp(minDim / 8, 12, 24);
        double maxScaleByEdge = Math.Min(
            maxEdge / (double)(sw + padSrc * 2),
            maxEdge / (double)(sh + padSrc * 2));
        double totalSrcPixels = (double)(sw + padSrc * 2) * (sh + padSrc * 2);
        double maxScaleByPixels = Math.Sqrt(MaxWorkingPixels / Math.Max(1.0, totalSrcPixels));

        double scale = Math.Min(desiredScale, Math.Min(maxScaleByEdge, maxScaleByPixels));
        if (scale <= 0)
            scale = 1.0;

        // If source itself exceeds engine max, drop padding and downscale cleanly.
        if (scale < 1.0)
        {
            padSrc = 0;
            scale = Math.Min(maxEdge / (double)sw, maxEdge / (double)sh);
        }

        int scaledW = Math.Max(3, (int)Math.Round(sw * scale));
        int scaledH = Math.Max(3, (int)Math.Round(sh * scale));
        int padX = padSrc > 0 ? Math.Max(8, (int)Math.Round(padSrc * scale)) : 0;
        int padY = padSrc > 0 ? Math.Max(8, (int)Math.Round(padSrc * scale)) : 0;
        double actualScaleX = scaledW / (double)sw;
        double actualScaleY = scaledH / (double)sh;

        // 1. Extract BT.709 luminance (eliminates ClearType red/blue subpixel color fringing on thin stems
        //    such as 1/l/I and oval interiors such as 0/O/o), invert dark themes, and gently normalize low contrast.
        byte[] gray = ExtractNormalizedGrayscale(source, invert, stats);

        // 2. Separable Catmull-Rom bicubic resample preserves crisp glyph edges & serifs far better than bilinear.
        byte[] resampled = (scaledW == sw && scaledH == sh)
            ? gray
            : ResizeCatmullRom(gray, sw, sh, scaledW, scaledH);

        // 3. Subtle unsharp mask clarifies thin hooks on '1', serifs on 'I', and counters inside '0'/'O'/'o'.
        double sharpenAmount = actualScaleX >= 1.75 ? 0.45 : (actualScaleX >= 1.25 ? 0.30 : 0.20);
        byte[] crisp = ApplyUnsharpMask(resampled, scaledW, scaledH, sharpenAmount);

        // 4. Pack into BGRA PixelBuffer with a clean quiet-zone border matching page background.
        byte bg = invert ? (byte)(255 - stats.BorderMedian) : stats.BorderMedian;
        if (bg < 190 && stats.OverallMedian > 140)
            bg = 248;
        if (invert && bg < 200)
            bg = (byte)Math.Clamp(255 - stats.OverallMedian, 210, 252);

        int outW = scaledW + padX * 2;
        int outH = scaledH + padY * 2;
        var output = new PixelBuffer(outW, outH);
        output.Fill(bg, bg, bg, 255);

        byte[] dst = output.Pixels;
        int dstStride = output.Stride;
        for (int y = 0; y < scaledH; y++)
        {
            int srcRow = y * scaledW;
            int dstRow = (y + padY) * dstStride + padX * 4;
            for (int x = 0; x < scaledW; x++)
            {
                byte v = crisp[srcRow + x];
                int di = dstRow + x * 4;
                dst[di] = v;
                dst[di + 1] = v;
                dst[di + 2] = v;
                dst[di + 3] = 255;
            }
        }

        return new OcrPreparedImage(output, actualScaleX, actualScaleY, padX, padY, invert, isMixed);
    }

    private readonly record struct LumaStats(
        byte OverallMedian,
        byte BorderMedian,
        byte LowPercentile,
        byte HighPercentile,
        double DarkRatio,
        double LightRatio);

    private static LumaStats AnalyzeLuminance(PixelBuffer source)
    {
        int w = source.Width;
        int h = source.Height;
        byte[] px = source.Pixels;
        int stride = source.Stride;

        int stepX = Math.Max(1, w / 64);
        int stepY = Math.Max(1, h / 64);
        var hist = new int[256];
        var borderHist = new int[256];
        int total = 0;
        int borderTotal = 0;
        int dark = 0;
        int light = 0;

        for (int y = 0; y < h; y += stepY)
        {
            int row = y * stride;
            bool isBorderY = y == 0 || y >= h - stepY;
            for (int x = 0; x < w; x += stepX)
            {
                int i = row + x * 4;
                int luma = (px[i + 2] * 54 + px[i + 1] * 183 + px[i] * 19) >> 8;
                hist[luma]++;
                total++;
                if (luma < 118) dark++;
                else if (luma > 155) light++;

                if (isBorderY || x == 0 || x >= w - stepX)
                {
                    borderHist[luma]++;
                    borderTotal++;
                }
            }
        }

        if (total == 0)
            return new LumaStats(255, 255, 0, 255, 0, 1);

        return new LumaStats(
            OverallMedian: Percentile(hist, total, 0.50),
            BorderMedian: borderTotal > 0 ? Percentile(borderHist, borderTotal, 0.50) : Percentile(hist, total, 0.50),
            LowPercentile: Percentile(hist, total, 0.02),
            HighPercentile: Percentile(hist, total, 0.98),
            DarkRatio: dark / (double)total,
            LightRatio: light / (double)total);
    }

    private static byte Percentile(int[] hist, int total, double q)
    {
        int target = Math.Clamp((int)(total * q), 0, total - 1);
        int acc = 0;
        for (int i = 0; i < 256; i++)
        {
            acc += hist[i];
            if (acc > target)
                return (byte)i;
        }
        return 255;
    }

    private static byte[] ExtractNormalizedGrayscale(PixelBuffer source, bool invert, LumaStats stats)
    {
        int w = source.Width;
        int h = source.Height;
        int count = w * h;
        byte[] src = source.Pixels;
        var gray = new byte[count];

        int low = invert ? (255 - stats.HighPercentile) : stats.LowPercentile;
        int high = invert ? (255 - stats.LowPercentile) : stats.HighPercentile;
        int span = high - low;
        // Gently stretch low-contrast captures (e.g. muted grey UI text) without clipping already crisp text.
        bool stretch = span >= 24 && span <= 185;
        var lut = new byte[256];
        for (int v = 0; v < 256; v++)
        {
            int val = invert ? (255 - v) : v;
            if (stretch)
            {
                double t = (val - low) / (double)span;
                val = (int)Math.Round(Math.Clamp(t, 0.0, 1.0) * 244.0 + 6.0);
            }
            lut[v] = (byte)Math.Clamp(val, 0, 255);
        }

        for (int p = 0, si = 0; p < count; p++, si += 4)
        {
            int luma = (src[si + 2] * 54 + src[si + 1] * 183 + src[si] * 19) >> 8;
            gray[p] = lut[luma];
        }
        return gray;
    }

    private static byte[] ResizeCatmullRom(byte[] src, int sw, int sh, int dw, int dh)
    {
        // Horizontal pass: sw x sh -> dw x sh
        var temp = new float[dw * sh];
        double scaleX = (double)sw / dw;
        int maxX = sw - 1;

        var xIdx0 = new int[dw];
        var xIdx1 = new int[dw];
        var xIdx2 = new int[dw];
        var xIdx3 = new int[dw];
        var xW0 = new float[dw];
        var xW1 = new float[dw];
        var xW2 = new float[dw];
        var xW3 = new float[dw];

        for (int x = 0; x < dw; x++)
        {
            double fx = (x + 0.5) * scaleX - 0.5;
            int ix = (int)Math.Floor(fx);
            double t = fx - ix;
            xIdx0[x] = Math.Clamp(ix - 1, 0, maxX);
            xIdx1[x] = Math.Clamp(ix, 0, maxX);
            xIdx2[x] = Math.Clamp(ix + 1, 0, maxX);
            xIdx3[x] = Math.Clamp(ix + 2, 0, maxX);
            CubicWeights(t, out xW0[x], out xW1[x], out xW2[x], out xW3[x]);
        }

        for (int y = 0; y < sh; y++)
        {
            int sRow = y * sw;
            int tRow = y * dw;
            for (int x = 0; x < dw; x++)
            {
                float v = src[sRow + xIdx0[x]] * xW0[x]
                        + src[sRow + xIdx1[x]] * xW1[x]
                        + src[sRow + xIdx2[x]] * xW2[x]
                        + src[sRow + xIdx3[x]] * xW3[x];
                temp[tRow + x] = Math.Clamp(v, 0f, 255f);
            }
        }

        // Vertical pass: dw x sh -> dw x dh
        var dst = new byte[dw * dh];
        double scaleY = (double)sh / dh;
        int maxY = sh - 1;

        for (int y = 0; y < dh; y++)
        {
            double fy = (y + 0.5) * scaleY - 0.5;
            int iy = (int)Math.Floor(fy);
            double t = fy - iy;
            int y0 = Math.Clamp(iy - 1, 0, maxY) * dw;
            int y1 = Math.Clamp(iy, 0, maxY) * dw;
            int y2 = Math.Clamp(iy + 1, 0, maxY) * dw;
            int y3 = Math.Clamp(iy + 2, 0, maxY) * dw;
            CubicWeights(t, out float w0, out float w1, out float w2, out float w3);

            int dRow = y * dw;
            for (int x = 0; x < dw; x++)
            {
                float v = temp[y0 + x] * w0
                        + temp[y1 + x] * w1
                        + temp[y2 + x] * w2
                        + temp[y3 + x] * w3;
                dst[dRow + x] = (byte)Math.Clamp((int)(v + 0.5f), 0, 255);
            }
        }

        return dst;
    }

    private static void CubicWeights(double t, out float w0, out float w1, out float w2, out float w3)
    {
        // Catmull-Rom spline (a = -0.5)
        double t2 = t * t;
        double t3 = t2 * t;
        w0 = (float)(-0.5 * t + t2 - 0.5 * t3);
        w1 = (float)(1.0 - 2.5 * t2 + 1.5 * t3);
        w2 = (float)(0.5 * t + 2.0 * t2 - 1.5 * t3);
        w3 = (float)(-0.5 * t2 + 0.5 * t3);
    }

    private static byte[] ApplyUnsharpMask(byte[] src, int w, int h, double amount)
    {
        if (w < 3 || h < 3 || amount <= 0.01)
            return src;

        var dst = new byte[w * h];
        // Copy outer 1px border untouched.
        Buffer.BlockCopy(src, 0, dst, 0, w);
        Buffer.BlockCopy(src, (h - 1) * w, dst, (h - 1) * w, w);
        for (int y = 1; y < h - 1; y++)
        {
            dst[y * w] = src[y * w];
            dst[y * w + w - 1] = src[y * w + w - 1];
        }

        float amt = (float)amount;
        for (int y = 1; y < h - 1; y++)
        {
            int rowPrev = (y - 1) * w;
            int row = y * w;
            int rowNext = (y + 1) * w;
            for (int x = 1; x < w - 1; x++)
            {
                // 3x3 Gaussian blur kernel [1 2 1; 2 4 2; 1 2 1] / 16
                int blur = (
                    src[rowPrev + x - 1] + (src[rowPrev + x] << 1) + src[rowPrev + x + 1] +
                    (src[row + x - 1] << 1) + (src[row + x] << 2) + (src[row + x + 1] << 1) +
                    src[rowNext + x - 1] + (src[rowNext + x] << 1) + src[rowNext + x + 1] + 8) >> 4;
                int c = src[row + x];
                int sharp = (int)(c + amt * (c - blur) + 0.5f);
                dst[row + x] = (byte)Math.Clamp(sharp, 0, 255);
            }
        }
        return dst;
    }
}
