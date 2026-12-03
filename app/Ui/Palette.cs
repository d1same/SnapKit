using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace SnapKit;

internal static class Palette
{
    private static readonly ConcurrentDictionary<uint, SolidColorBrush> BrushCache = new();
    public static readonly FontFamily Font = new("Segoe UI");
    public static readonly FontFamily Mono = new("Consolas");

    // Permanent dark ink for annotation text/stroke contrast over bright drawing colors (independent of UI theme).
    public static readonly SolidColorBrush DarkInk = Freeze(0x15, 0x15, 0x15);

    private sealed class ThemeTokens
    {
        public required SolidColorBrush Bg { get; init; }
        public required SolidColorBrush Card { get; init; }
        public required SolidColorBrush Toolbar { get; init; }
        public required SolidColorBrush Group { get; init; }
        public required SolidColorBrush Elevated { get; init; }
        public required SolidColorBrush Hover { get; init; }
        public required SolidColorBrush Pressed { get; init; }
        public required SolidColorBrush Line { get; init; }
        public required SolidColorBrush LineStrong { get; init; }
        public required SolidColorBrush Divider { get; init; }
        public required SolidColorBrush Text { get; init; }
        public required SolidColorBrush TextBright { get; init; }
        public required SolidColorBrush Muted { get; init; }
        public required SolidColorBrush Subtle { get; init; }
        public required SolidColorBrush Ink { get; init; }
        public required SolidColorBrush Field { get; init; }
        public required SolidColorBrush ActiveSurface { get; init; }
        public required SolidColorBrush ActiveHover { get; init; }
        public required SolidColorBrush Copied { get; init; }
        public required SolidColorBrush CopiedSoft { get; init; }
        public required SolidColorBrush Warning { get; init; }
        public required SolidColorBrush Danger { get; init; }
        public required SolidColorBrush DangerSoft { get; init; }
        public required SolidColorBrush ScrollThumb { get; init; }
        public required SolidColorBrush ScrollThumbHover { get; init; }
        public required SolidColorBrush ScrollThumbDrag { get; init; }
        public required SolidColorBrush SelectionBg { get; init; }
        public required SolidColorBrush SelectionFg { get; init; }
    }

    // Style 3 Dark — Rich charcoal-graphite surfaces with crisp slate borders so floating rails
    // stay visually separated even over dark Windows apps (#1E1E1E / #202020).
    private static readonly ThemeTokens DarkTokens = new()
    {
        Bg = Freeze(0x14, 0x15, 0x17),
        Card = Freeze(0x1F, 0x20, 0x24),
        Toolbar = Freeze(0x1E, 0x20, 0x24, 0xF6),
        Group = Freeze(0x19, 0x1A, 0x1E),
        Elevated = Freeze(0x29, 0x2B, 0x30),
        Hover = Freeze(0x33, 0x36, 0x3C),
        Pressed = Freeze(0x3D, 0x41, 0x48),
        Line = Freeze(0x32, 0x35, 0x3C),
        LineStrong = Freeze(0x48, 0x4D, 0x56),
        Divider = Freeze(0x30, 0x33, 0x3A),
        Text = Freeze(0xF2, 0xF3, 0xF5),
        TextBright = Freeze(0xFF, 0xFF, 0xFF),
        Muted = Freeze(0x94, 0x99, 0xA3),
        Subtle = Freeze(0x6E, 0x73, 0x7D),
        Ink = Freeze(0x14, 0x15, 0x17),
        Field = Freeze(0x16, 0x17, 0x1A),
        ActiveSurface = Freeze(0xF2, 0xF3, 0xF5),
        ActiveHover = Freeze(0xFF, 0xFF, 0xFF),
        Copied = Freeze(0x22, 0xC5, 0x5E),
        CopiedSoft = Freeze(0x22, 0xC5, 0x5E, 0x24),
        Warning = Freeze(0xD4, 0xA7, 0x2C),
        Danger = Freeze(0xE5, 0x53, 0x53),
        DangerSoft = Freeze(0xE5, 0x53, 0x53, 0x22),
        ScrollThumb = Freeze(0x3E, 0x42, 0x4A),
        ScrollThumbHover = Freeze(0x55, 0x5B, 0x66),
        ScrollThumbDrag = Freeze(0x6F, 0x76, 0x84),
        SelectionBg = Freeze(0x4A, 0x4E, 0x57),
        SelectionFg = Freeze(0xFF, 0xFF, 0xFF)
    };

