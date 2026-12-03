using System.Windows.Media.Imaging;

namespace SnapKit;

/// <summary>
/// Stores a recent capture as compact PNG bytes (~15x–80x smaller than raw BGRA32)
/// so keeping 10 recent 4K or scrolling captures idle in the tray uses only a few megabytes
/// instead of 300–650+ MB on the Large Object Heap.
/// </summary>
internal sealed class RecentCapture
{
    private byte[] _pngBytes;

    public RecentCapture(PixelBuffer image)
    {
        Id = Guid.NewGuid();
        Created = DateTime.Now;
        Width = image.Width;
        Height = image.Height;
        _pngBytes = BitmapConvert.EncodePng(image);
    }

    public RecentCapture(BitmapSource image)
    {
        Id = Guid.NewGuid();
        Created = DateTime.Now;
        Width = image.PixelWidth;
        Height = image.PixelHeight;
        _pngBytes = BitmapConvert.EncodePng(image);
    }

    public Guid Id { get; }
    public DateTime Created { get; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public int CompressedBytes => _pngBytes.Length;
    public string Label => $"{Created:h:mm:ss tt}   ·   {Width}×{Height}";

    public void Replace(PixelBuffer image)
    {
        Width = image.Width;
        Height = image.Height;
        _pngBytes = BitmapConvert.EncodePng(image);
    }

    public void Replace(BitmapSource image)
    {
        Width = image.PixelWidth;
        Height = image.PixelHeight;
        _pngBytes = BitmapConvert.EncodePng(image);
    }

    public PixelBuffer DecodePixelBuffer() => BitmapConvert.DecodePngToPixelBuffer(_pngBytes);

    public BitmapSource DecodeBitmapSource(int maxDecodeWidth = 0) =>
        BitmapConvert.DecodePngToBitmapSource(_pngBytes, maxDecodeWidth);
}

internal sealed class RecentCaptures
{
    public const int Max = 10;
    public const long MaxTotalCompressedBytes = 24L * 1024 * 1024; // 24 MB ceiling across all recent entries

    private readonly List<RecentCapture> _items = new();

    public IReadOnlyList<RecentCapture> Items => _items;

    public RecentCapture Add(PixelBuffer image)
    {
        var item = new RecentCapture(image);
        InsertAndEnforceBudget(item);
        return item;
    }

    public RecentCapture Add(BitmapSource image)
    {
        var item = new RecentCapture(image);
        InsertAndEnforceBudget(item);
        return item;
    }

    public void Update(RecentCapture item, PixelBuffer image)
    {
        item.Replace(image);
        _items.Remove(item);
        InsertAndEnforceBudget(item);
    }

    public void Update(RecentCapture item, BitmapSource image)
    {
        item.Replace(image);
        _items.Remove(item);
        InsertAndEnforceBudget(item);
    }

    public RecentCapture? Find(Guid id)
    {
        for (int i = 0; i < _items.Count; i++)
        {
            if (_items[i].Id == id)
                return _items[i];
        }
        return null;
    }

    public void Clear()
    {
        _items.Clear();
        MemoryTrimmer.ScheduleIdleTrim(1000);
    }

    private void InsertAndEnforceBudget(RecentCapture item)
    {
        _items.Insert(0, item);
        while (_items.Count > Max)
            _items.RemoveAt(_items.Count - 1);

        // Always keep at least the newest 2 items, but trim older entries if compressed total exceeds budget.
        long total = 0;
        for (int i = 0; i < _items.Count; i++)
            total += _items[i].CompressedBytes;

        while (_items.Count > 2 && total > MaxTotalCompressedBytes)
        {
            total -= _items[^1].CompressedBytes;
            _items.RemoveAt(_items.Count - 1);
        }
    }
}
