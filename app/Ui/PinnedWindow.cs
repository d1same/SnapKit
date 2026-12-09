using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SnapKit;

internal sealed class PinnedWindow : Window
{
    private static readonly System.Windows.Media.Effects.DropShadowEffect DarkPinShadow = FreezePinShadow(0.5);
    private static readonly System.Windows.Media.Effects.DropShadowEffect LightPinShadow = FreezePinShadow(0.28);

    private static System.Windows.Media.Effects.DropShadowEffect FreezePinShadow(double opacity)
    {
        var shadow = new System.Windows.Media.Effects.DropShadowEffect
        {
            BlurRadius = 16,
            Opacity = opacity,
            ShadowDepth = 3,
            Color = Colors.Black
        };
        shadow.Freeze();
        return shadow;
    }

    private const double ChromeInset = 26; // 12*2 outer shadow margin + 1*2 frame border
    private readonly BitmapSource _image;
    private readonly AppState? _state;
    private readonly double _defaultWidth;
    private readonly double _defaultHeight;
    private readonly double _aspect;
    private readonly Border _hoverBar;
    private readonly TextBlock _copyLabel;
    private readonly TextBlock _ocrLabel;
    private readonly Border? _editChip;
    private readonly TextBlock? _editLabel;
    private readonly Border _saveChip;
    private readonly TextBlock _saveLabel;
    private readonly Border _opacityPill;
    private readonly TextBlock _opacityText;
    private readonly Border _toast;
    private readonly TextBlock _toastText;
    private readonly DispatcherTimer _toastTimer;

    public PinnedWindow(BitmapSource image, AppState? state = null)
    {
        _image = image;
        _state = state;
        _aspect = Math.Max(1, image.PixelWidth) / (double)Math.Max(1, image.PixelHeight);

        Title = Brand.Name + " Pin";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var picture = new Image
        {
            Source = image,
            Stretch = Stretch.Uniform,
            SnapsToDevicePixels = true
        };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);

