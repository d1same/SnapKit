using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SnapKit;

internal sealed class InPlaceEditorWindow : Window
{
    private static readonly SolidColorBrush AccentBlue = Palette.Freeze(0x0A, 0x84, 0xFF);
    private static readonly SolidColorBrush BadgeBg = Palette.Freeze(0x16, 0x16, 0x16, 0xEC);
    private static readonly SolidColorBrush MoveGripBg = Palette.Freeze(0x1C, 0x1C, 0x1C, 0xE6);
    private static readonly SolidColorBrush MoveGripHoverBg = Palette.Freeze(0x28, 0x28, 0x28, 0xF5);
    private static readonly SolidColorBrush DimBrush = Palette.Freeze(0, 0, 0, 0x78);

    // Pre-parsed frozen directional arrow geometries (zero Geometry.Parse allocations on hover)
    private static readonly Geometry ArrowNwSe = FreezeGeom("M 3,3 L 11,11 M 3,7.5 L 3,3 L 7.5,3 M 6.5,11 L 11,11 L 11,6.5");
    private static readonly Geometry ArrowNeSw = FreezeGeom("M 11,3 L 3,11 M 6.5,3 L 11,3 L 11,7.5 M 3,6.5 L 3,11 L 7.5,11");
    private static readonly Geometry ArrowNs = FreezeGeom("M 7,2 L 7,12 M 4,5 L 7,2 L 10,5 M 4,9 L 7,12 L 10,9");
    private static readonly Geometry ArrowWe = FreezeGeom("M 2,7 L 12,7 M 5,4 L 2,7 L 5,10 M 9,4 L 12,7 L 9,10");
    private static readonly Geometry ArrowMove = FreezeGeom("M 7,1.5 L 7,12.5 M 1.5,7 L 12.5,7 M 4.8,3.6 L 7,1.5 L 9.2,3.6 M 4.8,10.4 L 7,12.5 L 9.2,10.4 M 3.6,4.8 L 1.5,7 L 3.6,9.2 M 10.4,4.8 L 12.5,7 L 10.4,9.2");

    private readonly EditorSession _session;
    private readonly ShotSurface _surface;
    private readonly ToolbarView _toolbar;
    private readonly Image? _backdropImage;
    private readonly Rectangle _dimTop;
    private readonly Rectangle _dimBottom;
    private readonly Rectangle _dimLeft;
    private readonly Rectangle _dimRight;
    private readonly Rectangle _frameInk;
    private readonly Rectangle _frame;
    private readonly Grid[] _cornerHandles;
    private readonly Path[] _cornerStrokes;
    private readonly Border[] _edgeHandles;
    private readonly Border _moveGrip;
    private readonly Border _directionBadge;
    private readonly Path _directionArrow;
    private readonly Canvas _canvas;
    private readonly MonitorInfo _monitor;
    private readonly int _originX;
    private readonly int _originY;
    private readonly bool _hasBackdropDim;
    private readonly Action<IntRect>? _reframe;
    private readonly Action _docChangedHandler;
    private readonly Action _sessionChangedHandler;
    private readonly Action _deliveredHandler;
    private bool _discard;
    private bool _closed;
    private bool _windowPlaced;
    private int _placedX = int.MinValue;
    private int _placedY = int.MinValue;
    private int _placedW = -1;
    private int _placedH = -1;
    private double _placedToolW = -1;
    private double _placedToolH = -1;
    private SelectionEdge? _adjust;
    private SelectionEdge? _hoveredEdge;
    private IntRect _adjustStart;
    private int _adjustScreenX;
    private int _adjustScreenY;
    private bool _recapture;

