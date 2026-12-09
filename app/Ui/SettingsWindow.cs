using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SnapKit;

internal sealed class SettingsWindow : Window
{
    private readonly AppState _state;
    private readonly Dictionary<CaptureAction, TextBlock> _labels = new();
    private readonly TextBlock _note;
    private readonly TextBlock _quickFolder;
    private readonly TextBlock _updateStatus;
    private CaptureAction? _listening;
    private Button? _listeningButton;
    private KeyChordListener? _hook;

    public SettingsWindow(AppState state)
    {
        _state = state;
        Title = Brand.Name + " Settings";
        Width = 600;
        Height = 680;
        MinWidth = 520;
        MinHeight = 460;
        Background = Palette.Bg;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.CanResize;

        var stack = new StackPanel { Margin = new Thickness(22, 18, 22, 22) };

        // Header
        var header = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
        header.Children.Add(new TextBlock
        {
            Text = Brand.Name + " Settings",
            Foreground = Palette.Text,
            FontFamily = Palette.Font,
            FontSize = 21,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        var versionPill = UiChrome.Pill("v" + ReleaseClient.Display, Palette.Elevated, Palette.Text, Palette.Line, mono: true);
        versionPill.Margin = new Thickness(10, 2, 0, 0);
        header.Children.Add(versionPill);
        stack.Children.Add(header);

        // Appearance Card
        stack.Children.Add(UiChrome.SectionLabel("Appearance"));
        var themeRow = new Grid { Margin = new Thickness(4, 2, 4, 2) };
        themeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        themeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var themeLabels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        themeLabels.Children.Add(new TextBlock
        {
            Text = "Theme",
            Foreground = Palette.Text,
            FontFamily = Palette.Font,
            FontSize = 13.5
        });
        themeLabels.Children.Add(new TextBlock
        {
            Text = "Dark, Light, or follow Windows. Both themes keep crisp borders so toolbars stand out on any background.",
            Foreground = Palette.Muted,
            FontFamily = Palette.Font,
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 14, 0)
        });

        var themeSwitchRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (mode, label) in new[] { (AppTheme.Dark, "Dark"), (AppTheme.Light, "Light"), (AppTheme.System, "System") })
        {
            var captured = mode;
            bool active = state.Settings.Theme == mode;
            var chip = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(11, 5, 11, 5),
                Margin = new Thickness(1, 0, 1, 0),
                Background = active ? Palette.ActiveSurface : System.Windows.Media.Brushes.Transparent,
                Cursor = Cursors.Hand,
                SnapsToDevicePixels = true,
                Child = new TextBlock
                {
                    Text = label,
                    Foreground = active ? Palette.Ink : Palette.Muted,
                    FontFamily = Palette.Font,
                    FontSize = 12,
                    FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            chip.MouseEnter += (_, _) => { if (!active) chip.Background = Palette.Hover; };
            chip.MouseLeave += (_, _) => { if (!active) chip.Background = System.Windows.Media.Brushes.Transparent; };
            chip.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (_state.Settings.Theme == captured)
                    return;
                _state.Settings.Theme = captured;
                _state.SaveSettings();
                Palette.Apply(captured);
                _state.Tray?.RefreshTheme();
                ReopenWithTheme();
            };
            themeSwitchRow.Children.Add(chip);
        }
        var themeSwitch = new Border
        {
            Background = Palette.Group,
            BorderBrush = Palette.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = themeSwitchRow
        };
        Grid.SetColumn(themeLabels, 0);
        Grid.SetColumn(themeSwitch, 1);
        themeRow.Children.Add(themeLabels);
        themeRow.Children.Add(themeSwitch);
        stack.Children.Add(UiChrome.Card(themeRow, new Thickness(12, 10, 12, 10)));

        // Shortcuts Card
        stack.Children.Add(UiChrome.SectionLabel("Global shortcuts"));
        var shortcutsContent = new StackPanel();
        shortcutsContent.Children.Add(new TextBlock
        {
            Text = "Click Change, then press your shortcut. Press Esc to clear it.",
            Foreground = Palette.Muted,
            FontFamily = Palette.Font,
            FontSize = 12,
            Margin = new Thickness(2, 0, 0, 8)
        });
        var actions = new[]
        {
            CaptureAction.Area,
            CaptureAction.Window,
            CaptureAction.FullScreen,
            CaptureAction.Scrolling,
            CaptureAction.Ocr,
            CaptureAction.RepeatLastArea,
            CaptureAction.RecordVideo,
            CaptureAction.RecordGif
        };
        for (int i = 0; i < actions.Length; i++)
        {
            if (i > 0)
                shortcutsContent.Children.Add(Hairline());
            shortcutsContent.Children.Add(ShortcutRow(actions[i]));
        }
        if (HotkeyHost.IsWindowsSnippingPrintScreenEnabled())
        {
            shortcutsContent.Children.Add(Hairline());
            var snipRow = new Grid { Margin = new Thickness(2, 8, 2, 4) };
            snipRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            snipRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var snipText = new TextBlock
            {
                Text = "Windows Snipping Tool is enabled on PrtSc. SnapKit intercepts it automatically, or disable it in Windows for admin apps too.",
                Foreground = Palette.Muted,
                FontFamily = Palette.Font,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };
            var disableSnip = UiChrome.CreateButton("Disable in Windows", ButtonTone.Secondary, minWidth: 132);
            disableSnip.Padding = new Thickness(10, 5, 10, 5);
            disableSnip.FontSize = 12;
            disableSnip.Click += (_, _) =>
            {
                if (HotkeyHost.DisableWindowsSnippingPrintScreen())
                {
                    _state.Hotkeys.RegisterAll();
                    snipText.Text = "Disabled Windows Snipping Tool on PrtSc.";
                    snipText.Foreground = Palette.Text;
                    disableSnip.Visibility = Visibility.Collapsed;
                }
                else
                {
                    snipText.Text = "Could not update Windows setting. Disable it in Windows Settings → Accessibility → Keyboard.";
                    snipText.Foreground = Palette.Danger;
                }
            };
            Grid.SetColumn(snipText, 0);
            Grid.SetColumn(disableSnip, 1);
            snipRow.Children.Add(snipText);
            snipRow.Children.Add(disableSnip);
            shortcutsContent.Children.Add(snipRow);
        }
        stack.Children.Add(UiChrome.Card(shortcutsContent, new Thickness(14, 10, 14, 10)));

        // Recording Card
        stack.Children.Add(UiChrome.SectionLabel("Recording (MP4 & GIF)"));
        var recordingContent = new StackPanel();
        recordingContent.Children.Add(UiChrome.ToggleRow(
            "Show cursor & click rings",
            "Composite pointer cursor and click highlight ripples into recordings.",
            state.Settings.RecordShowCursor,
            value =>
            {
                state.Settings.RecordShowCursor = value;
                state.SaveSettings();
            }));
        recordingContent.Children.Add(Hairline());
        recordingContent.Children.Add(UiChrome.ToggleRow(
            "Capture system audio (MP4)",
            "Record desktop playback audio via Windows WASAPI loopback.",
            state.Settings.RecordSystemAudio,
            value =>
            {
                state.Settings.RecordSystemAudio = value;
                state.SaveSettings();
            }));
        recordingContent.Children.Add(Hairline());
        recordingContent.Children.Add(UiChrome.ToggleRow(
            "Capture microphone (MP4)",
            "Mix your default microphone into MP4 recordings.",
            state.Settings.RecordMicAudio,
            value =>
            {
                state.Settings.RecordMicAudio = value;
                state.SaveSettings();
            }));
        recordingContent.Children.Add(Hairline());
        recordingContent.Children.Add(UiChrome.ToggleRow(
            "3-2-1 countdown before recording",
            "Show a brief 3-second countdown inside the frame before recording begins.",
            state.Settings.RecordCountdown,
            value =>
            {
                state.Settings.RecordCountdown = value;
                state.SaveSettings();
            }));
        stack.Children.Add(UiChrome.Card(recordingContent, new Thickness(10, 6, 10, 6)));

        // Behavior Card
        stack.Children.Add(UiChrome.SectionLabel("Behavior"));
        var behaviorContent = new StackPanel();
        behaviorContent.Children.Add(UiChrome.ToggleRow(
            "Start with Windows",
            "Keep SnapKit ready in the system tray when you sign in.",
            state.Settings.StartWithWindows,
            value =>
            {
                state.Settings.StartWithWindows = value;
                state.SaveSettings();
            }));
        behaviorContent.Children.Add(Hairline());
        behaviorContent.Children.Add(UiChrome.ToggleRow(
            "Capture flash",
            "Brief white flash when grabbing the screen.",
            state.Settings.CaptureFlash,
            value =>
            {
                state.Settings.CaptureFlash = value;
                state.SaveSettings();
            }));
        behaviorContent.Children.Add(Hairline());
        behaviorContent.Children.Add(UiChrome.ToggleRow(
            "Shutter sound",
            "Play a soft camera click on capture.",
            state.Settings.ShutterSound,
            value =>
            {
                state.Settings.ShutterSound = value;
                state.SaveSettings();
            }));
        behaviorContent.Children.Add(Hairline());
        behaviorContent.Children.Add(UiChrome.ToggleRow(
            "Close shot on click-away",
            "Clicking outside an active screenshot closes it automatically.",
            state.Settings.CloseOnClickAway,
            value =>
            {
                state.Settings.CloseOnClickAway = value;
                state.SaveSettings();
            }));
        stack.Children.Add(UiChrome.Card(behaviorContent, new Thickness(10, 6, 10, 6)));

        // Quick Save Card
        stack.Children.Add(UiChrome.SectionLabel("Quick save (Ctrl+Shift+S)"));
        _quickFolder = new TextBlock
        {
            Text = ImageFile.ResolveQuickSaveFolder(state.Settings.QuickSaveFolder),
            Foreground = Palette.Text,
            FontFamily = Palette.Mono,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var chooseFolder = UiChrome.ActionButton("Choose…", PickQuickSaveFolder, ButtonTone.Secondary, minWidth: 84);
        var resetFolder = UiChrome.ActionButton("Reset", ResetQuickSaveFolder, ButtonTone.Ghost, minWidth: 64);
        resetFolder.Margin = new Thickness(6, 0, 0, 0);
        var folderRow = new Grid();
        folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_quickFolder, 0);
        Grid.SetColumn(chooseFolder, 1);
        Grid.SetColumn(resetFolder, 2);
        folderRow.Children.Add(_quickFolder);
        folderRow.Children.Add(chooseFolder);
        folderRow.Children.Add(resetFolder);

        var quickSaveContent = new StackPanel();
        quickSaveContent.Children.Add(new TextBlock
        {
            Text = "Instant PNG save location without opening a file dialog.",
            Foreground = Palette.Muted,
            FontFamily = Palette.Font,
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        });
        quickSaveContent.Children.Add(folderRow);
        stack.Children.Add(UiChrome.Card(quickSaveContent));

        // Updates Card
        stack.Children.Add(UiChrome.SectionLabel("Updates"));
        _updateStatus = new TextBlock
        {
            Text = PackagedRuntime.IsPackaged
                ? $"Running {Brand.Name} v{ReleaseClient.Display} from Microsoft Store. Updates are managed automatically."
                : UpdateCheck.Available is { } available
                    ? $"Update {available.Tag} is available."
                    : $"Running {Brand.Name} v{ReleaseClient.Display} from {ReleaseClient.Owner}/{ReleaseClient.Repo}.",
            Foreground = !PackagedRuntime.IsPackaged && UpdateCheck.Available != null ? Palette.Text : Palette.Muted,
            FontFamily = Palette.Font,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (PackagedRuntime.IsPackaged)
        {
            stack.Children.Add(UiChrome.Card(_updateStatus));
        }
        else
        {
            var check = UiChrome.CreateButton(
                UpdateCheck.Available != null ? "View update" : "Check for updates",
                UpdateCheck.Available != null ? ButtonTone.Primary : ButtonTone.Secondary,
                minWidth: 132);
            check.Click += async (_, _) =>
            {
                if (UpdateCheck.Available is { } pending)
                {
                    UpdateWindow.Offer(pending);
                    return;
                }
                check.IsEnabled = false;
                check.Content = "Checking…";
                _updateStatus.Foreground = Palette.Muted;
                _updateStatus.Text = "Checking GitHub for the latest release…";
                string message = await UpdateWindow.CheckNow(this);
                _updateStatus.Text = message;
                _updateStatus.Foreground = UpdateCheck.Available != null ? Palette.Text : Palette.Muted;
                check.Content = UpdateCheck.Available != null ? "View update" : "Check for updates";
                check.IsEnabled = true;
            };
            var updateRow = new Grid();
            updateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            updateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(_updateStatus, 0);
            Grid.SetColumn(check, 1);
            updateRow.Children.Add(_updateStatus);
            updateRow.Children.Add(check);
            stack.Children.Add(UiChrome.Card(updateRow));
        }

        _note = new TextBlock
        {
            Text = $"Settings saved in {SettingsStore.FilePath}. SnapKit intercepts PrtSc directly while running.",
            Foreground = Palette.Subtle,
            FontFamily = Palette.Font,
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 14, 2, 0)
        };
        stack.Children.Add(_note);

        Content = new ScrollViewer
        {
            Content = stack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Palette.Bg
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _listening == null)
            {
                Close();
                e.Handled = true;
            }
        };
        SourceInitialized += (_, _) => WindowChrome.UseDarkTitle(this);
        Closed += (_, _) =>
        {
            bool wasListening = _listening != null;
            StopListening();
            if (wasListening)
                _state.Hotkeys.RegisterAll();
        };
    }

    private void PickQuickSaveFolder()
    {
        using var suspend = WindowChrome.SuspendTopmost(this);
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose Quick Save folder",
            InitialDirectory = ImageFile.ResolveQuickSaveFolder(_state.Settings.QuickSaveFolder)
        };
        if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FolderName))
            return;
        _state.Settings.QuickSaveFolder = dialog.FolderName;
        _quickFolder.Text = dialog.FolderName;
        _state.SaveSettings();
        _note.Foreground = Palette.Muted;
        _note.Text = "Quick Save folder updated.";
    }

    private void ResetQuickSaveFolder()
    {
        _state.Settings.QuickSaveFolder = "";
        _quickFolder.Text = ImageFile.DefaultQuickSaveFolder;
        _state.SaveSettings();
        _note.Foreground = Palette.Muted;
        _note.Text = "Quick Save folder reset to default.";
    }

    private UIElement ShortcutRow(CaptureAction action)
    {
        var label = new TextBlock
        {
            Text = _state.Settings.GestureFor(action).Display,
            Foreground = Palette.Text,
            FontFamily = Palette.Mono,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        _labels[action] = label;

        var keycap = new Border
        {
            Background = Palette.Field,
            BorderBrush = Palette.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(9, 4, 9, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Child = label
        };

        var button = UiChrome.CreateButton("Change", ButtonTone.Secondary, minWidth: 88);
        button.Padding = new Thickness(10, 5, 10, 5);
        button.FontSize = 12;
        button.Click += (_, _) => BeginListen(action, button);

        var grid = new Grid { Margin = new Thickness(2, 6, 2, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(165) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var name = new TextBlock
        {
            Text = NameOf(action),
            Foreground = Palette.Text,
            FontFamily = Palette.Font,
            FontSize = 13.5,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(name, 0);
        Grid.SetColumn(keycap, 1);
        Grid.SetColumn(button, 2);
        grid.Children.Add(name);
        grid.Children.Add(keycap);
        grid.Children.Add(button);
        return grid;
    }

    private void BeginListen(CaptureAction action, Button button)
    {
        StopListening();
        _listening = action;
        _listeningButton = button;
        button.Content = "Press keys…";
        button.Background = Palette.ActiveSurface;
        button.Foreground = Palette.Ink;
        _state.Hotkeys.Unregister();
        _hook = new KeyChordListener();
        _hook.Captured += gesture => Dispatcher.BeginInvoke(() => ApplyGesture(action, gesture, button));
        if (!_hook.Start())
        {
            StopListening();
            _state.Hotkeys.RegisterAll();
            _note.Foreground = Palette.Danger;
            _note.Text = "Couldn't capture keyboard input. Try again.";
        }
    }

    private void ApplyGesture(CaptureAction action, HotkeyGesture gesture, Button button)
    {
        StopListening();
        var conflict = _state.Settings.Gestures()
            .FirstOrDefault(pair => pair.Action != action && !gesture.IsEmpty && pair.Gesture.EqualsGesture(gesture));
        if (conflict.Gesture != null)
        {
            _note.Text = $"That shortcut is already used by {NameOf(conflict.Action)}.";
            _note.Foreground = Palette.Danger;
            _state.Hotkeys.RegisterAll();
            return;
        }
        _state.Settings.SetGesture(action, gesture);
        _labels[action].Text = gesture.Display;
        var failed = _state.SaveSettings();
        if (failed.Count > 0)
        {
            _note.Foreground = Palette.Danger;
            _note.Text = "Couldn't register " + string.Join(", ", failed) + ". Another app may already own that key.";
            return;
        }
        _note.Foreground = Palette.Text;
        _note.Text = "Shortcut saved.";
    }

    private void ReopenWithTheme()
    {
        double left = Left;
        double top = Top;
        double width = ActualWidth > 0 ? ActualWidth : Width;
        double height = ActualHeight > 0 ? ActualHeight : Height;
        bool wasListening = _listening != null;
        StopListening();
        if (wasListening)
            _state.Hotkeys.RegisterAll();
        var fresh = new SettingsWindow(_state)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = left,
            Top = top,
            Width = width,
            Height = height
        };
        fresh.Show();
        fresh.Activate();
        Close();
    }

    private void StopListening()
    {
        _hook?.Dispose();
        _hook = null;
        _listening = null;
        if (_listeningButton != null)
        {
            _listeningButton.Content = "Change";
            _listeningButton.Background = Palette.Elevated;
            _listeningButton.Foreground = Palette.Text;
            _listeningButton = null;
        }
    }

    private static Border Hairline() => new()
    {
        Height = 1,
        Background = Palette.Divider,
        Margin = new Thickness(4, 2, 4, 2)
    };

    private static string NameOf(CaptureAction action) => action switch
    {
        CaptureAction.Area => "Area",
        CaptureAction.Window => "Window",
        CaptureAction.FullScreen => "Full screen",
        CaptureAction.Scrolling => "Scrolling capture",
        CaptureAction.Ocr => "OCR",
        CaptureAction.RepeatLastArea => "Repeat last area",
        CaptureAction.RecordVideo => "Record video (MP4)",
        CaptureAction.RecordGif => "Record GIF",
        _ => action.ToString()
    };
}
