using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SnapKit;

internal enum OverlayMode
{
    Area,
    Window,
    FullScreen,
    ScrollPick
}

internal enum OverlayPurpose
{
    Edit,
    Ocr,
    Scroll,
    RecordVideo,
    RecordGif
}

internal sealed class CapturePick
{
    public PixelBuffer? Image { get; init; }
    public int ScreenX { get; init; }
    public int ScreenY { get; init; }
    public MonitorInfo? Monitor { get; init; }
    public IntPtr WindowHandle { get; init; }
    public string WindowTitle { get; init; } = "";
}

internal sealed class OverlaySession
{
    private readonly List<OverlayWindow> _windows = new();
    private bool _done;

    public OverlaySession(IReadOnlyList<MonitorShot> shots, OverlayMode mode, OverlayPurpose purpose)
    {
        Shots = shots;
        Mode = mode;
        Purpose = purpose;
        // Snapshot Z-ordered top-level windows & content panes once while the screen is frozen.
        Snapshot = SnapFinder.CaptureSnapshot();
    }

    public IReadOnlyList<MonitorShot> Shots { get; }
    public WindowSnapshot Snapshot { get; }
    public OverlayMode Mode { get; private set; }
    public OverlayPurpose Purpose { get; }
    public bool Frozen { get; private set; }
    public bool IsDone => _done;
    public event Action<CapturePick?>? Finished;
    public event Action? Dismissed;
    public event Action? FocusEditor;
    public Func<bool> CloseOnClickAway { get; set; } = () => false;

    public void Add(OverlayWindow window) => _windows.Add(window);

    public void SetMode(OverlayMode mode)
    {
        if (Frozen || Purpose is not (OverlayPurpose.Edit or OverlayPurpose.RecordVideo or OverlayPurpose.RecordGif))
            return;
        Mode = mode;
        foreach (var window in _windows)
            window.RefreshChrome();
    }

    public void Complete(CapturePick? pick)
    {
        if (_done)
            return;
        _done = true;
        if (pick?.Image == null || Purpose != OverlayPurpose.Edit)
        {
            foreach (var window in _windows.ToList())
            {
                window.Topmost = false;
                window.ForceClose();
            }
            _windows.Clear();
        }
        else
        {
            Frozen = true;
            foreach (var window in _windows)
                window.Freeze(pick);
        }
        Finished?.Invoke(pick);
    }

    /// <summary>
    /// Hides the frozen overlay on the monitor now owned by the single-HWND InPlaceEditorWindow
    /// so there is never two-window DWM composition desync while dragging/resizing.
    /// Other monitors remain dimmed until the session closes.
    /// </summary>
    public void HideForEditor(MonitorInfo activeMonitor)
    {
        foreach (var window in _windows)
        {
            if (window.Shot.Monitor.Handle == activeMonitor.Handle)
            {
                window.Visibility = Visibility.Hidden;
                window.ReleaseBackdropTextures();
            }
        }
    }

    public void Dismiss()
    {
        if (!_done)
        {
            Complete(null);
            return;
        }
        Dismissed?.Invoke();
    }

    public void RaiseFocusEditor() => FocusEditor?.Invoke();

    public void Reframe(MonitorInfo monitor, IntRect local)
    {
        foreach (var window in _windows)
        {
            if (window.IsVisible)
                window.Reframe(monitor, local);
        }
    }

    public void CloseAll()
    {
        if (!_done)
            Complete(null);
        foreach (var window in _windows.ToList())
            window.ForceClose();
        _windows.Clear();
        Finished = null;
        Dismissed = null;
        FocusEditor = null;
        MemoryTrimmer.ScheduleIdleTrim();
    }

    public void FocusUnderCursor()
    {
        NativeMethods.GetCursorPos(out var point);
        var window = _windows.FirstOrDefault(item =>
            point.X >= item.Shot.Monitor.X && point.X < item.Shot.Monitor.Right &&
            point.Y >= item.Shot.Monitor.Y && point.Y < item.Shot.Monitor.Bottom);
        window?.Activate();
    }
}

internal sealed class OverlayWindow : Window
{
    private static readonly SolidColorBrush DimBrush = Palette.Freeze(0, 0, 0, 0x78);

