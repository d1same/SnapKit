using System.IO;
using System.Printing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SnapKit;

internal static class ImageFile
{
    public static bool Copy(BitmapSource image)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1)
            return false;

        try
        {
            BitmapSource bgra = image.Format == PixelFormats.Bgra32
                ? image
                : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            int width = bgra.PixelWidth;
            int height = bgra.PixelHeight;
            int stride = width * 4;
            var pixels = new byte[stride * height];
            bgra.CopyPixels(pixels, stride, 0);

            byte[] dib = DibImage.FromTopDownBgra(pixels, width, height, stride);

            using var png = new MemoryStream(Math.Min(256 * 1024, Math.Max(4096, width * height / 8)));
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            encoder.Save(png);
            ArraySegment<byte> pngSpan = png.TryGetBuffer(out var seg)
                ? seg
                : new ArraySegment<byte>(png.ToArray());

            return SetClipboard(dib, pngSpan);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>
    /// Reads an image from the clipboard into a detached, frozen BGRA32 <see cref="BitmapSource"/>
    /// so no unmanaged GDI HBITMAP or clipboard COM object is ever retained by the caller.
    /// </summary>
    public static BitmapSource? TryReadClipboardImage()
    {
        try
        {
            // Prefer raw PNG stream when present (preserves exact pixels & avoids DIB stride/alpha quirks).
            if (Clipboard.ContainsData("PNG") && Clipboard.GetData("PNG") is Stream pngStream)
            {
                using (pngStream)
                {
                    if (pngStream.CanSeek)
                        pngStream.Position = 0;
                    var img = new BitmapImage();
                    img.BeginInit();
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    img.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    img.StreamSource = pngStream;
                    img.EndInit();
                    img.Freeze();
                    if (img.PixelWidth >= 1 && img.PixelHeight >= 1)
                        return img;
                }
            }

            if (Clipboard.ContainsImage())
            {
                var raw = Clipboard.GetImage();
                if (raw != null && raw.PixelWidth >= 1 && raw.PixelHeight >= 1)
                {
                    // Detach from WPF's InteropBitmap / GDI HBITMAP immediately into managed BGRA32 pixels.
                    var buffer = BitmapConvert.ToPixelBuffer(raw);
                    return BitmapConvert.ToBitmapSource(buffer, clonePixels: false);
                }
            }
        }
        catch
        {
            // Clipboard may be locked by another process or contain an unsupported bitmap format.
        }
        return null;
    }

    private static int _busy;

    /// <summary>
    /// Another program (Remote Desktop, Office, a clipboard manager) can hold the clipboard
    /// for a moment. OpenClipboard then returns CLIPBRD_E_CANT_OPEN. Wait and pump so that
    /// program can let go, then try again. A hard sleep on this thread keeps the lock.
    /// </summary>
    private static bool SetClipboard(byte[] dib, ArraySegment<byte> png)
    {
        uint pngFormat = RegisterClipboardFormat("PNG");
        IntPtr dibMem = Alloc(dib, 0, dib.Length);
        IntPtr pngMem = pngFormat == 0 || png.Array == null ? IntPtr.Zero : Alloc(png.Array, png.Offset, png.Count);
        if (dibMem == IntPtr.Zero)
        {
            Free(pngMem);
            return false;
        }

        var dispatcher = Dispatcher.CurrentDispatcher;
        try
        {
            for (int attempt = 0; attempt < 15; attempt++)
            {
                if (OpenClipboard(IntPtr.Zero))
                {
                    try
                    {
                        if (EmptyClipboard() && SetClipboardData(CfDib, dibMem) != IntPtr.Zero)
                        {
                            dibMem = IntPtr.Zero;
                            if (pngMem != IntPtr.Zero && SetClipboardData(pngFormat, pngMem) != IntPtr.Zero)
                                pngMem = IntPtr.Zero;
                            return true;
                        }
                    }
                    finally
                    {
                        CloseClipboard();
                    }
                }

                if (attempt < 14)
                    Pump(dispatcher, 100);
            }
        }
        finally
        {
            Free(dibMem);
            Free(pngMem);
        }

        return false;
    }

    private static IntPtr Alloc(byte[] bytes, int offset, int count)
    {
        IntPtr handle = GlobalAlloc(GmemMoveable, (nuint)count);
        if (handle == IntPtr.Zero)
            return IntPtr.Zero;
        IntPtr locked = GlobalLock(handle);
        if (locked == IntPtr.Zero)
        {
            GlobalFree(handle);
            return IntPtr.Zero;
        }

        Marshal.Copy(bytes, offset, locked, count);
        GlobalUnlock(handle);
        return handle;
    }

    private static void Free(IntPtr handle)
    {
        if (handle != IntPtr.Zero)
            GlobalFree(handle);
    }

    private static void Pump(Dispatcher dispatcher, int milliseconds)
    {
        if (dispatcher.HasShutdownStarted)
        {
            Thread.Sleep(milliseconds);
            return;
        }

        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(milliseconds)
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private const uint CfDib = 8;
    private const uint GmemMoveable = 0x0002;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr owner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint format, IntPtr memory);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint flags, nuint bytes);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalLock(IntPtr memory);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalUnlock(IntPtr memory);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalFree(IntPtr memory);

    public static bool Save(BitmapSource image, Window owner)
    {
        try { System.Windows.Input.Mouse.Capture(null); } catch { /* ignore */ }
        using var pauseClickAway = ClickAway.Pause(owner);
        using var suspendTopmost = WindowChrome.SuspendTopmost(owner);
        bool saved = false;
        try
        {
            string initialDir = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Save capture",
                Filter = "PNG image|*.png|JPEG image|*.jpg",
                FileName = $"{Brand.Name}-{DateTime.Now:yyyyMMdd-HHmmss}.png",
                InitialDirectory = Directory.Exists(initialDir) ? initialDir : "",
                AddExtension = true,
                OverwritePrompt = true
            };

            // Passing a WS_EX_LAYERED transparent borderless owner can bury the Win32 IFileSaveDialog
            // behind other windows or fullscreen overlays; show it top-level for transparent windows.
            bool? result = owner.AllowsTransparency
                ? dialog.ShowDialog()
                : dialog.ShowDialog(owner);
            if (result != true)
                return false;

            using var stream = File.Create(dialog.FileName);
            BitmapEncoder encoder = dialog.FilterIndex == 2
                ? new JpegBitmapEncoder { QualityLevel = 92 }
                : new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            encoder.Save(stream);
            saved = true;
            return true;
        }
        finally
        {
            if (!saved && owner.IsVisible)
            {
                owner.Dispatcher.BeginInvoke(() =>
                {
                    try { owner.Activate(); } catch { /* closed */ }
                }, DispatcherPriority.Input);
            }
        }
    }

    public static bool Print(BitmapSource image, Window owner, string? jobTitle = null)
    {
        try { System.Windows.Input.Mouse.Capture(null); } catch { /* ignore */ }
        using var pauseClickAway = ClickAway.Pause(owner);
        using var suspendTopmost = WindowChrome.SuspendTopmost(owner);
        try
        {
            var dialog = new PrintDialog();
            // Suggest landscape automatically for wide captures (user can still override in dialog).
            if (image.PixelWidth > image.PixelHeight * 1.15)
            {
                try
                {
                    if (dialog.PrintTicket != null)
                        dialog.PrintTicket.PageOrientation = PageOrientation.Landscape;
                }
                catch
                {
                    // Some virtual/network printers disallow modifying PrintTicket before selection.
                }
            }

            if (dialog.ShowDialog() != true)
                return false;

            double pageW = Math.Max(100, dialog.PrintableAreaWidth);
            double pageH = Math.Max(100, dialog.PrintableAreaHeight);
            var slices = PrintLayout.Paginate(image.PixelWidth, image.PixelHeight, pageW, pageH, margin: 36.0);
            if (slices.Count == 0)
                return false;

            string title = string.IsNullOrWhiteSpace(jobTitle)
                ? $"{Brand.Name} {DateTime.Now:yyyy-MM-dd HH:mm}"
                : jobTitle.Trim();

            var paginator = new BitmapPaginator(image, slices, new Size(pageW, pageH));
            dialog.PrintDocument(paginator, title);
            return true;
        }
        finally
        {
            if (owner.IsVisible)
            {
                owner.Dispatcher.BeginInvoke(() =>
                {
                    try { owner.Activate(); } catch { /* closed */ }
                }, DispatcherPriority.Input);
            }
        }
    }

    private sealed class BitmapPaginator : DocumentPaginator
    {
        private readonly BitmapSource _source;
        private readonly IReadOnlyList<PrintPageSlice> _slices;
        private Size _pageSize;

        public BitmapPaginator(BitmapSource source, IReadOnlyList<PrintPageSlice> slices, Size pageSize)
        {
            _source = source;
            _slices = slices;
            _pageSize = pageSize;
        }

        public override bool IsPageCountValid => true;
        public override int PageCount => _slices.Count;
        public override Size PageSize { get => _pageSize; set => _pageSize = value; }
        public override IDocumentPaginatorSource? Source => null;

        public override DocumentPage GetPage(int pageNumber)
        {
            var slice = _slices[pageNumber];
            BitmapSource pageBitmap = slice.SourceY == 0 && slice.SourceHeight == _source.PixelHeight
                ? _source
                : new CroppedBitmap(_source, new Int32Rect(0, slice.SourceY, _source.PixelWidth, slice.SourceHeight));

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, _pageSize.Width, _pageSize.Height));
                RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
                dc.DrawImage(pageBitmap, new Rect(slice.DestX, slice.DestY, slice.DestWidth, slice.DestHeight));
            }
            return new DocumentPage(visual, _pageSize, new Rect(_pageSize), new Rect(_pageSize));
        }
    }

    public static string DefaultQuickSaveFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), Brand.Name);

    public static string ResolveQuickSaveFolder(string? customFolder) =>
        string.IsNullOrWhiteSpace(customFolder) ? DefaultQuickSaveFolder : customFolder.Trim();

    public static string QuickSave(BitmapSource image, string? customFolder = null)
    {
        string folder = ResolveQuickSaveFolder(customFolder);
        Directory.CreateDirectory(folder);
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string path = Path.Combine(folder, $"{Brand.Name}-{stamp}.png");
        for (int n = 2; File.Exists(path); n++)
            path = Path.Combine(folder, $"{Brand.Name}-{stamp}-{n}.png");

        using var stream = File.Create(path);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(stream);
        return path;
    }

    public static bool CopyFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;

        var dispatcher = Dispatcher.CurrentDispatcher;
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                var files = new System.Collections.Specialized.StringCollection { Path.GetFullPath(filePath) };
                Clipboard.SetFileDropList(files);
                return true;
            }
            catch
            {
                if (attempt < 9)
                    Pump(dispatcher, 80);
            }
        }
        return false;
    }

    public static string QuickSaveFile(string sourcePath, RecordingFormat format, string? customFolder = null)
    {
        string folder = ResolveQuickSaveFolder(customFolder);
        Directory.CreateDirectory(folder);
        string ext = format == RecordingFormat.Gif ? ".gif" : ".mp4";
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string path = Path.Combine(folder, $"{Brand.Name}-{stamp}{ext}");
        for (int n = 2; File.Exists(path); n++)
            path = Path.Combine(folder, $"{Brand.Name}-{stamp}-{n}{ext}");

        File.Copy(sourcePath, path, overwrite: false);
        return path;
    }

    public static string? SaveMedia(string sourcePath, RecordingFormat format, Window owner)
    {
        try { System.Windows.Input.Mouse.Capture(null); } catch { /* ignore */ }
        using var pauseClickAway = ClickAway.Pause(owner);
        using var suspendTopmost = WindowChrome.SuspendTopmost(owner);
        try
        {
            string ext = format == RecordingFormat.Gif ? ".gif" : ".mp4";
            string filter = format == RecordingFormat.Gif
                ? "Animated GIF|*.gif"
                : "MP4 Video|*.mp4";
            string initialDir = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            if (!Directory.Exists(initialDir))
                initialDir = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = format == RecordingFormat.Gif ? "Save GIF recording" : "Save MP4 recording",
                Filter = filter,
                FileName = $"{Brand.Name}-{DateTime.Now:yyyyMMdd-HHmmss}{ext}",
                InitialDirectory = Directory.Exists(initialDir) ? initialDir : "",
                AddExtension = true,
                OverwritePrompt = true
            };

            bool? result = owner.AllowsTransparency
                ? dialog.ShowDialog()
                : dialog.ShowDialog(owner);
            if (result != true)
                return null;

            File.Copy(sourcePath, dialog.FileName, overwrite: true);
            return dialog.FileName;
        }
        finally
        {
            if (owner.IsVisible)
            {
                owner.Dispatcher.BeginInvoke(() =>
                {
                    try { owner.Activate(); } catch { /* closed */ }
                }, DispatcherPriority.Input);
            }
        }
    }
}
