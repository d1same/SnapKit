using System.Runtime.InteropServices;

namespace SnapKit;

/// <summary>
/// Reusable GDI screen-capture session that keeps one screen DC, one memory DC, one 32-bit DIBSection,
/// and one managed pixel buffer alive across frames — eliminating 250–500 MB/s LOH churn and GDI handle
/// thrashing during 30–60 FPS video/GIF recording.
/// </summary>
internal sealed class ScreenCaptureSession : IDisposable
{
    private readonly int _width;
    private readonly int _height;
    private readonly IntPtr _screen;
    private readonly IntPtr _memory;
    private readonly IntPtr _bitmap;
    private readonly IntPtr _previous;
    private readonly IntPtr _bits;
    private readonly byte[] _pixels;
    private readonly PixelBuffer _buffer;
    private bool _disposed;

    public ScreenCaptureSession(int width, int height)
    {
        _width = Math.Max(1, width);
        _height = Math.Max(1, height);
        long byteCount = (long)_width * _height * 4L;
        if (byteCount > Array.MaxLength)
            throw new ArgumentOutOfRangeException(nameof(width), "Capture region exceeds maximum buffer size.");

        _screen = NativeMethods.GetDC(IntPtr.Zero);
        if (_screen == IntPtr.Zero)
            throw new InvalidOperationException("Failed to acquire screen device context.");

        try
        {
            NativeMethods.SetICMMode(_screen, NativeMethods.IcmOff);
            var info = new NativeMethods.BitmapInfo
            {
                bmiHeader = new NativeMethods.BitmapInfoHeader
                {
                    Size = Marshal.SizeOf<NativeMethods.BitmapInfoHeader>(),
                    Width = _width,
                    Height = -_height,
                    Planes = 1,
                    BitCount = 32,
                    Compression = 0,
                    SizeImage = (int)byteCount
                }
            };
            _bitmap = NativeMethods.CreateDIBSection(_screen, ref info, 0, out _bits, IntPtr.Zero, 0);
            if (_bitmap == IntPtr.Zero || _bits == IntPtr.Zero)
                throw new InvalidOperationException("Failed to allocate GDI capture DIB section.");

            _memory = NativeMethods.CreateCompatibleDC(_screen);
            if (_memory == IntPtr.Zero)
                throw new InvalidOperationException("Failed to allocate compatible GDI device context.");

            _previous = NativeMethods.SelectObject(_memory, _bitmap);
            _pixels = new byte[byteCount];
            _buffer = new PixelBuffer(_width, _height, _pixels);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public PixelBuffer Capture(int x, int y)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!NativeMethods.BitBlt(_memory, 0, 0, _width, _height, _screen, x, y, NativeMethods.SrcCopy))
            throw new InvalidOperationException("Screen BitBlt failed (desktop may be locked or unavailable).");
        Marshal.Copy(_bits, _pixels, 0, _pixels.Length);
        _buffer.ForceOpaque();
        return _buffer;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_previous != IntPtr.Zero && _memory != IntPtr.Zero)
            NativeMethods.SelectObject(_memory, _previous);
        if (_bitmap != IntPtr.Zero)
            NativeMethods.DeleteObject(_bitmap);
        if (_memory != IntPtr.Zero)
            NativeMethods.DeleteDC(_memory);
        if (_screen != IntPtr.Zero)
            NativeMethods.ReleaseDC(IntPtr.Zero, _screen);
    }
}

internal static class ScreenGrabber
{
    public static PixelBuffer CaptureRect(int x, int y, int width, int height)
    {
        if (width < 1 || height < 1)
            return new PixelBuffer(1, 1);

        long byteCount = (long)width * height * 4L;
        if (byteCount > Array.MaxLength)
            throw new ArgumentOutOfRangeException(nameof(width), "Capture region exceeds maximum buffer size.");

        IntPtr screen = NativeMethods.GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero)
            throw new InvalidOperationException("Failed to acquire screen device context.");