    private readonly OverlaySession _session;
    private readonly Image _image = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private readonly Canvas _layer = new() { Background = Brushes.Transparent, IsHitTestVisible = false };
    private readonly Rectangle _dimTop = DimBar();
    private readonly Rectangle _dimBottom = DimBar();
    private readonly Rectangle _dimLeft = DimBar();
    private readonly Rectangle _dimRight = DimBar();
    private readonly Rectangle _selectionInk = new()
    {
        Stroke = Brushes.Black,
        StrokeThickness = 2,
        StrokeDashArray = new DoubleCollection { 5, 4 },
        StrokeDashOffset = 5,
        Fill = Brushes.Transparent,
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
        SnapsToDevicePixels = true
    };
    private readonly Rectangle _selection = new()
    {
        Stroke = Brushes.White,
        StrokeThickness = 2,
        StrokeDashArray = new DoubleCollection { 5, 4 },
        Fill = Brushes.Transparent,
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
        SnapsToDevicePixels = true
    };
    private readonly Border _sizePill;
    private readonly TextBlock _sizeText;
    private readonly Grid _loupe;
    private readonly ImageBrush _loupeBrush = new() { Stretch = Stretch.UniformToFill };
    private readonly TextBlock _loupeHex;
    private readonly TextBlock _hintText;
    private readonly Border _hint;
    private HwndSource? _hwndSource;
    private bool _dragging;
    private int _startX;
    private int _startY;
    private int _selX;
    private int _selY;
    private int _selW;
    private int _selH;
    private bool _frozen;
    private bool _closing;
    private bool _dragMoved;
    private bool _spaceMoving;
    private int _spacePrevX;
    private int _spacePrevY;
    private int _dragX;
    private int _dragY;
    private int _dragW;
    private int _dragH;
    private readonly Border _choiceHost;
    private readonly StackPanel _choiceRows = new();
    private List<SnapTarget> _snaps = new();
    private int _snapIndex;
    private bool _follow = true;
    private string? _lockedKind;
    private readonly List<Border> _choiceChips = new();
    private readonly DispatcherTimer _aimTimer;
    private readonly DispatcherTimer _dwellTimer;
    private double _showX, _showY, _showW, _showH;
    private double _goalX, _goalY, _goalW, _goalH;
    private SnapTarget? _wait;
    private int _waitIndex;
    private IntPtr _lastWindowModeHwnd;