        // Floating hover action bar (neutral Style 3 graphite + crisp white Copy)
        _opacityText = new TextBlock
        {
            Text = "100%",
            Foreground = Palette.Muted,
            FontFamily = Palette.Mono,
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center
        };
        _copyLabel = MarginLeft(HoverLabel("Copy", Palette.Ink), 4);
        var copyChip = HoverChip(
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { LucideIcons.Create(LucideIcon.Copy, Palette.Ink, size: 12.5, strokeWidth: 2.0), _copyLabel }
            },
            "Copy image  (Ctrl+C or double-click)", TryCopy, primary: true);
        _ocrLabel = MarginLeft(HoverLabel("OCR", Palette.Text), 4);
        var ocrChip = HoverChip(
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { LucideIcons.Create(LucideIcon.Ocr, Palette.Text, size: 12.5, strokeWidth: 1.9), _ocrLabel }
            },
            "Copy text / table (OCR)  (O · Ctrl+Shift+O)", RunOcr, primary: false);
        if (_state != null)
        {
            _editLabel = MarginLeft(HoverLabel("Edit", Palette.Text), 4);
            _editChip = HoverChip(
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { LucideIcons.Create(LucideIcon.Pen, Palette.Text, size: 12.5, strokeWidth: 1.9), _editLabel }
                },
                "Edit / Annotate pin  (E)", EditPin, primary: false);
        }
        _saveLabel = MarginLeft(HoverLabel("Save", Palette.Text), 4);
        _saveChip = HoverChip(
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { LucideIcons.Create(LucideIcon.Save, Palette.Text, size: 12.5, strokeWidth: 1.9), _saveLabel }
            },
            "Save image  (Ctrl+S · Ctrl+Shift+S quick save)", SaveAs, primary: false);
        _opacityPill = HoverChip(_opacityText, "Opacity (Ctrl+Scroll 20%–100%, click to cycle)", CycleOpacity, primary: false);
        var closeChip = HoverChip(LucideIcons.Create(LucideIcon.Close, Palette.Text, size: 13, strokeWidth: 2.0), "Close pin  (Esc)", Close, primary: false);
        closeChip.MinWidth = 24;

        var hoverRow = new StackPanel { Orientation = Orientation.Horizontal };
        hoverRow.Children.Add(copyChip);
        hoverRow.Children.Add(ocrChip);
        if (_editChip != null)
            hoverRow.Children.Add(_editChip);
        hoverRow.Children.Add(_saveChip);
        hoverRow.Children.Add(_opacityPill);
        hoverRow.Children.Add(closeChip);

        _hoverBar = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(8),
            Padding = new Thickness(4, 3, 4, 3),
            CornerRadius = new CornerRadius(8),
            Background = Palette.Toolbar,
            BorderBrush = Palette.Line,
            BorderThickness = new Thickness(1),
            Opacity = 0,
            IsHitTestVisible = false,
            Child = hoverRow
        };

        // Transient status toast pill (green #22C55E exclusively for "Copied!")
        _toastText = new TextBlock
        {
            Text = "",
            Foreground = Palette.Text,
            FontFamily = Palette.Font,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold
        };
        _toast = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(10),
            Padding = new Thickness(9, 4, 9, 4),
            CornerRadius = new CornerRadius(7),
            Background = Palette.Toolbar,
            BorderBrush = Palette.Line,
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Child = _toastText
        };
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            _toast.Visibility = Visibility.Collapsed;
        };

        var root = new Grid();
        root.Children.Add(picture);
        root.Children.Add(_hoverBar);
        root.Children.Add(_toast);
        root.MouseEnter += (_, _) =>
        {
            _hoverBar.Opacity = 1;
            _hoverBar.IsHitTestVisible = true;
        };
        root.MouseLeave += (_, _) =>
        {
            _hoverBar.Opacity = 0;
            _hoverBar.IsHitTestVisible = false;
        };

        // Place DropShadowEffect on a lightweight sibling backdrop behind the image instead of
        // wrapping the full screenshot pixels through a GPU offscreen shader surface.
        var shadowPlate = new Border
        {
            Background = Palette.Bg,
            CornerRadius = new CornerRadius(9),
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
            Effect = Palette.IsLight ? LightPinShadow : DarkPinShadow
        };
        var frame = new Border
        {
            Background = Palette.Bg,
            BorderBrush = Palette.LineStrong,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            ClipToBounds = true,
            Child = root
        };
        Content = new Grid
        {
            Margin = new Thickness(12),
            Children = { shadowPlate, frame }
        };

        var monitor = MonitorQuery.UnderCursor();
        double dpiScale = monitor.Scale <= 0 ? 1 : monitor.Scale;
        double contentW = image.PixelWidth / dpiScale;
        double contentH = image.PixelHeight / dpiScale;
        double maxW = Math.Max(120, (monitor.Width / dpiScale) * 0.72 - ChromeInset);
        double maxH = Math.Max(80, (monitor.Height / dpiScale) * 0.72 - ChromeInset);
        double scale = Math.Min(1, Math.Min(maxW / Math.Max(1, contentW), maxH / Math.Max(1, contentH)));
        double fittedW = Math.Max(72, contentW * scale);
        double fittedH = Math.Max(40, fittedW / _aspect);
        if (fittedH > maxH)
        {
            fittedH = maxH;
            fittedW = Math.Max(72, fittedH * _aspect);
        }
        _defaultWidth = fittedW + ChromeInset;
        _defaultHeight = fittedH + ChromeInset;
        Width = _defaultWidth;
        Height = _defaultHeight;
        UpdateHoverBarDensity(_defaultWidth);
        SizeChanged += (_, e) => UpdateHoverBarDensity(e.NewSize.Width);
        Closed += (_, _) =>
        {
            _toastTimer.Stop();
            ContextMenu = null;
            picture.Source = null;
            Content = null;
            MemoryTrimmer.ScheduleIdleTrim();
        };

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.Handled)
                return;
            if (e.ClickCount == 2)
            {
                TryCopy();
                return;
            }
            try { DragMove(); } catch { /* mouse already released */ }
        };
        PreviewMouseWheel += OnWheel;
        PreviewKeyDown += (_, e) =>
        {
            var mods = Keyboard.Modifiers;
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
            else if (mods == ModifierKeys.Control && e.Key == Key.C)
            {
                TryCopy();
                e.Handled = true;
            }
            else if (e.Key == Key.O && (mods == ModifierKeys.None || mods == ModifierKeys.Control || mods == (ModifierKeys.Control | ModifierKeys.Shift)))
            {
                RunOcr();
                e.Handled = true;
            }
            else if (mods == ModifierKeys.None && e.Key == Key.E)
            {
                EditPin();
                e.Handled = true;
            }
            else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S)
            {
                QuickSave();
                e.Handled = true;
            }
            else if (mods == ModifierKeys.Control && e.Key == Key.S)
            {
                SaveAs();
                e.Handled = true;
            }
            else if (mods == ModifierKeys.Control && e.Key == Key.P)
            {
                PrintShot();
                e.Handled = true;
            }
            else if (mods == ModifierKeys.Control && e.Key is Key.D0 or Key.NumPad0)
            {
                ResetView();
                e.Handled = true;
            }
        };

        // Right-click opens menu only (no competing copy handler)
        var menu = DarkMenu.Create();
        menu.Items.Add(DarkMenu.Item("Copy", TryCopy, "Ctrl+C", primary: true));
        menu.Items.Add(DarkMenu.Item("Copy text (OCR)", RunOcr, "O"));
        if (_state != null)
            menu.Items.Add(DarkMenu.Item("Edit / Annotate…", EditPin, "E"));
        menu.Items.Add(DarkMenu.Item("Quick Save", QuickSave, "Ctrl+Shift+S"));
        menu.Items.Add(DarkMenu.Item("Save as…", SaveAs, "Ctrl+S"));
        menu.Items.Add(DarkMenu.Item("Print…", PrintShot, "Ctrl+P"));
        menu.Items.Add(DarkMenu.Separator());
        var opacityMenu = DarkMenu.Submenu("Opacity");
        opacityMenu.Items.Add(DarkMenu.Item("100% (Solid)", () => SetOpacity(1.0)));
        opacityMenu.Items.Add(DarkMenu.Item("75%", () => SetOpacity(0.75)));
        opacityMenu.Items.Add(DarkMenu.Item("50%", () => SetOpacity(0.50)));
        opacityMenu.Items.Add(DarkMenu.Item("25%", () => SetOpacity(0.25)));
        menu.Items.Add(opacityMenu);
        menu.Items.Add(DarkMenu.Item("Reset view", ResetView, "Ctrl+0"));
        menu.Items.Add(DarkMenu.Separator());
        menu.Items.Add(DarkMenu.Item("Close", Close, "Esc"));
        ContextMenu = menu;
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            double delta = e.Delta > 0 ? 0.05 : -0.05;
            SetOpacity(Opacity + delta);
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.None)
        {
            double factor = e.Delta > 0 ? 1.1 : 1.0 / 1.1;
            double curContentW = Math.Max(40, Width - ChromeInset);
            ResizeKeepingCenter(curContentW * factor);
            e.Handled = true;
        }
    }

    private void ResizeKeepingCenter(double desiredContentWidth)
    {
        var monitor = MonitorQuery.UnderCursor();
        double dpiScale = monitor.Scale <= 0 ? 1 : monitor.Scale;
        double maxContentW = Math.Max(120, (monitor.Width / dpiScale) * 0.92 - ChromeInset);
        double maxContentH = Math.Max(80, (monitor.Height / dpiScale) * 0.92 - ChromeInset);
        double minContentW = Math.Max(72, 40 * _aspect);
        double clampedContentW = Math.Clamp(desiredContentWidth, minContentW, Math.Min(maxContentW, maxContentH * _aspect));
        double clampedContentH = Math.Max(40, clampedContentW / _aspect);

        double nextW = clampedContentW + ChromeInset;
        double nextH = clampedContentH + ChromeInset;
        double centerX = Left + Width / 2;
        double centerY = Top + Height / 2;
        Left = centerX - nextW / 2;
        Top = centerY - nextH / 2;
        Width = nextW;
        Height = nextH;

        var source = PresentationSource.FromVisual(this);
        double actualDpi = source?.CompositionTarget?.TransformToDevice.M11 ?? dpiScale;
        if (actualDpi <= 0)
            actualDpi = 1;
        double pct = Math.Round((clampedContentW * actualDpi / Math.Max(1, _image.PixelWidth)) * 100);
        ShowToast($"{Math.Round(clampedContentW * actualDpi)} × {Math.Round(clampedContentH * actualDpi)} · {pct:0}%");
    }

    private void SetOpacity(double value)
    {
        Opacity = Math.Clamp(Math.Round(value, 2), 0.20, 1.0);
        int pct = (int)Math.Round(Opacity * 100);
        _opacityText.Text = $"{pct}%";
        ShowToast($"Opacity {pct}%");
    }

    private void CycleOpacity()
    {
        if (Opacity > 0.85)
            SetOpacity(0.75);
        else if (Opacity > 0.60)
            SetOpacity(0.50);
        else if (Opacity > 0.30)
            SetOpacity(0.25);
        else
            SetOpacity(1.0);
    }

    private void ResetView()
    {
        double centerX = Left + Width / 2;
        double centerY = Top + Height / 2;
        Width = _defaultWidth;
        Height = _defaultHeight;
        Left = centerX - Width / 2;
        Top = centerY - Height / 2;
        Opacity = 1.0;
        _opacityText.Text = "100%";
        ShowToast("Reset");
    }

    private void TryCopy()
    {
        if (ImageFile.Copy(_image))
            ShowToast("Copied!", copied: true);
        else
            ShowToast("Clipboard busy");
    }

    private void EditPin()
    {
        if (_state == null)
            return;
        try
        {
            var buffer = BitmapConvert.ToPixelBuffer(_image);
            var editor = EditorWindow.OpenNew(buffer, _state);
            editor.Activate();
        }
        catch (Exception ex)
        {
            ShowToast("Edit failed: " + ex.Message);
        }
    }

    private void RunOcr()
    {
        PixelBuffer buffer;
        try
        {
            buffer = BitmapConvert.ToPixelBuffer(_image);
        }
        catch (Exception ex)
        {
            ShowToast("OCR failed: " + ex.Message);
            return;
        }

        OcrFlow.Start(
            buffer,
            message =>
            {
                if (Dispatcher.CheckAccess())
                {
                    if (IsLoaded)
                        ShowToast(message);
                }
                else
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (IsLoaded)
                            ShowToast(message);
                    });
                }
            },
            this,
            closeOnClickAway: () => false,
            takeOwnership: true);
    }

    private void UpdateHoverBarDensity(double widthDip)
    {
        double contentW = Math.Max(0, widthDip - ChromeInset);
        var fullLabels = contentW >= 340 ? Visibility.Visible : Visibility.Collapsed;
        _ocrLabel.Visibility = fullLabels;
        if (_editLabel != null)
            _editLabel.Visibility = fullLabels;
        _saveLabel.Visibility = fullLabels;

        bool veryNarrow = contentW < 235;
        _copyLabel.Visibility = veryNarrow ? Visibility.Collapsed : Visibility.Visible;
        _opacityPill.Visibility = veryNarrow ? Visibility.Collapsed : Visibility.Visible;
        if (_editChip != null)
            _editChip.Visibility = contentW < 185 ? Visibility.Collapsed : Visibility.Visible;
        _saveChip.Visibility = contentW < 160 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SaveAs()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (ImageFile.Save(_image, this))
                ShowToast("Saved");
        }));
    }

    private void PrintShot()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            try
            {
                if (ImageFile.Print(_image, this))
                    ShowToast("Printed!", copied: true);
            }
            catch
            {
                ShowToast("Print failed");
            }
        }));
    }

    private void QuickSave()
    {
        try
        {
            string path = ImageFile.QuickSave(_image, _state?.Settings.QuickSaveFolder);
            ShowToast("Saved " + Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            ShowToast("Save failed: " + ex.Message);
        }
    }

    private void ShowToast(string message, bool copied = false)
    {
        _toastText.Text = message;
        _toastText.Foreground = copied ? Palette.Copied : Palette.Text;
        _toast.BorderBrush = copied ? Palette.Copied : Palette.Line;
        _toast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private static TextBlock HoverLabel(string text, Brush brush, double fontSize = 11.5) => new()
    {
        Text = text,
        Foreground = brush,
        FontFamily = Palette.Font,
        FontSize = fontSize,
        FontWeight = FontWeights.SemiBold,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static Border HoverChip(UIElement content, string tip, Action click, bool primary)
    {
        var idleBg = primary ? Palette.ActiveSurface : Palette.Elevated;
        var hoverBg = primary ? Palette.ActiveHover : Palette.Hover;
        var chip = new Border
        {
            Height = 24,
            Margin = new Thickness(2, 0, 2, 0),
            Padding = new Thickness(8, 0, 8, 0),
            CornerRadius = new CornerRadius(6),
            Background = idleBg,
            Cursor = Cursors.Hand,
            ToolTip = tip,
            Child = content,
            SnapsToDevicePixels = true
        };
        chip.MouseEnter += (_, _) => chip.Background = hoverBg;
        chip.MouseLeave += (_, _) => chip.Background = idleBg;
        chip.MouseLeftButtonDown += (_, e) => e.Handled = true;
        chip.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            click();
        };
        return chip;
    }

    private static T MarginLeft<T>(T element, double left) where T : FrameworkElement
    {
        element.Margin = new Thickness(left, 0, 0, 0);
        return element;
    }
}