    private InPlaceEditorWindow(EditorSession session, MonitorInfo monitor, int originX, int originY, Action<IntRect>? reframe)
    {
        _session = session;
        _monitor = monitor;
        _originX = originX;
        _originY = originY;
        _reframe = reframe;
        _hasBackdropDim = reframe != null;

        Title = Brand.Name;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = true;
        Topmost = true;
        ShowActivated = true;
        WindowStartupLocation = WindowStartupLocation.Manual;

        _surface = new ShotSurface(session.Document);
        _toolbar = new ToolbarView(showFit: false);
        _frameInk = Dash(Brushes.Black, 4);
        _frame = Dash(Palette.Text, 0);

        _dimTop = DimBar();
        _dimBottom = DimBar();
        _dimLeft = DimBar();
        _dimRight = DimBar();

        _cornerHandles = new Grid[4];
        _cornerStrokes = new Path[4];
        for (int i = 0; i < 4; i++)
        {
            var (container, strokePath) = CornerBracketHandle(i);
            _cornerHandles[i] = container;
            _cornerStrokes[i] = strokePath;
        }

        _edgeHandles = new[]
        {
            EdgeHandle(horizontal: true),  // North
            EdgeHandle(horizontal: true),  // South
            EdgeHandle(horizontal: false), // West
            EdgeHandle(horizontal: false)  // East
        };

        _moveGrip = BuildMoveGrip();
        (_directionBadge, _directionArrow) = BuildDirectionBadge();

        _canvas = new Canvas { Background = Brushes.Transparent };

        if (_hasBackdropDim)
        {
            // Render the frozen monitor pixels + 4 dim bars inside THIS single HWND so moving/resizing
            // never calls SetWindowPos and never desyncs against a second OverlayWindow HWND.
            var fullSource = BitmapConvert.ToBitmapSource(session.Document.Source, clonePixels: false);
            _backdropImage = new Image
            {
                Source = fullSource,
                Stretch = Stretch.Fill,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(_backdropImage, BitmapScalingMode.NearestNeighbor);
            _canvas.Children.Add(_backdropImage);
            _canvas.Children.Add(_dimTop);
            _canvas.Children.Add(_dimBottom);
            _canvas.Children.Add(_dimLeft);
            _canvas.Children.Add(_dimRight);
        }

        _canvas.Children.Add(_surface);
        _canvas.Children.Add(_frameInk);
        _canvas.Children.Add(_frame);
        foreach (var handle in _cornerHandles)
            _canvas.Children.Add(handle);
        foreach (var handle in _edgeHandles)
            _canvas.Children.Add(handle);
        _canvas.Children.Add(_moveGrip);
        _canvas.Children.Add(_directionBadge);
        _canvas.Children.Add(_toolbar);
        Content = _canvas;

        _docChangedHandler = () =>
        {
            if (_closed)
                return;
            if (Dispatcher.CheckAccess())
                LayoutIfNeeded();
            else
                Dispatcher.BeginInvoke(LayoutIfNeeded);
        };
        _sessionChangedHandler = () =>
        {
            if (!_closed)
                ApplySession();
        };
        _deliveredHandler = () =>
        {
            if (!_closed)
                Dispatcher.BeginInvoke(Discard);
        };

        Wire();
        session.Document.Changed += _docChangedHandler;

        SourceInitialized += (_, _) =>
        {
            // Place this full-monitor HWND ONCE. All subsequent selection moves/resizes happen purely
            // on _canvas with zero SetWindowPos calls and zero layered-surface reallocations.
            double scale = _monitor.Scale <= 0 ? 1 : _monitor.Scale;
            WindowChrome.Place(this, _monitor.X, _monitor.Y, _monitor.Width, _monitor.Height, scale, topmost: true, activate: true, inTaskbar: true, updateFrame: true);
            _windowPlaced = true;
            LayoutElements(measureToolbar: true);
        };
        PreviewKeyDown += OnWindowKeyDown;
        PreviewKeyUp += OnWindowKeyUp;
        ClickAway.Attach(this, Discard, () => _session.State.Settings.CloseOnClickAway);
        PreviewMouseLeftButtonDown += OnAdjustDown;
        PreviewMouseMove += OnAdjustMove;
        PreviewMouseLeftButtonUp += (_, e) => FinishAdjust(e);
        MouseRightButtonDown += OnBackdropRightDown;
        MouseLeave += (_, _) =>
        {
            if (_adjust == null)
                UpdateHoveredEdge(null);
        };
        LostMouseCapture += (_, _) =>
        {
            if (_recapture)
                return;
            if (_adjust != null && Mouse.LeftButton == MouseButtonState.Pressed)
            {
                _recapture = true;
                bool captured = CaptureMouse();
                _recapture = false;
                if (captured)
                    return;
            }
            FinishAdjust(null);
        };
        Closed += (_, _) =>
        {
            _closed = true;
            Mouse.OverrideCursor = null;
            _session.Document.Changed -= _docChangedHandler;
            _session.Changed -= _sessionChangedHandler;
            _session.Delivered -= _deliveredHandler;
            _session.Dispose();
            _surface.Detach();
            if (_backdropImage != null)
                _backdropImage.Source = null;
            if (!_discard)
            {
                try { _session.Remember(); } catch { /* render can fail on a huge image */ }
            }
        };
    }

    public static InPlaceEditorWindow Show(PixelBuffer image, int screenX, int screenY, MonitorInfo monitor, AppState state) =>
        Show(image, new IntRect(0, 0, image.Width, image.Height), screenX, screenY, monitor, state, null);

    public static InPlaceEditorWindow Show(PixelBuffer source, IntRect view, int sourceScreenX, int sourceScreenY, MonitorInfo monitor, AppState state, Action<IntRect>? reframe)
    {
        var document = new ShotDocument(source, view, state.Settings.LastBackdrop, state.Settings.ShowTicketStamp);
        var recent = state.Recent.Add(document.ComposeUnderlay());
        var session = new EditorSession(document, recent, state);
        var window = new InPlaceEditorWindow(session, monitor, sourceScreenX, sourceScreenY, reframe);
        window.Show();
        return window;
    }

    public void Discard()
    {
        if (_closed)
            return;
        _discard = true;
        Close();
    }

    private static Geometry FreezeGeom(string data)
    {
        var g = Geometry.Parse(data);
        g.Freeze();
        return g;
    }

    private Rectangle DimBar()
    {
        var rect = new Rectangle
        {
            Fill = DimBrush,
            IsHitTestVisible = true,
            SnapsToDevicePixels = true
        };
        rect.MouseLeftButtonDown += (_, e) =>
        {
            if (_adjust != null || ClickAway.IsAnyPaused)
                return;
            if (_session.State.Settings.CloseOnClickAway)
            {
                e.Handled = true;
                Discard();
            }
        };
        Panel.SetZIndex(rect, 1);
        return rect;
    }

    private void OnBackdropRightDown(object sender, MouseButtonEventArgs e)
    {
        if (!_hasBackdropDim || _toolbar.IsMouseOver)
            return;
        var pos = e.GetPosition(_canvas);
        if (!IsInsideShot(pos))
        {
            e.Handled = true;
            Discard();
        }
    }

    private void Wire()
    {
        ApplySession();
        _session.Changed += _sessionChangedHandler;
        _session.Delivered += _deliveredHandler;
        _toolbar.ToolPicked += tool =>
        {
            _session.SelectTool(tool);
            _surface.Tool = tool;
        };
        _toolbar.ColorPicked += hex =>
        {
            _session.SetColor(hex);
            _surface.ColorHex = _session.ColorHex;
            _surface.RedactColorHex = _session.RedactColorHex;
            _surface.RestyleSelection(_session.ActiveColorHex, null, null);
        };
        _toolbar.StrokePicked += size =>
        {
            _session.SetStroke(size);
            _surface.StrokeWidth = _session.Stroke;
            _surface.RestyleSelection(null, _session.Stroke, null);
        };
        _toolbar.FontStepped += delta =>
        {
            _session.StepFontSize(delta);
            _surface.FontSize = _session.FontSize;
            _surface.RestyleSelection(null, null, _session.FontSize);
        };
        _toolbar.FillModePicked += mode =>
        {
            _session.SetFillMode(mode);
            _surface.FillMode = mode;
            _surface.RestyleSelection(null, null, null, mode);
        };
        _toolbar.BackdropPicked += preset => _session.SetBackdrop(preset);
        _toolbar.AutoBlurClicked += () =>
        {
            _surface.CommitEditing();
            _session.AutoBlurSensitive(useRedact: _session.Tool == EditorTool.Redact);
        };
        _toolbar.StampToggled += () => _session.SetStamp(!_session.Document.ShowStamp);
        _toolbar.StampNoteChanged += note => _session.SetStamp(_session.Document.ShowStamp, note);
        _surface.ColorPicked += hex =>
        {
            _session.PickColorFromPixel(hex);
            _surface.ColorHex = _session.ColorHex;
        };
        _surface.SelectionChanged += mark => _session.SetSelectedKind(mark?.Kind);
        _toolbar.UndoClicked += () => _session.Document.Undo();
        _toolbar.RedoClicked += () => _session.Document.Redo();
        _toolbar.ClearAllClicked += () =>
        {
            _surface.CommitEditing();
            _session.ClearAll();
        };
        _toolbar.ResetStepClicked += () => _session.ResetStep();
        ShotMenu.Attach(_surface, _surface, _session, this, RunOcr, Pin, Discard);
        _toolbar.CopyClicked += () =>
        {
            _surface.CommitEditing();
            _session.Copy();
        };
        _toolbar.SaveClicked += () =>
        {
            _surface.CommitEditing();
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() => _session.Save(this)));
        };
        _toolbar.OcrClicked += RunOcr;
        _toolbar.PinClicked += Pin;
        _toolbar.CloseClicked += Discard;
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && !_surface.IsEditingText && Keyboard.FocusedElement is not TextBox)
        {
            if (_adjust == null)
            {
                var pos = Mouse.GetPosition(_canvas);
                if (IsInsideShot(pos) && !_toolbar.IsMouseOver)
                    UpdateHoveredEdge(SelectionEdge.Move);
            }
            e.Handled = true;
            return;
        }

        if (!_surface.IsEditingText
            && !_surface.HasSelection
            && Keyboard.FocusedElement is not TextBox
            && (Keyboard.Modifiers == ModifierKeys.None || Keyboard.Modifiers == ModifierKeys.Shift))
        {
            int step = Keyboard.Modifiers == ModifierKeys.Shift ? 10 : 1;
            (int dx, int dy) = e.Key switch
            {
                Key.Left => (-step, 0),
                Key.Right => (step, 0),
                Key.Up => (0, -step),
                Key.Down => (0, step),
                _ => (0, 0)
            };
            if (dx != 0 || dy != 0)
            {
                NudgeCaptureArea(dx, dy);
                e.Handled = true;
                return;
            }
        }

        EditorKeys.Handle(e, _session, _surface, Discard);
    }

    private void OnWindowKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && _adjust == null)
        {
            var pos = Mouse.GetPosition(_canvas);
            var edge = _toolbar.IsMouseOver ? null : HitAdjust(pos);
            UpdateHoveredEdge(edge);
        }
    }

    private void NudgeCaptureArea(int dx, int dy)
    {
        var current = _session.Document.View;
        var next = SelectionAdjust.Apply(
            current,
            SelectionEdge.Move,
            dx,
            dy,
            _session.Document.Source.Width,
            _session.Document.Source.Height);
        if (next.Equals(current))
            return;
        _session.Document.BeginEdit();
        _session.Document.PreviewView(next);
        _session.Document.EndEdit(changed: true);
        _toolbar.UpdateDimensions(next.Width, next.Height, _session.Document.Backdrop);
        LayoutElements(measureToolbar: false);
        _session.State.RememberLastArea(
            _originX + _session.Document.View.X,
            _originY + _session.Document.View.Y,
            _session.Document.View.Width,
            _session.Document.View.Height);
    }

    private void RunOcr()
    {
        _surface.CommitEditing();
        OcrFlow.Start(_session.Document.ComposeUnderlay(), message => _session.Flash(message), this, () => _session.State.Settings.CloseOnClickAway);
    }

    private void ApplySession()
    {
        if (_closed)
            return;
        _surface.Tool = _session.Tool;
        _surface.ColorHex = _session.ColorHex;
        _surface.RedactColorHex = _session.RedactColorHex;
        _surface.StrokeWidth = _session.Stroke;
        _surface.FontSize = _session.FontSize;
        _surface.FillMode = _session.FillMode;
        _toolbar.Sync(_session);
        if (_windowPlaced && IsVisible)
            Dispatcher.BeginInvoke(LayoutIfNeeded);
    }

    private void LayoutIfNeeded()
    {
        if (_closed || !IsVisible || !_windowPlaced)
            return;
        double scale = _monitor.Scale <= 0 ? 1 : _monitor.Scale;
        double maxDip = Math.Min(Math.Max(320, (_monitor.Width - 24) / scale), Math.Max(_session.Document.View.Width / scale, 960));
        _toolbar.MaxWidth = maxDip;
        _toolbar.Measure(new Size(maxDip, double.PositiveInfinity));
        bool changed = _session.Document.View.X != _placedX
            || _session.Document.View.Y != _placedY
            || _session.Document.View.Width != _placedW
            || _session.Document.View.Height != _placedH
            || Math.Abs(_toolbar.DesiredSize.Width - _placedToolW) > 4
            || Math.Abs(_toolbar.DesiredSize.Height - _placedToolH) > 2;
        if (changed)
            LayoutElements(measureToolbar: false);
    }

    /// <summary>
    /// Positions all shot elements, dim bars, handles, and toolbar directly on _canvas inside
    /// our full-monitor HWND. Never calls SetWindowPos — zero flicker and zero surface reallocation.
    /// </summary>
    private void LayoutElements(bool measureToolbar)
    {
        double scale = _monitor.Scale <= 0 ? 1 : _monitor.Scale;
        double monW = _monitor.Width / scale;
        double monH = _monitor.Height / scale;

        int imgW = Math.Max(1, _session.Document.View.Width);
        int imgH = Math.Max(1, _session.Document.View.Height);
        _placedX = _session.Document.View.X;
        _placedY = _session.Document.View.Y;
        _placedW = imgW;
        _placedH = imgH;

        _surface.SetPixelScale(scale);

        if (_backdropImage != null)
        {
            Canvas.SetLeft(_backdropImage, 0);
            Canvas.SetTop(_backdropImage, 0);
            _backdropImage.Width = monW;
            _backdropImage.Height = monH;
            Panel.SetZIndex(_backdropImage, 0);
        }

        if (measureToolbar || _placedToolW <= 0 || _placedToolH <= 0)
        {
            double maxDip = Math.Min(Math.Max(320, monW - 24), Math.Max(imgW / scale, 960));
            _toolbar.MaxWidth = maxDip;
            _toolbar.Measure(new Size(maxDip, double.PositiveInfinity));
            _placedToolW = Math.Max(1, _toolbar.DesiredSize.Width);
            _placedToolH = Math.Max(40, _toolbar.DesiredSize.Height);
        }

        double imageLeft = (_originX + _session.Document.View.X - _monitor.X) / scale;
        double imageTop = (_originY + _session.Document.View.Y - _monitor.Y) / scale;
        double imageWidth = imgW / scale;
        double imageHeight = imgH / scale;

        Canvas.SetLeft(_surface, imageLeft);
        Canvas.SetTop(_surface, imageTop);
        Panel.SetZIndex(_surface, 2);

        if (_hasBackdropDim)
            UpdateDimBars(imageLeft, imageTop, imageWidth, imageHeight, monW, monH);

        PlaceFrame(_frameInk, imageLeft, imageTop, imageWidth, imageHeight);
        PlaceFrame(_frame, imageLeft, imageTop, imageWidth, imageHeight);
        PlaceHandles(imageLeft, imageTop, imageWidth, imageHeight);

        const double gapDip = 8;
        double toolW = _placedToolW;
        double toolH = _placedToolH;
        bool roomBelow = monH - (imageTop + imageHeight) >= toolH + gapDip;
        bool roomAbove = imageTop >= toolH + gapDip;
        bool below = roomBelow || !roomAbove;

        double toolX = imageLeft;
        if (toolX + toolW > monW - 4)
            toolX = Math.Max(4, monW - toolW - 4);
        double toolY = below
            ? imageTop + imageHeight + gapDip
            : imageTop - toolH - gapDip;
        if (toolY < 4)
            toolY = Math.Max(4, monH - toolH - 4);
        if (toolY + toolH > monH - 4)
            toolY = Math.Max(4, monH - toolH - 4);

        Canvas.SetLeft(_toolbar, Math.Max(4, toolX));
        Canvas.SetTop(_toolbar, toolY);
        Panel.SetZIndex(_toolbar, 8);
    }

    private void UpdateDimBars(double x, double y, double w, double h, double totalW, double totalH)
    {
        double left = Math.Clamp(x, 0, totalW);
        double top = Math.Clamp(y, 0, totalH);
        double right = Math.Clamp(x + w, left, totalW);
        double bottom = Math.Clamp(y + h, top, totalH);

        SetDimBar(_dimTop, 0, 0, totalW, top);
        SetDimBar(_dimBottom, 0, bottom, totalW, totalH - bottom);
        SetDimBar(_dimLeft, 0, top, left, bottom - top);
        SetDimBar(_dimRight, right, top, totalW - right, bottom - top);
    }

    private static void SetDimBar(Rectangle bar, double x, double y, double w, double h)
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

    private void PlaceHandles(double left, double top, double width, double height)
    {
        const double size = 18;
        var corners = new[]
        {
            (left, top),
            (left + width - size, top),
            (left + width - size, top + height - size),
            (left, top + height - size)
        };
        for (int i = 0; i < _cornerHandles.Length; i++)
        {
            Canvas.SetLeft(_cornerHandles[i], corners[i].Item1);
            Canvas.SetTop(_cornerHandles[i], corners[i].Item2);
            Panel.SetZIndex(_cornerHandles[i], 6);
        }

        bool showNS = width >= 64;
        bool showEW = height >= 64;
        PlaceEdgeHandle(_edgeHandles[0], left + (width - 22) / 2, top + 1, showNS);               // North
        PlaceEdgeHandle(_edgeHandles[1], left + (width - 22) / 2, top + height - 7, showNS);      // South
        PlaceEdgeHandle(_edgeHandles[2], left + 1, top + (height - 22) / 2, showEW);              // West
        PlaceEdgeHandle(_edgeHandles[3], left + width - 7, top + (height - 22) / 2, showEW);      // East

        bool showMoveGrip = width >= 116 && height >= 54;
        _moveGrip.Visibility = showMoveGrip ? Visibility.Visible : Visibility.Collapsed;
        if (showMoveGrip)
        {
            Canvas.SetLeft(_moveGrip, left + 22);
            Canvas.SetTop(_moveGrip, top + 10);
            Panel.SetZIndex(_moveGrip, 7);
        }

        if (_hoveredEdge != null)
            PositionDirectionBadge(_hoveredEdge.Value, left, top, width, height);
    }

    private static void PlaceEdgeHandle(Border handle, double x, double y, bool visible)
    {
        handle.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        Canvas.SetLeft(handle, x);
        Canvas.SetTop(handle, y);
        Panel.SetZIndex(handle, 6);
    }

    /// <summary>
    /// Crisp Photoshop-style L-bracket corner handle (0=NW, 1=NE, 2=SE, 3=SW) with dark halo + bright stroke.
    /// </summary>
    private static (Grid Container, Path Stroke) CornerBracketHandle(int cornerIndex)
    {
        Geometry geom = FreezeGeom(cornerIndex switch
        {
            0 => "M 2,14 L 2,2 L 14,2",    // NW ┌
            1 => "M 4,2 L 16,2 L 16,14",   // NE ┐
            2 => "M 16,4 L 16,16 L 4,16",  // SE ┘
            _ => "M 2,4 L 2,16 L 14,16"    // SW └
        });

        var halo = new Path
        {
            Data = geom,
            Stroke = Palette.Freeze(0, 0, 0, 0xD0),
            StrokeThickness = 5.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false
        };
        var stroke = new Path
        {
            Data = geom,
            Stroke = Palette.TextBright,
            StrokeThickness = 3.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false
        };

        var grid = new Grid
        {
            Width = 18,
            Height = 18,
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
            Children = { halo, stroke }
        };
        return (grid, stroke);
    }

    private static Border EdgeHandle(bool horizontal) => new()
    {
        Width = horizontal ? 22 : 6,
        Height = horizontal ? 6 : 22,
        CornerRadius = new CornerRadius(3),
        Background = Palette.TextBright,
        BorderBrush = Palette.Ink,
        BorderThickness = new Thickness(1.1),
        IsHitTestVisible = false,
        SnapsToDevicePixels = true
    };

    private static Border BuildMoveGrip()
    {
        var iconGeom = FreezeGeom("M 6,1 L 6,11 M 1,6 L 11,6 M 4,3 L 6,1 L 8,3 M 4,9 L 6,11 L 8,9 M 3,4 L 1,6 L 3,8 M 9,4 L 11,6 L 9,8");
        var icon = new Path
        {
            Data = iconGeom,
            Width = 12,
            Height = 12,
            Stroke = Palette.Text,
            StrokeThickness = 1.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            VerticalAlignment = VerticalAlignment.Center
        };
        var label = new TextBlock
        {
            Text = "Move",
            Foreground = Palette.Text,
            FontFamily = Palette.Font,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(5, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        return new Border
        {
            Background = MoveGripBg,
            BorderBrush = Palette.Freeze(255, 255, 255, 0x38),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(8, 3, 9, 3),
            Cursor = Cursors.SizeAll,
            ToolTip = "Drag to move the entire capture box (or hold Space + drag)",
            SnapsToDevicePixels = true,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { icon, label }
            }
        };
    }

    private static (Border Badge, Path Arrow) BuildDirectionBadge()
    {
        var arrow = new Path
        {
            Width = 14,
            Height = 14,
            Stroke = Palette.TextBright,
            StrokeThickness = 1.7,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        var badge = new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(12),
            Background = BadgeBg,
            BorderBrush = AccentBlue,
            BorderThickness = new Thickness(1.4),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
            Child = arrow
        };
        Panel.SetZIndex(badge, 7);
        return (badge, arrow);
    }

    private static Geometry ArrowGeometryFor(SelectionEdge edge) => edge switch
    {
        SelectionEdge.NorthWest or SelectionEdge.SouthEast => ArrowNwSe,
        SelectionEdge.NorthEast or SelectionEdge.SouthWest => ArrowNeSw,
        SelectionEdge.North or SelectionEdge.South => ArrowNs,
        SelectionEdge.East or SelectionEdge.West => ArrowWe,
        _ => ArrowMove
    };

    private void UpdateHoveredEdge(SelectionEdge? edge)
    {
        if (_hoveredEdge == edge)
            return;

        _hoveredEdge = edge;
        for (int i = 0; i < _cornerStrokes.Length; i++)
        {
            bool active = (i == 0 && edge == SelectionEdge.NorthWest)
                || (i == 1 && edge == SelectionEdge.NorthEast)
                || (i == 2 && edge == SelectionEdge.SouthEast)
                || (i == 3 && edge == SelectionEdge.SouthWest);
            _cornerStrokes[i].Stroke = active ? AccentBlue : Palette.TextBright;
            _cornerStrokes[i].StrokeThickness = active ? 3.5 : 3.0;
        }
        for (int i = 0; i < _edgeHandles.Length; i++)
        {
            bool active = (i == 0 && edge == SelectionEdge.North)
                || (i == 1 && edge == SelectionEdge.South)
                || (i == 2 && edge == SelectionEdge.West)
                || (i == 3 && edge == SelectionEdge.East);
            _edgeHandles[i].Background = active ? AccentBlue : Palette.TextBright;
            _edgeHandles[i].BorderBrush = active ? Palette.TextBright : Palette.Ink;
        }

        bool moveActive = edge == SelectionEdge.Move;
        _moveGrip.Background = moveActive ? MoveGripHoverBg : MoveGripBg;
        _moveGrip.BorderBrush = moveActive ? AccentBlue : Palette.Freeze(255, 255, 255, 0x38);

        var cursor = CursorFor(edge);
        Cursor = cursor;
        _surface.FrameCursor = cursor;

        if (edge is SelectionEdge.NorthWest or SelectionEdge.NorthEast or SelectionEdge.SouthEast or SelectionEdge.SouthWest
            or SelectionEdge.North or SelectionEdge.South or SelectionEdge.West or SelectionEdge.East)
        {
            double scale = _monitor.Scale <= 0 ? 1 : _monitor.Scale;
            double left = Canvas.GetLeft(_surface);
            double top = Canvas.GetTop(_surface);
            if (!double.IsNaN(left) && !double.IsNaN(top))
            {
                double width = _session.Document.View.Width / scale;
                double height = _session.Document.View.Height / scale;
                _directionArrow.Data = ArrowGeometryFor(edge.Value);
                PositionDirectionBadge(edge.Value, left, top, width, height);
                _directionBadge.Visibility = Visibility.Visible;
                return;
            }
        }

        _directionBadge.Visibility = Visibility.Collapsed;
    }

    private void PositionDirectionBadge(SelectionEdge edge, double left, double top, double width, double height)
    {
        const double badge = 24;
        const double inset = 14;
        double bx, by;
        switch (edge)
        {
            case SelectionEdge.NorthWest:
                bx = left + inset;
                by = top + inset;
                break;
            case SelectionEdge.NorthEast:
                bx = left + width - inset - badge;
                by = top + inset;
                break;
            case SelectionEdge.SouthEast:
                bx = left + width - inset - badge;
                by = top + height - inset - badge;
                break;
            case SelectionEdge.SouthWest:
                bx = left + inset;
                by = top + height - inset - badge;
                break;
            case SelectionEdge.North:
                bx = left + (width - badge) / 2;
                by = top + 12;
                break;
            case SelectionEdge.South:
                bx = left + (width - badge) / 2;
                by = top + height - 12 - badge;
                break;
            case SelectionEdge.West:
                bx = left + 12;
                by = top + (height - badge) / 2;
                break;
            case SelectionEdge.East:
                bx = left + width - 12 - badge;
                by = top + (height - badge) / 2;
                break;
            default:
                return;
        }
        bx = Math.Clamp(bx, left + 2, Math.Max(left + 2, left + width - badge - 2));
        by = Math.Clamp(by, top + 2, Math.Max(top + 2, top + height - badge - 2));
        Canvas.SetLeft(_directionBadge, bx);
        Canvas.SetTop(_directionBadge, by);
    }

    private void OnAdjustDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || _adjust != null || _toolbar.IsMouseOver)
            return;
        var pos = e.GetPosition(_canvas);
        var edge = HitAdjust(pos);
        if (edge == null)
            return;
        e.Handled = true;
        _surface.CommitEditing();
        _adjust = edge;
        _adjustStart = _session.Document.View;
        NativeMethods.GetCursorPos(out var point);
        _adjustScreenX = point.X;
        _adjustScreenY = point.Y;
        _session.Document.BeginEdit();
        UpdateHoveredEdge(edge);
        Mouse.OverrideCursor = CursorFor(edge);
        CaptureMouse();
    }

    private void OnAdjustMove(object sender, MouseEventArgs e)
    {
        if (_adjust == null)
        {
            if (_surface.IsDraggingMark)
                return;
            var pos = e.GetPosition(_canvas);
            var edge = _toolbar.IsMouseOver ? null : HitAdjust(pos);
            UpdateHoveredEdge(edge);
            return;
        }
        if (e.LeftButton != MouseButtonState.Pressed)
            return;
        NativeMethods.GetCursorPos(out var point);
        var next = SelectionAdjust.Apply(
            _adjustStart,
            _adjust.Value,
            point.X - _adjustScreenX,
            point.Y - _adjustScreenY,
            _session.Document.Source.Width,
            _session.Document.Source.Height);
        if (next.Equals(_session.Document.View))
            return;
        _session.Document.PreviewView(next);
        _toolbar.UpdateDimensions(next.Width, next.Height, _session.Document.Backdrop);
        LayoutElements(measureToolbar: false);
    }

    private void FinishAdjust(MouseButtonEventArgs? e)
    {
        if (_adjust == null)
            return;
        if (e != null)
            e.Handled = true;
        bool changed = !_session.Document.View.Equals(_adjustStart);
        _adjust = null;
        Mouse.OverrideCursor = null;
        if (IsMouseCaptured)
            ReleaseMouseCapture();
        _session.Document.EndEdit(changed);
        if (changed)
            _session.State.RememberLastArea(_originX + _session.Document.View.X, _originY + _session.Document.View.Y, _session.Document.View.Width, _session.Document.View.Height);
        _reframe?.Invoke(_session.Document.View);

        var pos = Mouse.GetPosition(_canvas);
        var edge = _toolbar.IsMouseOver ? null : HitAdjust(pos);
        UpdateHoveredEdge(edge);
    }

    private bool IsInsideShot(Point dip)
    {
        double scale = _monitor.Scale <= 0 ? 1 : _monitor.Scale;
        double left = Canvas.GetLeft(_surface);
        double top = Canvas.GetTop(_surface);
        if (double.IsNaN(left) || double.IsNaN(top))
            return false;
        double width = _session.Document.View.Width / scale;
        double height = _session.Document.View.Height / scale;
        return dip.X >= left && dip.Y >= top && dip.X <= left + width && dip.Y <= top + height;
    }

    private bool IsSpaceMoveHeld() =>
        Keyboard.IsKeyDown(Key.Space) && !_surface.IsEditingText && Keyboard.FocusedElement is not TextBox;

    private SelectionEdge? HitAdjust(Point dip)
    {
        double scale = _monitor.Scale <= 0 ? 1 : _monitor.Scale;
        double left = Canvas.GetLeft(_surface);
        double top = Canvas.GetTop(_surface);
        if (double.IsNaN(left) || double.IsNaN(top))
            return null;
        double width = _session.Document.View.Width / scale;
        double height = _session.Document.View.Height / scale;
        double x = dip.X - left;
        double y = dip.Y - top;
        if (x < -8 || y < -8 || x > width + 8 || y > height + 8)
            return null;

        if (_moveGrip.Visibility == Visibility.Visible && _moveGrip.ActualWidth > 0)
        {
            double gx = Canvas.GetLeft(_moveGrip);
            double gy = Canvas.GetTop(_moveGrip);
            if (!double.IsNaN(gx) && !double.IsNaN(gy)
                && dip.X >= gx - 2 && dip.X <= gx + _moveGrip.ActualWidth + 2
                && dip.Y >= gy - 2 && dip.Y <= gy + _moveGrip.ActualHeight + 2)
            {
                return SelectionEdge.Move;
            }
        }

        if (IsSpaceMoveHeld() && x >= 0 && y >= 0 && x <= width && y <= height)
            return SelectionEdge.Move;

        const double corner = 18;
        const double edge = 12;
        const double midHalf = 22;

        bool nearLeft = x <= corner;
        bool nearRight = x >= width - corner;
        bool nearTop = y <= corner;
        bool nearBottom = y >= height - corner;

        if (nearLeft && nearTop)
            return SelectionEdge.NorthWest;
        if (nearRight && nearTop)
            return SelectionEdge.NorthEast;
        if (nearRight && nearBottom)
            return SelectionEdge.SouthEast;
        if (nearLeft && nearBottom)
            return SelectionEdge.SouthWest;

        double midX = width / 2;
        double midY = height / 2;
        if (width >= 64 && Math.Abs(x - midX) <= midHalf)
        {
            if (y <= edge)
                return SelectionEdge.North;
            if (y >= height - edge)
                return SelectionEdge.South;
        }
        if (height >= 64 && Math.Abs(y - midY) <= midHalf)
        {
            if (x <= edge)
                return SelectionEdge.West;
            if (x >= width - edge)
                return SelectionEdge.East;
        }

        if (x <= edge || y <= edge || x >= width - edge || y >= height - edge)
            return SelectionEdge.Move;

        if (_session.Tool == EditorTool.Select && !_surface.IsEditingText && !_surface.HasMarkAt(new Point(x, y)))
            return SelectionEdge.Move;

        return null;
    }

    private static Cursor? CursorFor(SelectionEdge? edge) => edge switch
    {
        SelectionEdge.Move => Cursors.SizeAll,
        SelectionEdge.North or SelectionEdge.South => Cursors.SizeNS,
        SelectionEdge.East or SelectionEdge.West => Cursors.SizeWE,
        SelectionEdge.NorthWest or SelectionEdge.SouthEast => Cursors.SizeNWSE,
        SelectionEdge.NorthEast or SelectionEdge.SouthWest => Cursors.SizeNESW,
        _ => null
    };

    private static Rectangle Dash(Brush stroke, double offset) => new()
    {
        Stroke = stroke,
        StrokeThickness = 1.5,
        StrokeDashArray = new DoubleCollection { 4, 4 },
        StrokeDashOffset = offset,
        Fill = Brushes.Transparent,
        IsHitTestVisible = false,
        SnapsToDevicePixels = true
    };

    private static void PlaceFrame(Rectangle frame, double left, double top, double width, double height)
    {
        const double inset = 2;
        Canvas.SetLeft(frame, left + inset);
        Canvas.SetTop(frame, top + inset);
        frame.Width = Math.Max(1, width - inset * 2);
        frame.Height = Math.Max(1, height - inset * 2);
        Panel.SetZIndex(frame, 4);
    }

    private void Pin()
    {
        try
        {
            _surface.CommitEditing();
            var bitmap = _session.Render();
            _session.Remember();
            new PinnedWindow(bitmap, _session.State).Show();
            _discard = true;
            Close();
        }
        catch (Exception ex)
        {
            _session.State.Tray?.Balloon(Brand.Name, ex.Message);
        }
    }
}
