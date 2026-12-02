using System.Text;

namespace SnapKit;

internal sealed class SnapTarget
{
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public string Kind { get; init; } = "";
    public string Detail { get; init; } = "";
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public string Line => string.IsNullOrWhiteSpace(Detail) || string.Equals(Detail, Kind, StringComparison.Ordinal)
        ? Kind
        : Kind + "   ·   " + Detail;
}

/// <summary>
/// Immutable Z-ordered snapshot of visible top-level windows and their content panes captured once
/// when an overlay opens. Enables microsecond in-memory hit-testing during MouseMove with zero
/// Win32 EnumWindows or cross-process DWM IPC calls.
/// </summary>
internal sealed class WindowSnapshot
{
    internal sealed class Entry
    {
        public TopWindow Window { get; init; } = null!;
        public List<ChildEntry> Children { get; init; } = new();
    }

    internal sealed class ChildEntry
    {
        public NativeMethods.Rect Bounds { get; init; }
        public string ClassName { get; init; } = "";
    }

    private readonly List<Entry> _entries;

    internal WindowSnapshot(List<Entry> entries) => _entries = entries;

    public TopWindow? TopWindowAt(int x, int y)
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            var b = _entries[i].Window.Bounds;
            if (x >= b.Left && x < b.Right && y >= b.Top && y < b.Bottom)
                return _entries[i].Window;
        }
        return null;
    }

    public IReadOnlyList<SnapTarget> SnapTargetsAt(int x, int y, MonitorInfo monitor)
    {
        Entry? hit = null;
        for (int i = 0; i < _entries.Count; i++)
        {
            var b = _entries[i].Window.Bounds;
            if (x >= b.Left && x < b.Right && y >= b.Top && y < b.Bottom)
            {
                hit = _entries[i];
                break;
            }
        }
        return SnapFinder.BuildTargets(hit, x, y, monitor);
    }
}

/// <summary>
/// Targets under the cursor, from the tightest pane up to the whole monitor.
/// Win32 windows only: a browser content window is "this tab", the frame is the browser,
/// an Explorer view is the folder, and the monitor is always the last choice.
/// </summary>
internal static class SnapFinder
{
    /// <summary>
    /// Captures all visible Z-ordered top-level windows and their content panes once for a frozen overlay.
    /// </summary>
    public static WindowSnapshot CaptureSnapshot()
    {
        var entries = new List<WindowSnapshot.Entry>();
        uint self = (uint)Environment.ProcessId;
        var classBuf = new StringBuilder(256);

        NativeMethods.EnumWindowsProc callback = (hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
                return true;
            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == self)
                return true;

            var style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GwlExStyle).ToInt64();
            if ((style & NativeMethods.WsExToolWindow) != 0)
                return true;

            classBuf.Clear();
            NativeMethods.GetClassName(hwnd, classBuf, classBuf.Capacity);
            string cls = classBuf.ToString();
            if (WindowFinder.IsExcludedClass(cls))
                return true;

            int cloaked = 0;
            NativeMethods.DwmGetWindowAttributeInt(hwnd, NativeMethods.DwmwaCloaked, out cloaked, sizeof(int));
            if (cloaked != 0)
                return true;

            var bounds = WindowFinder.GetBounds(hwnd);
            if (bounds.Width < 16 || bounds.Height < 16)
                return true;

            var top = new TopWindow
            {
                Handle = hwnd,
                Bounds = bounds,
                Title = WindowFinder.ReadTitle(hwnd),
                ClassName = cls
            };

