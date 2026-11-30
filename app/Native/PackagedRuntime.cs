using System.Runtime.InteropServices;

namespace SnapKit;

/// <summary>
/// Detects whether SnapKit is running inside a Windows MSIX / Microsoft Store package.
/// When packaged, installation, updates, and startup registration are handled natively by Windows
/// rather than the standalone GitHub self-installer and self-updater.
/// </summary>
internal static class PackagedRuntime
{
    private const int ErrorInsufficientBuffer = 122;

    public static bool IsPackaged { get; } = Detect();

    private static bool Detect()
    {
        try
        {
            uint length = 0;
            int result = GetCurrentPackageFullName(ref length, IntPtr.Zero);
            return result == ErrorInsufficientBuffer || (result == 0 && length > 0);
        }
        catch
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, IntPtr packageFullName);
}
