using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace SnapKit;

internal static class Installer
{
    public static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs",
        Brand.Name);

    public static string ExePath => Path.Combine(DirectoryPath, Brand.Name + ".exe");

    public static bool ShouldInstall()
    {
        if (PackagedRuntime.IsPackaged)
            return false;
        var current = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(current))
            return false;
        return !string.Equals(Path.GetFullPath(current), Path.GetFullPath(ExePath), StringComparison.OrdinalIgnoreCase);
    }

    public static void InstallAndRelaunch()
    {
        var current = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(current))
            return;

        bool updating = File.Exists(ExePath);
        string? error = null;
        InstallWindow.Run(updating, report =>
        {
            report(updating ? "Closing the running copy…" : "Preparing the install folder…", 15);
            Directory.CreateDirectory(DirectoryPath);
            StopOtherCopies();
            report("Copying " + Brand.Name + "…", 45);
            if (!TryReplace(current, ExePath))
            {
                error = "The installed " + Brand.Name + " file is still locked. End " + Brand.Name + " in Task Manager, then run this file again.";
                return;
            }

            report("Creating Start menu shortcut…", 80);
            try
            {
                CreateShortcut(ShortcutPath, ExePath);
                RegisterUninstall(ExePath);
            }
            catch
            {
                // The copy is in place. Shortcuts can be repaired by running the file again.
            }

            report(updating ? "Launching updated " + Brand.Name + "…" : "Launching " + Brand.Name + "…", 100);
            Thread.Sleep(220);
        });

        if (error != null)
        {
            System.Windows.MessageBox.Show(
                error,
                Brand.Name,
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            return;
        }

        string launchArg = updating ? "--updated" : "--first-run";
        Process.Start(new ProcessStartInfo(ExePath, launchArg) { UseShellExecute = true });
    }

    public static void Uninstall()
    {
        if (PackagedRuntime.IsPackaged)
            return;
        try { StartupRegistration.Apply(false); } catch { /* the startup value may already be gone */ }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall", writable: true);
            key?.DeleteSubKey(Brand.Name, throwOnMissingSubKey: false);
        }
        catch
        {
            // The uninstall entry is already gone.
        }

        try { if (File.Exists(ShortcutPath)) File.Delete(ShortcutPath); } catch { /* shortcut in use */ }

        StopOtherCopies();
        RemoveInstallFolder();
    }

    private static void RemoveInstallFolder()
    {
        if (!Directory.Exists(DirectoryPath))
            return;

        bool anyLocked = false;
        foreach (var file in Directory.EnumerateFiles(DirectoryPath, "*", SearchOption.AllDirectories))
        {
            try
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                anyLocked = true;
            }
        }

        try
        {
            if (!anyLocked && !Directory.EnumerateFileSystemEntries(DirectoryPath).Any())
            {
                Directory.Delete(DirectoryPath, recursive: false);
                return;
            }
        }
        catch
        {
            anyLocked = true;
        }

        // Standard (non-admin) users cannot use MOVEFILE_DELAY_UNTIL_REBOOT.
        // Spawn a detached silent cleanup cmd after this process exits to delete the self-locked install folder.
        if (anyLocked)
        {
            try
            {
                string fullDir = Path.GetFullPath(DirectoryPath);
                if (!fullDir.Contains('"') && Directory.Exists(fullDir))
                {
                    Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 3 127.0.0.1 >nul & rmdir /s /q \"{fullDir}\"")
                    {
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden,
                        UseShellExecute = false
                    });
                }
            }
            catch
            {
                // Best effort.
            }
        }
    }

    private static bool TryReplace(string source, string destination)
    {
        string tmp = destination + ".new";
        for (int attempt = 0; attempt < 8; attempt++)
        {
            try
            {
                if (File.Exists(destination))
                    File.SetAttributes(destination, FileAttributes.Normal);
                File.Copy(source, tmp, overwrite: true);
                File.Move(tmp, destination, overwrite: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                StopOtherCopies();
                Thread.Sleep(300);
            }
        }
        return false;
    }

    private static void StopOtherCopies()
    {
        string name = Path.GetFileNameWithoutExtension(ExePath);
        foreach (var process in Process.GetProcessesByName(name))
        {
            try
            {
                if (process.Id == Environment.ProcessId)
                    continue;
                process.Kill(entireProcessTree: true);
                process.WaitForExit(4000);
            }
            catch
            {
                // That copy has already exited.
            }
            finally
            {
                process.Dispose();
            }
        }
    }

    private static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        Brand.Name + ".lnk");

    private static void CreateShortcut(string linkPath, string target)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("Windows shell shortcuts are unavailable.");
        object? shellObj = null;
        object? shortcutObj = null;
        try
        {
            shellObj = Activator.CreateInstance(shellType)
                ?? throw new InvalidOperationException("Windows shell shortcuts are unavailable.");
            dynamic shell = shellObj;
            shortcutObj = shell.CreateShortcut(linkPath);
            dynamic shortcut = shortcutObj!;
            shortcut.TargetPath = target;
            shortcut.WorkingDirectory = Path.GetDirectoryName(target);
            shortcut.Description = Brand.Name;
            shortcut.Save();
        }
        finally
        {
            if (shortcutObj != null && System.Runtime.InteropServices.Marshal.IsComObject(shortcutObj))
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shortcutObj);
            if (shellObj != null && System.Runtime.InteropServices.Marshal.IsComObject(shellObj))
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shellObj);
        }
    }

    private static void RegisterUninstall(string exe)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Brand.Name);
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        long bytes = new FileInfo(exe).Length;
        key.SetValue("DisplayName", Brand.Name);
        key.SetValue("DisplayVersion", version);
        key.SetValue("Publisher", Brand.Name);
        key.SetValue("InstallLocation", DirectoryPath);
        key.SetValue("DisplayIcon", exe + ",0");
        key.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)Math.Clamp(bytes / 1024, 1, int.MaxValue), RegistryValueKind.DWord);
    }
}