            var children = CaptureContentChildren(top);
            entries.Add(new WindowSnapshot.Entry { Window = top, Children = children });
            return true;
        };

        NativeMethods.EnumWindows(callback, IntPtr.Zero);
        return new WindowSnapshot(entries);
    }

    public static IReadOnlyList<SnapTarget> At(int x, int y, MonitorInfo monitor)
    {
        var window = WindowFinder.At(x, y);
        WindowSnapshot.Entry? entry = window == null
            ? null
            : new WindowSnapshot.Entry { Window = window, Children = CaptureContentChildren(window) };
        return BuildTargets(entry, x, y, monitor);
    }

    internal static IReadOnlyList<SnapTarget> BuildTargets(WindowSnapshot.Entry? entry, int x, int y, MonitorInfo monitor)
    {
        var found = new List<SnapTarget>(4);
        if (entry != null)
        {
            var window = entry.Window;
            string cls = window.ClassName;
            string title = Short(window.Title);

            WindowSnapshot.ChildEntry? bestChild = null;
            long bestArea = -1;
            for (int i = 0; i < entry.Children.Count; i++)
            {
                var child = entry.Children[i];
                var cb = child.Bounds;
                if (x < cb.Left || x >= cb.Right || y < cb.Top || y >= cb.Bottom)
                    continue;
                long area = (long)cb.Width * cb.Height;
                if (area > bestArea)
                {
                    bestArea = area;
                    bestChild = child;
                }
            }

            if (bestChild != null)
            {
                var local = Clip(bestChild.Bounds, monitor);
                if (local.Width >= 80 && local.Height >= 60 && ClearlyInside(local, window.Bounds))
                    AddDistinct(found, local, LabelChild(bestChild.ClassName, cls), title);
            }

            var frame = Clip(window.Bounds, monitor);
            if (frame.Width >= 16 && frame.Height >= 16)
                AddDistinct(found, frame, LabelWindow(cls, window.Title), title);
        }

        AddDistinct(found, new NativeMethods.Rect
        {
            Left = monitor.X,
            Top = monitor.Y,
            Right = monitor.Right,
            Bottom = monitor.Bottom
        }, "Entire screen", "", force: true);

        return found;
    }

    private static List<WindowSnapshot.ChildEntry> CaptureContentChildren(TopWindow window)
    {
        var list = new List<WindowSnapshot.ChildEntry>();
        bool explorer = IsExplorer(window.ClassName);
        var classBuf = new StringBuilder(256);

        NativeMethods.EnumWindowsProc callback = (hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd))
                return true;
            classBuf.Clear();
            NativeMethods.GetClassName(hwnd, classBuf, classBuf.Capacity);
            string cls = classBuf.ToString();
            if (cls == "DirectUIHWND" && !explorer)
                return true;
            if (!IsContentClass(cls))
                return true;
            // Child HWNDs do not have DWM extended frame bounds; GetWindowRect avoids cross-process DWM IPC.
            NativeMethods.GetWindowRect(hwnd, out var bounds);
            if (bounds.Width < 80 || bounds.Height < 60)
                return true;
            if (!ClearlyInside(bounds, window.Bounds))
                return true;
            list.Add(new WindowSnapshot.ChildEntry { Bounds = bounds, ClassName = cls });
            return true;
        };

        NativeMethods.EnumChildWindows(window.Handle, callback, IntPtr.Zero);
        return list;
    }

    private static void AddDistinct(List<SnapTarget> list, NativeMethods.Rect rect, string kind, string detail, bool force = false)
    {
        if (!force)
        {
            foreach (var existing in list)
            {
                if (Math.Abs(existing.X - rect.Left) <= 12 && Math.Abs(existing.Y - rect.Top) <= 12
                    && Math.Abs(existing.Right - rect.Right) <= 12 && Math.Abs(existing.Bottom - rect.Bottom) <= 12)
                    return;
            }
        }

        if (list.Count >= 6)
            return;
        list.Add(new SnapTarget
        {
            X = rect.Left,
            Y = rect.Top,
            Width = rect.Width,
            Height = rect.Height,
            Kind = kind,
            Detail = detail
        });
    }

    private static bool ClearlyInside(NativeMethods.Rect inner, NativeMethods.Rect outer)
    {
        return inner.Left >= outer.Left + 24 || inner.Top >= outer.Top + 24
            || inner.Right <= outer.Right - 24 || inner.Bottom <= outer.Bottom - 24;
    }

    private static bool IsContentClass(string cls) => cls is
        "Chrome_RenderWidgetHostHWND" or
        "MozillaCompositorWindowClass" or
        "SHELLDLL_DefView" or
        "SysListView32" or
        "DirectUIHWND";

    private static NativeMethods.Rect Clip(NativeMethods.Rect rect, MonitorInfo monitor)
    {
        int left = Math.Max(rect.Left, monitor.X);
        int top = Math.Max(rect.Top, monitor.Y);
        int right = Math.Min(rect.Right, monitor.Right);
        int bottom = Math.Min(rect.Bottom, monitor.Bottom);
        return new NativeMethods.Rect { Left = left, Top = top, Right = Math.Max(left, right), Bottom = Math.Max(top, bottom) };
    }

    private static string LabelChild(string childClass, string windowClass)
    {
        if (childClass is "Chrome_RenderWidgetHostHWND" or "MozillaCompositorWindowClass")
            return "This tab";
        if (IsExplorer(windowClass) && childClass is "SHELLDLL_DefView" or "DirectUIHWND" or "SysListView32")
            return "This folder";
        return "This pane";
    }

    private static string LabelWindow(string cls, string title)
    {
        if (cls is "Chrome_WidgetWin_1" or "Chrome_WidgetWin_0" or "MozillaWindowClass")
            return "Browser window";
        if (IsExplorer(cls))
            return "File Explorer";
        if (cls == "ApplicationFrameWindow" && LooksLikeBrowser(title))
            return "Browser window";
        return "This window";
    }

    private static bool IsExplorer(string cls) => cls is "CabinetWClass" or "ExploreWClass";

    private static bool LooksLikeBrowser(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return false;
        return title.Contains("Edge", StringComparison.OrdinalIgnoreCase)
            || title.Contains("Chrome", StringComparison.OrdinalIgnoreCase)
            || title.Contains("Firefox", StringComparison.OrdinalIgnoreCase)
            || title.Contains("Brave", StringComparison.OrdinalIgnoreCase);
    }

    private static string Short(string value)
    {
        value = value.Trim();
        return value.Length <= 48 ? value : value[..45] + "…";
    }
}
