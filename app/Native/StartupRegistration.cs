using Microsoft.Win32;
using Windows.ApplicationModel;

namespace SnapKit;

internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string PackagedTaskId = "SnapKitStartup";

    public static void Apply(bool enabled)
    {
        if (PackagedRuntime.IsPackaged)
        {
            _ = ApplyPackagedAsync(enabled);
            return;
        }

        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)
            ?? throw new InvalidOperationException("Couldn't open the Windows startup list.");
        if (!enabled)
        {
            key.DeleteValue(Brand.Name, throwOnMissingValue: false);
            return;
        }

        var path = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException("Couldn't find the app path to register startup.");
        key.SetValue(Brand.Name, $"\"{path}\"");
    }

    private static async Task ApplyPackagedAsync(bool enabled)
    {
        try
        {
            var task = await StartupTask.GetAsync(PackagedTaskId);
            if (enabled)
            {
                // DisabledByUser cannot be re-enabled programmatically by Windows policy;
                // only request enable from the initial Disabled state.
                if (task.State == StartupTaskState.Disabled)
                    await task.RequestEnableAsync();
            }
            else
            {
                if (task.State == StartupTaskState.Enabled)
                    task.Disable();
            }
        }
        catch
        {
            // StartupTask may be disabled by group policy or Windows Settings.
        }
    }
}
