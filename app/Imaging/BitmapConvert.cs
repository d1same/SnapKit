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
}