    // Style 3 Light — Cool slate-tinted alabaster surfaces with distinct #C2CCD8 borders so floating
    // toolbars, HUDs, and cards never blend invisibly into pure-white Windows apps or browsers.
    private static readonly ThemeTokens LightTokens = new()
    {
        Bg = Freeze(0xEA, 0xEE, 0xF3),
        Card = Freeze(0xF7, 0xF9, 0xFC),
        Toolbar = Freeze(0xF3, 0xF6, 0xFA, 0xF8),
        Group = Freeze(0xE3, 0xE8, 0xEF),
        Elevated = Freeze(0xE1, 0xE6, 0xEE),
        Hover = Freeze(0xD4, 0xDC, 0xE6),
        Pressed = Freeze(0xC5, 0xCF, 0xDC),
        Line = Freeze(0xC2, 0xCC, 0xD8),
        LineStrong = Freeze(0x94, 0xA3, 0xB8),
        Divider = Freeze(0xCC, 0xD5, 0xE1),
        Text = Freeze(0x11, 0x18, 0x27),
        TextBright = Freeze(0x03, 0x07, 0x12),
        Muted = Freeze(0x4B, 0x55, 0x63),
        Subtle = Freeze(0x64, 0x74, 0x8B),
        Ink = Freeze(0xF8, 0xFA, 0xFC),
        Field = Freeze(0xFF, 0xFF, 0xFF),
        ActiveSurface = Freeze(0x18, 0x18, 0x1B),
        ActiveHover = Freeze(0x27, 0x27, 0x2A),
        Copied = Freeze(0x16, 0xA3, 0x4A),
        CopiedSoft = Freeze(0x16, 0xA3, 0x4A, 0x1E),
        Warning = Freeze(0xB4, 0x53, 0x09),
        Danger = Freeze(0xDC, 0x26, 0x26),
        DangerSoft = Freeze(0xDC, 0x26, 0x26, 0x1A),
        ScrollThumb = Freeze(0xB4, 0xBF, 0xCE),
        ScrollThumbHover = Freeze(0x94, 0xA3, 0xB8),
        ScrollThumbDrag = Freeze(0x64, 0x74, 0x8B),
        SelectionBg = Freeze(0xCB, 0xD5, 0xE1),
        SelectionFg = Freeze(0x11, 0x18, 0x27)
    };

    private static ThemeTokens _active = DarkTokens;

    public static AppTheme Mode { get; private set; } = AppTheme.Dark;
    public static bool IsLight => ReferenceEquals(_active, LightTokens);
    public static event Action? ThemeChanged;

    public static SolidColorBrush Bg => _active.Bg;
    public static SolidColorBrush Card => _active.Card;
    public static SolidColorBrush Toolbar => _active.Toolbar;
    public static SolidColorBrush Group => _active.Group;
    public static SolidColorBrush Elevated => _active.Elevated;
    public static SolidColorBrush Hover => _active.Hover;
    public static SolidColorBrush Pressed => _active.Pressed;
    public static SolidColorBrush Line => _active.Line;
    public static SolidColorBrush LineStrong => _active.LineStrong;
    public static SolidColorBrush Divider => _active.Divider;
    public static SolidColorBrush Text => _active.Text;
    public static SolidColorBrush TextBright => _active.TextBright;
    public static SolidColorBrush Muted => _active.Muted;
    public static SolidColorBrush Subtle => _active.Subtle;
    public static SolidColorBrush Ink => _active.Ink;
    public static SolidColorBrush Field => _active.Field;
    public static SolidColorBrush ActiveSurface => _active.ActiveSurface;
    public static SolidColorBrush ActiveHover => _active.ActiveHover;
    public static SolidColorBrush Copied => _active.Copied;
    public static SolidColorBrush CopiedSoft => _active.CopiedSoft;
    public static SolidColorBrush Warning => _active.Warning;
    public static SolidColorBrush Danger => _active.Danger;
    public static SolidColorBrush DangerSoft => _active.DangerSoft;

    // Annotation ink swatches (for drawing on screenshots)
    public static readonly string[] Swatches =
    {
        "#FF3B30", "#FF9F0A", "#FFE14A", "#30D158", "#0A84FF", "#BF5AF2", "#F2F2F2", "#151515"
    };

    public static bool DetectSystemLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int val)
                return val == 1;
        }
        catch
        {
            // Default to Dark when registry key is unavailable.
        }
        return false;
    }

    public static void Apply(AppTheme theme)
    {
        Mode = theme;
        bool wantLight = theme switch
        {
            AppTheme.Light => true,
            AppTheme.Dark => false,
            AppTheme.System => DetectSystemLight(),
            _ => false
        };
        bool changed = wantLight != IsLight;
        _active = wantLight ? LightTokens : DarkTokens;
        ApplyResources();
        if (changed)
            ThemeChanged?.Invoke();
    }

    public static void RefreshForSystemChange()
    {
        if (Mode == AppTheme.System)
            Apply(AppTheme.System);
    }

    public static void ApplyResources()
    {
        var resources = Application.Current?.Resources;
        if (resources == null)
            return;
        resources["SnapKit.Card"] = _active.Card;
        resources["SnapKit.Text"] = _active.Text;
        resources["SnapKit.Line"] = _active.Line;
        resources["SnapKit.Elevated"] = _active.Elevated;
        resources["SnapKit.ScrollThumb"] = _active.ScrollThumb;
        resources["SnapKit.ScrollThumbHover"] = _active.ScrollThumbHover;
        resources["SnapKit.ScrollThumbDrag"] = _active.ScrollThumbDrag;
        resources["SnapKit.SelectionBg"] = _active.SelectionBg;
        resources["SnapKit.SelectionFg"] = _active.SelectionFg;
        resources["SnapKit.TooltipShadowOpacity"] = IsLight ? 0.22 : 0.45;
    }

    public static SolidColorBrush Freeze(byte r, byte g, byte b, byte a = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    public static Color Rgb(string hex, byte alpha = 255)
    {
        if (!HexColor.TryParse(hex, out var r, out var g, out var b))
            return Color.FromArgb(alpha, 255, 59, 48);
        return Color.FromArgb(alpha, r, g, b);
    }

    public static SolidColorBrush Brush(string hex, byte alpha = 255)
    {
        var c = Rgb(hex, alpha);
        uint key = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        if (BrushCache.TryGetValue(key, out var existing))
            return existing;
        if (BrushCache.Count >= 512)
            BrushCache.Clear();
        return BrushCache.GetOrAdd(key, _ => Freeze(c.R, c.G, c.B, c.A));
    }
}
