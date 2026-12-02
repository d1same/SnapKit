using System.Text.Json;
using System.Text.Json.Serialization;

namespace SnapKit;

public static class SettingsStore
{
    private static readonly object SaveLock = new();
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string DirectoryPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Brand.Name);

    public static string FilePath => Path.Combine(DirectoryPath, "settings.json");

    public static AppSettings Load() => Load(FilePath);

    public static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return AppSettings.CreateDefault();
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? AppSettings.CreateDefault();
            var defaults = AppSettings.CreateDefault();
            settings.Area ??= defaults.Area;
            settings.Window ??= defaults.Window;
            settings.FullScreen ??= defaults.FullScreen;
            settings.Scrolling ??= defaults.Scrolling;
            settings.Ocr ??= defaults.Ocr;
            settings.RepeatLastArea ??= defaults.RepeatLastArea;
            settings.RecordVideo ??= defaults.RecordVideo;
            settings.RecordGif ??= defaults.RecordGif;
            settings.RecordVideoFps = Math.Clamp(settings.RecordVideoFps <= 0 ? defaults.RecordVideoFps : settings.RecordVideoFps, 10, 60);
            settings.RecordGifFps = Math.Clamp(settings.RecordGifFps <= 0 ? defaults.RecordGifFps : settings.RecordGifFps, 5, 25);
            settings.LastColorHex = HexColor.Normalize(settings.LastColorHex, "#FF3B30");
            settings.LastStroke = Math.Clamp(settings.LastStroke <= 0 ? 3 : settings.LastStroke, 1, 16);
            settings.LastFontSize = Math.Clamp(settings.LastFontSize <= 0 ? 18 : settings.LastFontSize, 8, 72);
            settings.QuickSaveFolder ??= "";
            settings.LastTool = string.IsNullOrWhiteSpace(settings.LastTool) ? "Arrow" : settings.LastTool;
            if (!Enum.IsDefined(settings.Theme))
                settings.Theme = AppTheme.Dark;
            if (AppSettings.ApplyStartupDefault(settings))
            {
                try
                {
                    Save(settings, path);
                }
                catch
                {
                    // The in-memory setting still starts the app if the file is locked.
                }
            }
            return settings;
        }
        catch
        {
            TryBackupCorrupt(path);
            return AppSettings.CreateDefault();
        }
    }

    public static void Save(AppSettings settings) => Save(settings, FilePath);

    public static void Save(AppSettings settings, string path)
    {
        lock (SaveLock)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            string json = JsonSerializer.Serialize(settings, Json);
            string tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(fs, new System.Text.UTF8Encoding(false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    fs.Flush(flushToDisk: true);
                }
                File.Move(tmp, path, overwrite: true);
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw;
            }
        }
    }

    private static void TryBackupCorrupt(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Copy(path, path + ".corrupt", overwrite: true);
        }
        catch { /* best effort */ }
    }
}