    public OverlayWindow(OverlaySession session, MonitorShot shot)
    {
        _session = session;
        Shot = shot;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = Cursors.Cross;
        ShowActivated = false;

        _sizeText = new TextBlock { Foreground = Brushes.White, FontFamily = Palette.Font, FontSize = 12 };
        _sizePill = new Border
        {
            Background = Palette.Freeze(16, 16, 16, 0xE6),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 4, 8, 4),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            Child = _sizeText
        };
        _loupeHex = new TextBlock
        {
            Foreground = Brushes.White,
            FontFamily = Palette.Mono,
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var loupeFace = new Rectangle { Width = 140, Height = 140, Fill = _loupeBrush };
        RenderOptions.SetBitmapScalingMode(loupeFace, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetBitmapScalingMode(_loupeBrush, BitmapScalingMode.NearestNeighbor);
        var cross = new Canvas { Width = 140, Height = 140, IsHitTestVisible = false };
        cross.Children.Add(loupeFace);
        cross.Children.Add(new Line { X1 = 70, X2 = 70, Y1 = 0, Y2 = 140, Stroke = Palette.Freeze(255, 59, 48, 0xCC), StrokeThickness = 1 });
        cross.Children.Add(new Line { X1 = 0, X2 = 140, Y1 = 70, Y2 = 70, Stroke = Palette.Freeze(255, 59, 48, 0xCC), StrokeThickness = 1 });
        _loupe = new Grid
        {
            Width = 148,
            Height = 172,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        var frame = new Border
        {
            Width = 148,
            Height = 148,
            VerticalAlignment = VerticalAlignment.Top,
            Background = Brushes.Black,
            BorderBrush = Brushes.White,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = cross
        };
        _loupe.Children.Add(frame);
        _loupe.Children.Add(new Border
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = Palette.Freeze(16, 16, 16, 0xE6),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 2),
            Child = _loupeHex
        });

        _hintText = new TextBlock { Foreground = Brushes.White, FontFamily = Palette.Font, FontSize = 13 };
        _hint = new Border
        {
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 18, 0, 0),
            Background = Palette.Freeze(16, 16, 16, 0xCC),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 8, 14, 8),
            IsHitTestVisible = false,
            Child = _hintText
        };

        _choiceRows.Orientation = Orientation.Horizontal;
        _choiceRows.Margin = new Thickness(8, 0, 4, 8);
        _choiceHost = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 58, 0, 0),
            Visibility = Visibility.Collapsed,
            Background = Palette.Card,
            BorderBrush = Palette.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock
                    {
                        Text = "Click a choice    ·    F is the whole screen    ·    drag draws a box (hold Space to move)",
                        Foreground = Palette.Muted,
                        FontFamily = Palette.Font,
                        FontSize = 11,
                        Margin = new Thickness(14, 8, 14, 4),
                        HorizontalAlignment = HorizontalAlignment.Center
                    },
                    _choiceRows
                }
            }
        };
        _choiceHost.MouseLeave += (_, _) =>
        {
            if (_frozen || _dragging)
                return;
            var (x, y) = CursorLocal();
            OfferSnaps(x, y);
        };

        _aimTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        _aimTimer.Tick += (_, _) => StepAim();

        _dwellTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(90) };
        _dwellTimer.Tick += (_, _) =>
        {
            _dwellTimer.Stop();
            if (_frozen || _dragging || _wait == null)
                return;
            int idx = _waitIndex;
            _wait = null;
            if (idx >= 0 && idx < _snaps.Count)
                ShowIndex(idx, animate: true);
        };

        _layer.Children.Add(_dimTop);
        _layer.Children.Add(_dimBottom);
        _layer.Children.Add(_dimLeft);
        _layer.Children.Add(_dimRight);
        _layer.Children.Add(_selectionInk);
        _layer.Children.Add(_selection);
        _layer.Children.Add(_sizePill);
        _layer.Children.Add(_loupe);

        Content = new Grid
        {
            Children = { _image, _layer, _hint, _choiceHost }
        };

        var bitmap = BitmapConvert.ToBitmapSource(shot.Pixels, clonePixels: false);
        _image.Source = bitmap;
        _loupeBrush.ImageSource = bitmap;
        _loupeBrush.ViewboxUnits = BrushMappingMode.Absolute;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.NearestNeighbor);

        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
        LostMouseCapture += (_, _) =>
        {
            if (!_dragging)
                return;
            _dragging = false;
            _spaceMoving = false;
            Cursor = _session.Mode == OverlayMode.Area ? Cursors.Cross : Cursors.Hand;
            _loupe.Visibility = Visibility.Collapsed;
            RefreshChrome();
        };
        PreviewMouseWheel += OnWheel;
        MouseRightButtonDown += (_, _) => _session.Dismiss();
        PreviewKeyDown += OnKey;
        PreviewKeyUp += OnKeyUp;
        SizeChanged += (_, _) => Redraw();
        SourceInitialized += (_, _) =>
        {
            WindowChrome.Place(this, shot.Monitor.X, shot.Monitor.Y, shot.Monitor.Width, shot.Monitor.Height, shot.Monitor.Scale, topmost: true, activate: false);
            _hwndSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            _hwndSource?.AddHook(HitTestHook);
            RefreshChrome();
        };
        MouseLeave += (_, _) =>
        {
            if (_frozen || _dragging)
                return;
            _aimTimer.Stop();
            _dwellTimer.Stop();
            _wait = null;
            _lastWindowModeHwnd = IntPtr.Zero;
            HideSelection();
            _sizePill.Visibility = Visibility.Collapsed;
            RedrawHole(0, 0, 0, 0);
            _choiceHost.Visibility = Visibility.Collapsed;
        };
        Closing += (_, _) =>
        {
            _aimTimer.Stop();
            _dwellTimer.Stop();
            if (_closing)
                return;
            _closing = true;
            _session.Complete(null);
        };
        Closed += (_, _) =>
        {
            _aimTimer.Stop();
            _dwellTimer.Stop();
            if (_hwndSource != null)
            {
                _hwndSource.RemoveHook(HitTestHook);
                _hwndSource = null;
            }
            _image.Source = null;
            _loupeBrush.ImageSource = null;
        };
    }

    public MonitorShot Shot { get; }

    public void ReleaseBackdropTextures()
    {
        _image.Source = null;
        _loupeBrush.ImageSource = null;
    }

    private static Rectangle DimBar() => new()
    {
        Fill = DimBrush,
        IsHitTestVisible = false,
        SnapsToDevicePixels = true
    };

    public void Freeze(CapturePick? pick)
    {
        _frozen = true;
        _dragging = false;
        _spaceMoving = false;
        _aimTimer.Stop();
        _dwellTimer.Stop();
        if (IsMouseCaptured)
            ReleaseMouseCapture();
        Cursor = Cursors.Arrow;
        _loupe.Visibility = Visibility.Collapsed;
        _hint.Visibility = Visibility.Collapsed;
        _choiceHost.Visibility = Visibility.Collapsed;
        HideSelection();
        _sizePill.Visibility = Visibility.Collapsed;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            long ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GwlExStyle).ToInt64();
            ex |= NativeMethods.WsExNoActivate;
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GwlExStyle, new IntPtr(ex));
        }
        if (pick?.Image != null)
        {
            int x = pick.ScreenX - Shot.Monitor.X;
            int y = pick.ScreenY - Shot.Monitor.Y;
            if (x < Shot.Pixels.Width && y < Shot.Pixels.Height && x + pick.Image.Width > 0 && y + pick.Image.Height > 0)
            {
                UpdateHoleOnly(Math.Max(0, x), Math.Max(0, y), pick.Image.Width, pick.Image.Height);
                return;
            }
        }
        RedrawHole(0, 0, 0, 0);
    }

    public void Reframe(MonitorInfo monitor, IntRect local)
    {
        if (!_frozen)
            return;
        if (Shot.Monitor.Handle != monitor.Handle)
        {
            RedrawHole(0, 0, 0, 0);
            return;
        }
        int x = Math.Clamp(local.X, 0, Math.Max(0, Shot.Pixels.Width - 1));
        int y = Math.Clamp(local.Y, 0, Math.Max(0, Shot.Pixels.Height - 1));
        int w = Math.Clamp(local.Width, 1, Shot.Pixels.Width - x);
        int h = Math.Clamp(local.Height, 1, Shot.Pixels.Height - y);
        UpdateHoleOnly(x, y, w, h);
    }

    private IntPtr HitTestHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_frozen && msg == NativeMethods.WmMouseActivate)
        {
            handled = true;
            if (ClickAway.IsAnyPaused)
                return new IntPtr(NativeMethods.MaNoActivate);
            if (_session.CloseOnClickAway())
                _session.Dismiss();
            else
                _session.RaiseFocusEditor();
            return new IntPtr(NativeMethods.MaNoActivate);
        }
        return IntPtr.Zero;
    }

    public void ForceClose()
    {
        if (_closing)
            return;
        _closing = true;
        _aimTimer.Stop();
        _dwellTimer.Stop();
        // Ensure a forced close (e.g., Failsafe.ReleaseCovers) never leaves CaptureCoordinator._busy stuck.
        if (!_session.IsDone)
            _session.Complete(null);
        Close();
    }

    public void RefreshChrome()
    {
        string prefix = _session.Purpose switch
        {
            OverlayPurpose.RecordVideo => "Record MP4    ·    ",
            OverlayPurpose.RecordGif => "Record GIF    ·    ",
            _ => ""
        };
        _hintText.Text = _session.Mode switch
        {
            OverlayMode.Window => prefix + "Window    ·    Click the highlighted window    ·    Space changes mode    ·    Esc cancels",
            OverlayMode.FullScreen => prefix + "Full screen    ·    Click to select this monitor    ·    Space changes mode    ·    Esc cancels",
            OverlayMode.ScrollPick => "Click inside the scrollable area to capture    ·    Esc cancels",
            _ => prefix + "Drag an area or click a window/region    ·    Space changes mode    ·    Esc cancels"
        };
        Cursor = _session.Mode == OverlayMode.Area ? Cursors.Cross : Cursors.Hand;
        _lastWindowModeHwnd = IntPtr.Zero;
        if (_session.Mode != OverlayMode.Area)
            _choiceHost.Visibility = Visibility.Collapsed;
        if (_session.Mode == OverlayMode.FullScreen)
            ShowRect(0, 0, Shot.Pixels.Width, Shot.Pixels.Height, "This monitor");
        else if (!_dragging)
        {
            HideSelection();
            _sizePill.Visibility = Visibility.Collapsed;
            _loupe.Visibility = Visibility.Collapsed;
            RedrawHole(0, 0, 0, 0);
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _session.Dismiss();
            e.Handled = true;
            return;
        }
        if (_frozen)
            return;
        if (e.Key == Key.Space && _dragging)
        {
            if (_dragMoved && !_spaceMoving)
            {
                var (x, y) = CursorLocal(inclusiveEdge: true);
                _spaceMoving = true;
                _spacePrevX = x;
                _spacePrevY = y;
                Cursor = Cursors.SizeAll;
                _loupe.Visibility = Visibility.Collapsed;
                ShowRect(_dragX, _dragY, _dragW, _dragH, "Moving area");
            }
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Space && _session.Purpose is OverlayPurpose.Edit or OverlayPurpose.RecordVideo or OverlayPurpose.RecordGif)
        {
            var next = _session.Mode switch
            {
                OverlayMode.Area => OverlayMode.Window,
                OverlayMode.Window => OverlayMode.FullScreen,
                _ => OverlayMode.Area
            };
            _session.SetMode(next);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _session.Mode == OverlayMode.FullScreen)
        {
            FinishFull();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _session.Mode == OverlayMode.Window)
        {
            NativeMethods.GetCursorPos(out var cursor);
            var window = _session.Snapshot.TopWindowAt(cursor.X, cursor.Y);
            if (window != null)
                FinishWindow(window);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _session.Mode == OverlayMode.Area && _snaps.Count > 0)
        {
            CaptureSnap(_snaps[_snapIndex]);
            e.Handled = true;
        }
        else if (_session.Mode == OverlayMode.Area && e.Key is Key.Up or Key.Down)
        {
            CycleSnap(e.Key == Key.Up ? 1 : -1);
            e.Handled = true;
        }
        else if (_session.Mode == OverlayMode.Area && e.Key == Key.F)
        {
            LockKind("Entire screen");
            e.Handled = true;
        }
    }

    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && _spaceMoving)
        {
            _spaceMoving = false;
            if (_dragging && _dragMoved)
            {
                Cursor = Cursors.Cross;
                var (x, y) = CursorLocal(inclusiveEdge: true);
                ShowRect(_dragX, _dragY, _dragW, _dragH, "Hold Space to move");
                UpdateLoupe(Math.Min(x, Shot.Pixels.Width - 1), Math.Min(y, Shot.Pixels.Height - 1));
            }
            e.Handled = true;
        }
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (_frozen || _dragging || _session.Mode != OverlayMode.Area)
            return;
        e.Handled = true;
        if (_snaps.Count == 0)
        {
            var (x, y) = CursorLocal();
            OfferSnaps(x, y);
        }
        CycleSnap(e.Delta > 0 ? 1 : -1);
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_frozen)
            return;
        if (_session.Mode == OverlayMode.Area)
        {
            var (x, y) = CursorLocal(inclusiveEdge: true);
            _dragging = true;
            _dragMoved = false;
            _spaceMoving = false;
            _dwellTimer.Stop();
            _startX = x;
            _startY = y;
            CaptureMouse();
            _hint.Visibility = Visibility.Collapsed;
            return;
        }
        if (_session.Mode is OverlayMode.Window or OverlayMode.ScrollPick)
        {
            NativeMethods.GetCursorPos(out var cursor);
            var window = _session.Snapshot.TopWindowAt(cursor.X, cursor.Y);
            if (window == null)
                return;
            if (_session.Mode == OverlayMode.ScrollPick)
            {
                _session.Complete(new CapturePick
                {
                    WindowHandle = window.Handle,
                    WindowTitle = window.Title,
                    ScreenX = cursor.X,
                    ScreenY = cursor.Y
                });
                return;
            }
            FinishWindow(window);
            return;
        }
        FinishFull();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_frozen)
            return;
        if (_session.Mode == OverlayMode.Area && _dragging)
        {
            var (x, y) = CursorLocal(inclusiveEdge: true);
            if (_dragMoved && Keyboard.IsKeyDown(Key.Space))
            {
                if (!_spaceMoving)
                {
                    _spaceMoving = true;
                    _spacePrevX = x;
                    _spacePrevY = y;
                    Cursor = Cursors.SizeAll;
                    _loupe.Visibility = Visibility.Collapsed;
                }
                int dx = x - _spacePrevX;
                int dy = y - _spacePrevY;
                _spacePrevX = x;
                _spacePrevY = y;
                (_startX, _startY, _dragX, _dragY) = SelectionAdjust.MoveDuringDrag(
                    _startX, _startY, _dragX, _dragY, _dragW, _dragH, dx, dy,
                    Shot.Pixels.Width, Shot.Pixels.Height);
                ShowRect(_dragX, _dragY, _dragW, _dragH, "Moving area");
                return;
            }
            if (_spaceMoving)
            {
                _spaceMoving = false;
                Cursor = Cursors.Cross;
            }
            int w = Math.Abs(x - _startX);
            int h = Math.Abs(y - _startY);
            if (w > 10 || h > 10)
                _dragMoved = true;
            if (_dragMoved)
            {
                _aimTimer.Stop();
                _dwellTimer.Stop();
                _choiceHost.Visibility = Visibility.Collapsed;
                _dragX = Math.Min(_startX, x);
                _dragY = Math.Min(_startY, y);
                _dragW = Math.Clamp(w, 1, Shot.Pixels.Width - _dragX);
                _dragH = Math.Clamp(h, 1, Shot.Pixels.Height - _dragY);
                ShowRect(_dragX, _dragY, _dragW, _dragH, "Hold Space to move");
                UpdateLoupe(Math.Min(x, Shot.Pixels.Width - 1), Math.Min(y, Shot.Pixels.Height - 1));
            }
            return;
        }
        if (_session.Mode == OverlayMode.Area)
        {
            if (_choiceHost.IsMouseOver)
                return;
            var (x, y) = CursorLocal();
            OfferSnaps(x, y);
            return;
        }
        if (_session.Mode is OverlayMode.Window or OverlayMode.ScrollPick)
        {
            NativeMethods.GetCursorPos(out var cursor);
            var window = _session.Snapshot.TopWindowAt(cursor.X, cursor.Y);
            IntPtr hitHwnd = window?.Handle ?? IntPtr.Zero;
            if (hitHwnd == _lastWindowModeHwnd)
                return;
            _lastWindowModeHwnd = hitHwnd;
            if (window == null)
            {
                HideSelection();
                _sizePill.Visibility = Visibility.Collapsed;
                RedrawHole(0, 0, 0, 0);
                return;
            }
            var local = Intersect(window.Bounds);
            string label = string.IsNullOrWhiteSpace(window.Title) ? "Window" : window.Title;
            ShowRect(local.X, local.Y, local.Width, local.Height, label);
        }
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging)
            return;
        _dragging = false;
        _spaceMoving = false;
        Cursor = _session.Mode == OverlayMode.Area ? Cursors.Cross : Cursors.Hand;
        if (IsMouseCaptured)
            ReleaseMouseCapture();
        _loupe.Visibility = Visibility.Collapsed;
        if (_dragMoved && _dragW >= 4 && _dragH >= 4)
        {
            var crop = Shot.Pixels.Crop(_dragX, _dragY, _dragW, _dragH);
            _session.Complete(new CapturePick
            {
                Image = crop,
                ScreenX = Shot.Monitor.X + _dragX,
                ScreenY = Shot.Monitor.Y + _dragY,
                Monitor = Shot.Monitor
            });
            return;
        }
        var (upX, upY) = CursorLocal(inclusiveEdge: true);
        if (Math.Abs(upX - _startX) > 4 || Math.Abs(upY - _startY) > 4)
        {
            // Small accidental drag: reset instead of capturing the entire background window.
            RefreshChrome();
            return;
        }
        if (_snaps.Count == 0)
        {
            var (x, y) = CursorLocal();
            OfferSnaps(x, y);
        }
        if (_snapIndex >= 0 && _snapIndex < _snaps.Count)
        {
            CaptureSnap(_snaps[_snapIndex]);
            return;
        }
        RefreshChrome();
    }

    private (int X, int Y) CursorLocal(bool inclusiveEdge = false)
    {
        NativeMethods.GetCursorPos(out var point);
        int maxX = inclusiveEdge ? Shot.Pixels.Width : Math.Max(0, Shot.Pixels.Width - 1);
        int maxY = inclusiveEdge ? Shot.Pixels.Height : Math.Max(0, Shot.Pixels.Height - 1);
        return (
            Math.Clamp(point.X - Shot.Monitor.X, 0, maxX),
            Math.Clamp(point.Y - Shot.Monitor.Y, 0, maxY));
    }

    private void LockKind(string kind)
    {
        if (_snaps.Count == 0)
        {
            var (x, y) = CursorLocal();
            OfferSnaps(x, y);
        }
        _follow = kind != "Entire screen" && _snaps.Count > 0 && _snaps[0].Kind == kind;
        _lockedKind = _follow ? null : kind;
        if (_snaps.Count == 0)
            return;
        ShowIndex(IndexForKind(_snaps, kind), animate: true);
    }

    private void FinishWindow(TopWindow window)
    {
        var local = Intersect(window.Bounds);
        if (local.Width < 4 || local.Height < 4)
            return;
        _session.Complete(new CapturePick
        {
            Image = Shot.Pixels.Crop(local.X, local.Y, local.Width, local.Height),
            ScreenX = Shot.Monitor.X + local.X,
            ScreenY = Shot.Monitor.Y + local.Y,
            Monitor = Shot.Monitor,
            WindowHandle = window.Handle,
            WindowTitle = window.Title
        });
    }

    private void FinishFull()
    {
        _session.Complete(new CapturePick
        {
            Image = Shot.Pixels.Clone(),
            ScreenX = Shot.Monitor.X,
            ScreenY = Shot.Monitor.Y,
            Monitor = Shot.Monitor
        });
    }

    private void OfferSnaps(int pixelX, int pixelY)
    {
        int sx = Shot.Monitor.X + Math.Clamp(pixelX, 0, Math.Max(0, Shot.Pixels.Width - 1));
        int sy = Shot.Monitor.Y + Math.Clamp(pixelY, 0, Math.Max(0, Shot.Pixels.Height - 1));
        // Zero Win32/DWM calls — pure in-memory lookup against the frozen WindowSnapshot!
        var found = _session.Snapshot.SnapTargetsAt(sx, sy, Shot.Monitor).ToList();
        if (found.Count == 0)
            return;
        bool same = SameSnaps(found, _snaps);
        _snaps = found;
        if (!same)
            RebuildChoices();
        else
            MarkChips();

        if (!_follow && _lockedKind != null)
        {
            ShowIndex(IndexForKind(found, _lockedKind), animate: true);
            return;
        }

        Consider(found[0], 0);
    }

    private void Consider(SnapTarget target, int index)
    {
        if (NearGoal(target))
        {
            _wait = null;
            _dwellTimer.Stop();
            _snapIndex = index;
            MarkChips();
            return;
        }
        if (_wait != null && SameTarget(_wait, target))
        {
            _waitIndex = index;
            return;
        }
        _wait = target;
        _waitIndex = index;
        _dwellTimer.Stop();
        _dwellTimer.Start();
    }

    private void CycleSnap(int delta)
    {
        if (_snaps.Count == 0)
        {
            var (x, y) = CursorLocal();
            OfferSnaps(x, y);
        }
        if (_snaps.Count == 0)
            return;
        _snapIndex = Math.Clamp(_snapIndex + delta, 0, _snaps.Count - 1);
        var kind = _snaps[_snapIndex].Kind;
        _follow = _snapIndex == 0 && kind != "Entire screen";
        _lockedKind = _follow ? null : kind;
        _wait = null;
        _dwellTimer.Stop();
        ShowIndex(_snapIndex, animate: true);
    }

    private void ShowIndex(int index, bool animate)
    {
        if (_snaps.Count == 0)
            return;
        index = Math.Clamp(index, 0, _snaps.Count - 1);
        _snapIndex = index;
        MarkChips();
        var local = Intersect(BoundsOf(_snaps[index]));
        Aim(local.X, local.Y, local.Width, local.Height, immediate: !animate);
        _choiceHost.Visibility = Visibility.Visible;
    }

    private static int IndexForKind(List<SnapTarget> found, string kind)
    {
        if (kind == "Entire screen")
        {
            int screen = found.FindIndex(item => item.Kind == "Entire screen");
            return screen >= 0 ? screen : found.Count - 1;
        }
        int exact = found.FindIndex(item => item.Kind == kind);
        if (exact >= 0)
            return exact;
        for (int i = found.Count - 1; i >= 0; i--)
        {
            if (found[i].Kind != "Entire screen")
                return i;
        }
        return 0;
    }

    private void Aim(int x, int y, int w, int h, bool immediate)
    {
        if (_showW > 1 && Math.Abs(_goalX - x) < 2 && Math.Abs(_goalY - y) < 2 && Math.Abs(_goalW - w) < 2 && Math.Abs(_goalH - h) < 2)
            return;
        _goalX = x;
        _goalY = y;
        _goalW = w;
        _goalH = h;
        if (immediate || _showW < 1)
        {
            _showX = x;
            _showY = y;
            _showW = w;
            _showH = h;
            PaintAim();
            _aimTimer.Stop();
            return;
        }
        _aimTimer.Start();
    }

    private void StepAim()
    {
        _showX += (_goalX - _showX) * 0.38;
        _showY += (_goalY - _showY) * 0.38;
        _showW += (_goalW - _showW) * 0.38;
        _showH += (_goalH - _showH) * 0.38;
        bool settled = Math.Abs(_goalX - _showX) < 0.6 && Math.Abs(_goalY - _showY) < 0.6
            && Math.Abs(_goalW - _showW) < 0.6 && Math.Abs(_goalH - _showH) < 0.6;
        if (settled)
        {
            _showX = _goalX;
            _showY = _goalY;
            _showW = _goalW;
            _showH = _goalH;
            _aimTimer.Stop();
        }
        PaintAim();
    }

    private void PaintAim()
    {
        int x = (int)Math.Round(_showX);
        int y = (int)Math.Round(_showY);
        int w = Math.Max(1, (int)Math.Round(_showW));
        int h = Math.Max(1, (int)Math.Round(_showH));
        ShowRect(x, y, w, h, label: null, showPill: false);
    }

    private bool NearGoal(SnapTarget target)
    {
        var local = Intersect(BoundsOf(target));
        return _showW > 1
            && Math.Abs(_goalX - local.X) < 16
            && Math.Abs(_goalY - local.Y) < 16
            && Math.Abs(_goalW - local.Width) < 16
            && Math.Abs(_goalH - local.Height) < 16;
    }

    private static bool SameTarget(SnapTarget a, SnapTarget b) =>
        a.Kind == b.Kind
        && Math.Abs(a.X - b.X) < 16
        && Math.Abs(a.Y - b.Y) < 16
        && Math.Abs(a.Width - b.Width) < 16
        && Math.Abs(a.Height - b.Height) < 16;

    private static bool SameSnaps(List<SnapTarget> a, List<SnapTarget> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (!SameTarget(a[i], b[i]))
                return false;
        }
        return true;
    }

    private static NativeMethods.Rect BoundsOf(SnapTarget target) => new()
    {
        Left = target.X,
        Top = target.Y,
        Right = target.Right,
        Bottom = target.Bottom
    };

    private void RebuildChoices()
    {
        _choiceRows.Children.Clear();
        _choiceChips.Clear();
        for (int i = 0; i < _snaps.Count; i++)
        {
            int index = i;
            var chip = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(12, 7, 12, 7),
                Margin = new Thickness(6, 2, 6, 2),
                MinWidth = _snaps[i].Kind == "Entire screen" ? 132 : 0,
                Cursor = Cursors.Hand,
                ToolTip = _snaps[i].Line,
                Child = new TextBlock
                {
                    Text = _snaps[i].Kind,
                    Foreground = Palette.Text,
                    FontFamily = Palette.Font,
                    FontSize = 13
                }
            };
            chip.MouseEnter += (_, _) =>
            {
                if (_frozen || _dragMoved)
                    return;
                _wait = null;
                _dwellTimer.Stop();
                ShowIndex(index, animate: true);
            };
            chip.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                _dragging = false;
                _aimTimer.Stop();
                _dwellTimer.Stop();
                if (IsMouseCaptured)
                    ReleaseMouseCapture();
                if (index < _snaps.Count)
                    CaptureSnap(_snaps[index]);
            };
            _choiceChips.Add(chip);
            _choiceRows.Children.Add(chip);
        }
        MarkChips();
        _choiceHost.Visibility = Visibility.Visible;
    }

    private void MarkChips()
    {
        for (int i = 0; i < _choiceChips.Count; i++)
        {
            bool on = i == _snapIndex;
            _choiceChips[i].Background = on ? Palette.Elevated : Brushes.Transparent;
            _choiceChips[i].BorderBrush = on ? Palette.Text : Brushes.Transparent;
            _choiceChips[i].BorderThickness = new Thickness(1);
        }
    }

    private void CaptureSnap(SnapTarget target)
    {
        var local = Intersect(new NativeMethods.Rect
        {
            Left = target.X,
            Top = target.Y,
            Right = target.Right,
            Bottom = target.Bottom
        });
        if (local.Width < 4 || local.Height < 4)
            return;
        _session.Complete(new CapturePick
        {
            Image = Shot.Pixels.Crop(local.X, local.Y, local.Width, local.Height),
            ScreenX = Shot.Monitor.X + local.X,
            ScreenY = Shot.Monitor.Y + local.Y,
            Monitor = Shot.Monitor
        });
    }

    private (int X, int Y, int Width, int Height) Intersect(NativeMethods.Rect bounds)
    {
        int x = Math.Max(0, bounds.Left - Shot.Monitor.X);
        int y = Math.Max(0, bounds.Top - Shot.Monitor.Y);
        int right = Math.Min(Shot.Monitor.Width, bounds.Right - Shot.Monitor.X);
        int bottom = Math.Min(Shot.Monitor.Height, bounds.Bottom - Shot.Monitor.Y);
        return (x, y, Math.Max(0, right - x), Math.Max(0, bottom - y));
    }

    private void HideSelection()
    {
        _selection.Visibility = Visibility.Collapsed;
        _selectionInk.Visibility = Visibility.Collapsed;
    }

    private void PlaceSelection(double x, double y, double w, double h, bool visible)
    {
        if (!visible)
        {
            HideSelection();
            return;
        }
        double width = Math.Max(0, w);
        double height = Math.Max(0, h);
        Canvas.SetLeft(_selectionInk, x);
        Canvas.SetTop(_selectionInk, y);
        _selectionInk.Width = width;
        _selectionInk.Height = height;
        _selectionInk.Visibility = Visibility.Visible;

        Canvas.SetLeft(_selection, x);
        Canvas.SetTop(_selection, y);
        _selection.Width = width;
        _selection.Height = height;
        _selection.Visibility = Visibility.Visible;
    }

    private void UpdateHoleOnly(int x, int y, int w, int h)
    {
        _selX = x;
        _selY = y;
        _selW = w;
        _selH = h;
        if (ActualWidth < 1 || Shot.Pixels.Width < 1)
            return;
        double sx = ActualWidth / Shot.Pixels.Width;
        double sy = ActualHeight / Shot.Pixels.Height;
        RedrawHole(x * sx, y * sy, w * sx, h * sy);
    }

    private void ShowRect(int x, int y, int w, int h, string? label, bool showPill = true)
    {
        _selX = x;
        _selY = y;
        _selW = w;
        _selH = h;
        if (ActualWidth < 1 || Shot.Pixels.Width < 1)
            return;
        double sx = ActualWidth / Shot.Pixels.Width;
        double sy = ActualHeight / Shot.Pixels.Height;
        double dx = x * sx;
        double dy = y * sy;
        double dw = w * sx;
        double dh = h * sy;
        PlaceSelection(dx, dy, dw, dh, w > 1 && h > 1);
        if (showPill)
        {
            _sizeText.Text = label == null ? $"{w} × {h}" : $"{Trim(label)}    ·    {w} × {h}";
            _sizePill.Visibility = Visibility.Visible;
            double pillW = _sizePill.ActualWidth > 10 ? _sizePill.ActualWidth : 180;
            double pillX = dx + dw + 8;
            double pillY = dy + dh + 8;
            if (pillX + pillW > ActualWidth - 8)
                pillX = Math.Max(8, Math.Min(dx, ActualWidth - pillW - 8));
            if (pillY > ActualHeight - 36)
                pillY = Math.Max(8, dy - 32);
            Canvas.SetLeft(_sizePill, pillX);
            Canvas.SetTop(_sizePill, pillY);
        }
        else
        {
            _sizePill.Visibility = Visibility.Collapsed;
        }
        RedrawHole(dx, dy, dw, dh);
    }

    private void UpdateLoupe(int x, int y)
    {
        const double zoom = 4;
        const double size = 140;
        double view = size / zoom;
        _loupeBrush.Viewbox = new Rect(x - view / 2, y - view / 2, view, view);
        _loupeHex.Text = Shot.Pixels.HexAt(x, y);
        _loupe.Visibility = Visibility.Visible;
        double sx = ActualWidth / Shot.Pixels.Width;
        double sy = ActualHeight / Shot.Pixels.Height;
        double left = x * sx + 24;
        double top = y * sy + 24;
        if (left + _loupe.Width > ActualWidth)
            left = x * sx - _loupe.Width - 16;
        if (top + _loupe.Height > ActualHeight)
            top = y * sy - _loupe.Height - 16;
        Canvas.SetLeft(_loupe, Math.Max(4, left));
        Canvas.SetTop(_loupe, Math.Max(4, top));
    }

    private void Redraw()
    {
        if (_selW > 1)
        {
            if (_frozen)
                UpdateHoleOnly(_selX, _selY, _selW, _selH);
            else
                ShowRect(_selX, _selY, _selW, _selH, null, showPill: _sizePill.Visibility == Visibility.Visible);
        }
        else
        {
            RedrawHole(0, 0, 0, 0);
        }
    }

    /// <summary>
    /// Updates 4 pre-allocated dim bars around the cutout hole — zero CombinedGeometry CSG
    /// allocations and zero root Grid layout passes per frame.
    /// </summary>
    private void RedrawHole(double x, double y, double w, double h)
    {
        double totalW = Math.Max(1, ActualWidth);
        double totalH = Math.Max(1, ActualHeight);
        if (w < 2 || h < 2)
        {
            SetBar(_dimTop, 0, 0, totalW, totalH);
            _dimBottom.Visibility = Visibility.Collapsed;
            _dimLeft.Visibility = Visibility.Collapsed;
            _dimRight.Visibility = Visibility.Collapsed;
            return;
        }

        double left = Math.Clamp(x, 0, totalW);
        double top = Math.Clamp(y, 0, totalH);
        double right = Math.Clamp(x + w, left, totalW);
        double bottom = Math.Clamp(y + h, top, totalH);

        SetBar(_dimTop, 0, 0, totalW, top);
        SetBar(_dimBottom, 0, bottom, totalW, totalH - bottom);
        SetBar(_dimLeft, 0, top, left, bottom - top);
        SetBar(_dimRight, right, top, totalW - right, bottom - top);
    }

    private static void SetBar(Rectangle bar, double x, double y, double w, double h)
    {
        if (w < 0.5 || h < 0.5)
        {
            bar.Visibility = Visibility.Collapsed;
            return;
        }
        Canvas.SetLeft(bar, x);
        Canvas.SetTop(bar, y);
        bar.Width = w;
        bar.Height = h;
        bar.Visibility = Visibility.Visible;
    }

    private static string Trim(string value) => value.Length <= 42 ? value : value[..39] + "…";
}