        try
        {
            return CaptureRectWithDc(screen, x, y, width, height, (int)byteCount);
        }
        finally
        {
            NativeMethods.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    private static PixelBuffer CaptureRectWithDc(IntPtr screen, int x, int y, int width, int height, int byteCount)
    {
        IntPtr memory = IntPtr.Zero;
        IntPtr bitmap = IntPtr.Zero;
        IntPtr previous = IntPtr.Zero;
        try
        {
            NativeMethods.SetICMMode(screen, NativeMethods.IcmOff);
            var info = new NativeMethods.BitmapInfo
            {
                bmiHeader = new NativeMethods.BitmapInfoHeader
                {
                    Size = Marshal.SizeOf<NativeMethods.BitmapInfoHeader>(),
                    Width = width,
                    Height = -height,
                    Planes = 1,
                    BitCount = 32,
                    Compression = 0,
                    SizeImage = byteCount
                }
            };
            bitmap = NativeMethods.CreateDIBSection(screen, ref info, 0, out var bits, IntPtr.Zero, 0);
            var pixels = new byte[byteCount];
            memory = NativeMethods.CreateCompatibleDC(screen);
            if (memory == IntPtr.Zero)
                throw new InvalidOperationException("Failed to create compatible device context.");

            if (bitmap != IntPtr.Zero && bits != IntPtr.Zero)
            {
                previous = NativeMethods.SelectObject(memory, bitmap);
                if (!NativeMethods.BitBlt(memory, 0, 0, width, height, screen, x, y, NativeMethods.SrcCopy))
                    throw new InvalidOperationException("Screen BitBlt failed.");
                Marshal.Copy(bits, pixels, 0, pixels.Length);
            }
            else
            {
                // Avoid leaking a partial HBITMAP if CreateDIBSection returned a handle with null bits.
                if (bitmap != IntPtr.Zero)
                {
                    NativeMethods.DeleteObject(bitmap);
                    bitmap = IntPtr.Zero;
                }
                bitmap = NativeMethods.CreateCompatibleBitmap(screen, width, height);
                if (bitmap == IntPtr.Zero)
                    throw new InvalidOperationException("Failed to allocate compatible screen bitmap.");
                previous = NativeMethods.SelectObject(memory, bitmap);
                if (!NativeMethods.BitBlt(memory, 0, 0, width, height, screen, x, y, NativeMethods.SrcCopy))
                    throw new InvalidOperationException("Screen BitBlt failed.");
                NativeMethods.SelectObject(memory, previous);
                previous = IntPtr.Zero;
                if (NativeMethods.GetDIBits(screen, bitmap, 0, (uint)height, pixels, ref info, 0) == 0)
                    throw new InvalidOperationException("GetDIBits failed while capturing screen.");
            }

            var buffer = new PixelBuffer(width, height, pixels);
            buffer.ForceOpaque();
            return buffer;
        }
        finally
        {
            if (previous != IntPtr.Zero && memory != IntPtr.Zero)
                NativeMethods.SelectObject(memory, previous);
            if (bitmap != IntPtr.Zero)
                NativeMethods.DeleteObject(bitmap);
            if (memory != IntPtr.Zero)
                NativeMethods.DeleteDC(memory);
        }
    }

    public static IReadOnlyList<MonitorShot> CaptureAll()
    {
        var monitors = MonitorQuery.All();
        if (monitors.Count == 0)
            return Array.Empty<MonitorShot>();

        // Capture each monitor directly using a single shared screen DC — avoids capturing
        // huge empty dead-space on staggered multi-monitor layouts and avoids a 2nd LOH crop copy.
        IntPtr screen = NativeMethods.GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero)
            throw new InvalidOperationException("Failed to acquire screen device context.");

        try
        {
            var shots = new List<MonitorShot>(monitors.Count);
            foreach (var monitor in monitors)
            {
                int w = Math.Max(1, monitor.Width);
                int h = Math.Max(1, monitor.Height);
                long byteCount = (long)w * h * 4L;
                if (byteCount > Array.MaxLength)
                    continue;
                var pixels = CaptureRectWithDc(screen, monitor.X, monitor.Y, w, h, (int)byteCount);
                shots.Add(new MonitorShot(monitor, pixels));
            }
            return shots;
        }
        finally
        {
            NativeMethods.ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
