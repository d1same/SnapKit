using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SnapKit;

internal sealed class TrayHost : IDisposable
{
    private static readonly Font MenuFont = new("Segoe UI", 9.25f, FontStyle.Regular);
    private static readonly Font MenuFontBold = new("Segoe UI", 9.25f, FontStyle.Bold);
    private static readonly Font ShortcutFont = new("Segoe UI", 8.0f, FontStyle.Regular);

    private readonly AppState _state;
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _areaItem;
    private readonly ToolStripMenuItem _repeatLast;
    private readonly ToolStripMenuItem _windowItem;
    private readonly ToolStripMenuItem _fullScreenItem;
    private readonly ToolStripMenuItem _scrollingItem;
    private readonly ToolStripMenuItem _ocrItem;
    private readonly ToolStripMenuItem _recordVideoItem;
    private readonly ToolStripMenuItem _recordGifItem;
    private readonly ToolStripMenuItem _pinClipboardItem;
    private readonly ToolStripMenuItem _combineItem;
    private readonly ToolStripMenuItem _recent;
    private readonly ToolStripMenuItem _updateItem;
    private Icon _currentIcon;
    private bool _checkingUpdate;
    private bool _disposed;

    public TrayHost(AppState state)
    {
        _state = state;
        _menu = CreatePopupMenu();
        _menu.Opening += (_, _) => RebuildDynamicItems();
        _menu.Closed += (_, _) =>
        {
            // Always defer via BeginInvoke so clicked ToolStripMenuItem handlers finish before disposal.
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            dispatcher?.BeginInvoke(() =>
            {
                if (!_disposed && !_menu.Visible)
                    ClearRecentDropdownItems();
            });
        };

        // Capture
        _areaItem = Add("Capture area", () => state.Coordinator.Start(CaptureAction.Area));
        _areaItem.Font = MenuFontBold;
        _ocrItem = Add("Capture text (OCR)", () => state.Coordinator.Start(CaptureAction.Ocr));

        var moreCaptures = SubmenuItem("More captures");
        _windowItem = Item("Window", () => state.Coordinator.Start(CaptureAction.Window));
        _fullScreenItem = Item("Full screen", () => state.Coordinator.Start(CaptureAction.FullScreen));
        var allMonitors = Item("All monitors", () => state.Coordinator.StartAllMonitors());
        _scrollingItem = Item("Scrolling capture", () => state.Coordinator.Start(CaptureAction.Scrolling));
        _repeatLast = Item("Repeat last area", () => state.Coordinator.StartRepeatLastArea(), withDisabled: true);

        var delayed = SubmenuItem("Delayed capture");
        delayed.DropDownItems.Add(Item("3 seconds", () => state.Coordinator.StartDelayed(3)));
        delayed.DropDownItems.Add(Item("5 seconds", () => state.Coordinator.StartDelayed(5)));
        delayed.DropDownItems.Add(Item("10 seconds", () => state.Coordinator.StartDelayed(10)));

        moreCaptures.DropDownItems.Add(_windowItem);
        moreCaptures.DropDownItems.Add(_fullScreenItem);
        moreCaptures.DropDownItems.Add(allMonitors);
        moreCaptures.DropDownItems.Add(new ToolStripSeparator());
        moreCaptures.DropDownItems.Add(_scrollingItem);
        moreCaptures.DropDownItems.Add(_repeatLast);
        moreCaptures.DropDownItems.Add(delayed);
        _menu.Items.Add(moreCaptures);

        // Record & Guides
        _menu.Items.Add(new ToolStripSeparator());
        _recordVideoItem = Add("Record video (MP4)", () => state.Coordinator.Start(CaptureAction.RecordVideo));
        _recordGifItem = Add("Record GIF", () => state.Coordinator.Start(CaptureAction.RecordGif));
        Add("Step-by-step guide…", () => RunOnWpf(() => StepGuideRecorder.Launch(_state)));

        // Recent & Combine
        _menu.Items.Add(new ToolStripSeparator());
        _pinClipboardItem = Add("Pin clipboard image", PinFromClipboard);
        _combineItem = Add("Combine shots…", () => RunOnWpf(() => CombineShotsWindow.Launch(_state)));
        _recent = SubmenuItem("Recent captures");
        _menu.Items.Add(_recent);

        // App
        _menu.Items.Add(new ToolStripSeparator());
        Add("Settings", ShowSettings);
        _updateItem = Item("Check for updates…", OnUpdateClicked);
        if (!PackagedRuntime.IsPackaged)
            _menu.Items.Add(_updateItem);
        Add("Exit", Failsafe.Kill);

        _currentIcon = IconFactory.Load();
        _icon = new NotifyIcon
        {
            Icon = _currentIcon,
            Visible = true,
            Text = ClampTooltip(Brand.Name + " " + ReleaseClient.Display),
            ContextMenuStrip = _menu
        };
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                state.Coordinator.Start(CaptureAction.Area);
        };
        if (!PackagedRuntime.IsPackaged)
        {
            UpdateCheck.UpdateAvailable += OnUpdateAvailable;
            if (UpdateCheck.Available is { } existing)
                OnUpdateAvailable(existing);
        }
        TrayPromoter.KeepBesideClock(RefreshIcon);
    }

    private static void RunOnWpf(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
            action();
        else
            dispatcher.BeginInvoke(action);
    }

    public void RefreshTheme()
    {
        if (_disposed)
            return;
        try
        {
            ApplyMenuTheme(_menu);
            if (_menu.IsHandleCreated)
                WindowChrome.UseDarkPopup(_menu.Handle);
            _menu.Invalidate(true);
        }
        catch
        {
            // Tray menu may be disposed during shutdown.
        }
    }

    private static void ApplyMenuTheme(ToolStripDropDown dropDown)
    {
        dropDown.BackColor = MenuTheme.Surface;
        dropDown.ForeColor = MenuTheme.TextPrimary;
        foreach (ToolStripItem item in dropDown.Items)
        {
            item.ForeColor = MenuTheme.TextPrimary;
            if (item is ToolStripMenuItem mi && mi.HasDropDownItems)
                ApplyMenuTheme(mi.DropDown);
        }
    }

    private void OnUpdateAvailable(ReleaseInfo info)
    {
        try
        {
            string ver = info.Tag.TrimStart('v', 'V');
            _updateItem.Text = $"Update available (v{ver})  ●";
            _updateItem.Font = MenuFontBold;
            _updateItem.ForeColor = MenuTheme.TextPrimary;
            _icon.Text = ClampTooltip($"{Brand.Name} {ReleaseClient.Display} · v{ver} ready");

            var badgeIcon = IconFactory.LoadWithUpdateDot();
            var previous = _currentIcon;
            _currentIcon = badgeIcon;
            _icon.Icon = badgeIcon;
            previous.Dispose();
        }
        catch
        {
            // Tray icon may already be disposed during shutdown.
        }
    }

    private async void OnUpdateClicked()
    {
        if (UpdateCheck.Available is { } ready)
        {
            UpdateWindow.Offer(ready);
            return;
        }
        if (_checkingUpdate)
            return;
        _checkingUpdate = true;
        _updateItem.Text = "Checking for updates…";
        _updateItem.Enabled = false;
        try
        {
            var info = await UpdateCheck.CheckAsync();
            if (_disposed)
                return;
            if (info != null && ReleaseClient.IsNewer(info.Version))
            {
                OnUpdateAvailable(info);
                UpdateWindow.Offer(info);
            }
            else
            {
                _updateItem.Text = "Check for updates…";
                Balloon(Brand.Name, $"{Brand.Name} v{ReleaseClient.Display} is up to date.");
            }
        }
        catch (Exception ex)
        {
            if (!_disposed)
            {
                _updateItem.Text = "Check for updates…";
                Balloon(Brand.Name, "Update check failed: " + ex.Message);
            }
        }
        finally
        {
            _checkingUpdate = false;
            if (!_disposed)
            {
                try { _updateItem.Enabled = true; } catch { /* disposed */ }
            }
        }
    }

    private void RefreshIcon()
    {
        try
        {
            _icon.Visible = false;
            _icon.Visible = true;
        }
        catch
        {
            // The icon can already be gone if the app is exiting.
        }
    }

    public void Balloon(string title, string text)
    {
        if (_disposed || string.IsNullOrWhiteSpace(text))
            return;
        try
        {
            _icon.BalloonTipTitle = string.IsNullOrWhiteSpace(title) ? Brand.Name : title;
            _icon.BalloonTipText = text.Length > 240 ? text[..240] : text;
            _icon.ShowBalloonTip(2500);
        }
        catch
        {
            // Tray icon may already be disposed during shutdown.
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        UpdateCheck.UpdateAvailable -= OnUpdateAvailable;
        _icon.Visible = false;
        _icon.Dispose();
        _currentIcon.Dispose();
        _menu.Dispose();
    }

    private void ShowSettings()
    {
        RunOnWpf(() =>
        {
            foreach (System.Windows.Window window in System.Windows.Application.Current.Windows)
            {
                if (window is SettingsWindow settings)
                {
                    settings.Activate();
                    return;
                }
            }
            new SettingsWindow(_state).Show();
        });
    }

    private static bool ClipboardHasImage()
    {
        try
        {
            return Clipboard.ContainsImage() || Clipboard.ContainsData("PNG");
        }
        catch
        {
            return false;
        }
    }

    private void PinFromClipboard()
    {
        RunOnWpf(() =>
        {
            var image = ImageFile.TryReadClipboardImage();
            if (image == null)
            {
                Balloon(Brand.Name, "No image in clipboard.");
                return;
            }
            var pin = new PinnedWindow(image, _state);
            pin.Show();
            pin.Activate();
        });
    }

    private void RebuildDynamicItems()
    {
        ApplyMenuTheme(_menu);
        ApplyShortcut(_areaItem, CaptureAction.Area);
        ApplyShortcut(_repeatLast, CaptureAction.RepeatLastArea);
        ApplyShortcut(_windowItem, CaptureAction.Window);
        ApplyShortcut(_fullScreenItem, CaptureAction.FullScreen);
        ApplyShortcut(_scrollingItem, CaptureAction.Scrolling);
        ApplyShortcut(_ocrItem, CaptureAction.Ocr);
        ApplyShortcut(_recordVideoItem, CaptureAction.RecordVideo);
        ApplyShortcut(_recordGifItem, CaptureAction.RecordGif);

        var last = _state.Settings.LastArea;
        if (last != null && last.IsValid)
        {
            _repeatLast.Enabled = true;
            _repeatLast.Text = $"Repeat last area ({last.Width}×{last.Height})";
        }
        else
        {
            _repeatLast.Enabled = false;
            _repeatLast.Text = "Repeat last area";
        }

        int count = _state.Recent.Items.Count;
        _recent.Text = count > 0 ? $"Recent captures ({count})" : "Recent captures";
        _pinClipboardItem.Enabled = ClipboardHasImage();
        _combineItem.Text = count >= 2 ? "Combine shots…" : "Combine shots… (need 2+)";
        _combineItem.Enabled = count >= 2;

        ClearRecentDropdownItems();
        if (count == 0)
        {
            _recent.DropDownItems.Add(Item("Nothing captured yet", () => { }, withDisabled: true));
            return;
        }
        foreach (var capture in _state.Recent.Items)
        {
            Guid captureId = capture.Id;
            _recent.DropDownItems.Add(Item(capture.Label, () => RunOnWpf(() =>
            {
                var found = _state.Recent.Find(captureId);
                if (found != null)
                    EditorWindow.Open(found.DecodePixelBuffer(), found, _state);
            })));
        }
        _recent.DropDownItems.Add(new ToolStripSeparator());
        if (count >= 2)
            _recent.DropDownItems.Add(Item("Combine shots (Before / After)…", () => RunOnWpf(() => CombineShotsWindow.Launch(_state))));
        _recent.DropDownItems.Add(Item("Clear recent list", () =>
        {
            _state.Recent.Clear();
            ClearRecentDropdownItems();
        }));
    }

    private void ClearRecentDropdownItems()
    {
        for (int i = _recent.DropDownItems.Count - 1; i >= 0; i--)
        {
            var old = _recent.DropDownItems[i];
            _recent.DropDownItems.RemoveAt(i);
            old.Dispose();
        }
    }

    private void ApplyShortcut(ToolStripMenuItem item, CaptureAction action)
    {
        var gesture = _state.Settings.GestureFor(action);
        item.ShortcutKeyDisplayString = gesture.IsEmpty ? "" : gesture.Display;
    }

    private static ContextMenuStrip CreatePopupMenu()
    {
        var menu = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            ShowImageMargin = false,
            Font = MenuFont,
            BackColor = MenuTheme.Surface,
            ForeColor = MenuTheme.TextPrimary,
            Padding = new Padding(5, 5, 5, 5)
        };
        AttachRoundedChrome(menu);
        return menu;
    }

    private static ToolStripMenuItem SubmenuItem(string text)
    {
        var item = new ToolStripMenuItem(text)
        {
            ForeColor = MenuTheme.TextPrimary,
            Font = MenuFont,
            Padding = new Padding(5, 4, 6, 4)
        };
        item.DropDown.Renderer = new DarkMenuRenderer();
        item.DropDown.BackColor = MenuTheme.Surface;
        item.DropDown.ForeColor = MenuTheme.TextPrimary;
        item.DropDown.Font = MenuFont;
        item.DropDown.Padding = new Padding(5, 5, 5, 5);
        if (item.DropDown is ToolStripDropDownMenu dropMenu)
            dropMenu.ShowImageMargin = false;
        AttachRoundedChrome(item.DropDown);
        return item;
    }

    private static void AttachRoundedChrome(ToolStripDropDown dropDown)
    {
        dropDown.HandleCreated += (_, _) => WindowChrome.UseDarkPopup(dropDown.Handle);
        dropDown.Opening += (_, _) =>
        {
            if (dropDown.IsHandleCreated)
                WindowChrome.UseDarkPopup(dropDown.Handle);
        };
    }

    private static string ClampTooltip(string text) => text.Length > 63 ? text[..63] : text;

    private ToolStripMenuItem Add(string text, Action action)
    {
        var item = Item(text, action);
        _menu.Items.Add(item);
        return item;
    }

    private static ToolStripMenuItem Item(string text, Action action, bool withDisabled = false)
    {
        var item = new ToolStripMenuItem(text)
        {
            ForeColor = MenuTheme.TextPrimary,
            Font = MenuFont,
            Padding = new Padding(5, 4, 6, 4),
            Enabled = !withDisabled
        };
        item.Click += (_, _) => action();
        return item;
    }

    private static class MenuTheme
    {
        public static Color Surface => Palette.IsLight ? Color.FromArgb(247, 249, 252) : Color.FromArgb(31, 32, 36);
        public static Color BorderColor => Palette.IsLight ? Color.FromArgb(196, 206, 218) : Color.FromArgb(52, 55, 62);
        public static Color SeparatorColor => Palette.IsLight ? Color.FromArgb(216, 223, 232) : Color.FromArgb(48, 51, 58);
        public static Color HoverFill => Palette.IsLight ? Color.FromArgb(228, 234, 242) : Color.FromArgb(51, 54, 60);
        public static Color HoverBorder => Palette.IsLight ? Color.FromArgb(204, 214, 226) : Color.FromArgb(72, 77, 86);
        public static Color PressedFill => Palette.IsLight ? Color.FromArgb(214, 222, 232) : Color.FromArgb(61, 65, 72);
        public static Color TextPrimary => Palette.IsLight ? Color.FromArgb(17, 24, 39) : Color.FromArgb(242, 243, 245);
        public static Color TextShortcut => Palette.IsLight ? Color.FromArgb(107, 114, 128) : Color.FromArgb(128, 134, 146);
        public static Color TextDisabled => Palette.IsLight ? Color.FromArgb(156, 163, 175) : Color.FromArgb(100, 104, 112);
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColors())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var brush = new SolidBrush(MenuTheme.Surface);
            e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(MenuTheme.BorderColor, 1);
            var rect = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
            e.Graphics.DrawRectangle(pen, rect);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled)
                return;
            var g = e.Graphics;
            var prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(2, 1, Math.Max(4, e.Item.Width - 5), Math.Max(4, e.Item.Height - 3));
            using var path = RoundedRect(rect, 6);
            using var fill = new SolidBrush(MenuTheme.HoverFill);
            using var stroke = new Pen(MenuTheme.HoverBorder, 1);
            g.FillPath(fill, path);
            g.DrawPath(stroke, path);
            g.SmoothingMode = prev;
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var pen = new Pen(MenuTheme.SeparatorColor, 1);
            e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            var g = e.Graphics;
            var prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color color = e.Item is { Enabled: false } ? MenuTheme.TextDisabled : MenuTheme.TextShortcut;
            int cx = e.ArrowRectangle.Left + e.ArrowRectangle.Width / 2;
            int cy = e.ArrowRectangle.Top + e.ArrowRectangle.Height / 2;
            using var pen = new Pen(color, 1.4f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            g.DrawLines(pen, new[]
            {
                new PointF(cx - 2.0f, cy - 3.4f),
                new PointF(cx + 1.6f, cy),
                new PointF(cx - 2.0f, cy + 3.4f)
            });
            g.SmoothingMode = prev;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            bool isShortcut = e.Item is ToolStripMenuItem mi
                && !string.IsNullOrEmpty(mi.ShortcutKeyDisplayString)
                && string.Equals(e.Text, mi.ShortcutKeyDisplayString, StringComparison.Ordinal);

            if (isShortcut)
            {
                e.TextFont = ShortcutFont;
                e.TextColor = e.Item.Enabled ? MenuTheme.TextShortcut : MenuTheme.TextDisabled;
            }
            else if (!e.Item.Enabled)
            {
                e.TextColor = MenuTheme.TextDisabled;
            }
            else
            {
                e.TextColor = MenuTheme.TextPrimary;
            }

            base.OnRenderItemText(e);
        }

        private static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    private sealed class DarkColors : ProfessionalColorTable
    {
        public override Color MenuItemSelected => MenuTheme.HoverFill;
        public override Color MenuItemBorder => MenuTheme.HoverBorder;
        public override Color ToolStripDropDownBackground => MenuTheme.Surface;
        public override Color ImageMarginGradientBegin => MenuTheme.Surface;
        public override Color ImageMarginGradientMiddle => MenuTheme.Surface;
        public override Color ImageMarginGradientEnd => MenuTheme.Surface;
        public override Color MenuBorder => MenuTheme.BorderColor;
        public override Color MenuItemSelectedGradientBegin => MenuTheme.HoverFill;
        public override Color MenuItemSelectedGradientEnd => MenuTheme.HoverFill;
        public override Color MenuItemPressedGradientBegin => MenuTheme.PressedFill;
        public override Color MenuItemPressedGradientMiddle => MenuTheme.PressedFill;
        public override Color MenuItemPressedGradientEnd => MenuTheme.PressedFill;
        public override Color SeparatorDark => MenuTheme.BorderColor;
        public override Color SeparatorLight => MenuTheme.BorderColor;
    }
}
