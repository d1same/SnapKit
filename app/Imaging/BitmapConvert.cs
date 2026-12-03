using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SnapKit;

internal static class BitmapConvert
{
    public static BitmapSource ToBitmapSource(PixelBuffer buffer, bool clonePixels = true)
    {
        byte[] data = buffer.Pixels;
        if (clonePixels)
        {
            data = new byte[buffer.Width * buffer.Height * 4];
            Buffer.BlockCopy(buffer.Pixels, 0, data, 0, data.Length);
        }
        var source = BitmapSource.Create(
            buffer.Width,
            buffer.Height,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            data,
            buffer.Stride);
        source.Freeze();
        return source;
    }

    /// <summary>
    /// Copies pixels out of a <see cref="RenderTargetBitmap"/> into a detached frozen BGRA32
    /// <see cref="BitmapSource"/> and immediately clears the RTB so its unmanaged DirectX/MilCore
    /// surface is never retained by downstream consumers or <see cref="FormatConvertedBitmap"/> wrappers.
    /// </summary>
    public static BitmapSource DetachRenderTarget(RenderTargetBitmap rtb)
    {
        int width = Math.Max(1, rtb.PixelWidth);
        int height = Math.Max(1, rtb.PixelHeight);
        int stride = width * 4;
        var pixels = new byte[stride * height];
        var converted = new FormatConvertedBitmap(rtb, PixelFormats.Bgra32, null, 0);
        converted.CopyPixels(pixels, stride, 0);
        rtb.Clear();
        var detached = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        detached.Freeze();
        return detached;
    }

    public static PixelBuffer ToPixelBuffer(BitmapSource source)
    {
        BitmapSource bgra = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int width = bgra.PixelWidth;
        int height = bgra.PixelHeight;
        var pixels = new byte[width * height * 4];
        bgra.CopyPixels(pixels, width * 4, 0);
        var buffer = new PixelBuffer(width, height, pixels);
        buffer.ForceOpaque();
        return buffer;
    }

    public static byte[] EncodePng(PixelBuffer buffer)
    {
        var bmp = ToBitmapSource(buffer, clonePixels: false);
        return EncodePng(bmp);
    }

    public static byte[] EncodePng(BitmapSource source)
    {
        using var ms = new MemoryStream(Math.Min(256 * 1024, Math.Max(4096, source.PixelWidth * source.PixelHeight / 8)));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        encoder.Save(ms);
        return ms.ToArray();
    }

    public static BitmapSource DecodePngToBitmapSource(byte[] pngBytes, int maxDecodeWidth = 0)
    {
        using var ms = new MemoryStream(pngBytes, writable: false);
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        if (maxDecodeWidth > 0)
            img.DecodePixelWidth = maxDecodeWidth;
        img.StreamSource = ms;
        img.EndInit();
        img.Freeze();
        return img;
    }

    public static PixelBuffer DecodePngToPixelBuffer(byte[] pngBytes) =>
        ToPixelBuffer(DecodePngToBitmapSource(pngBytes));
}
