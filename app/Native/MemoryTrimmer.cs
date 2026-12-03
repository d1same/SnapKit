using System.Runtime;
using System.Windows;
using System.Windows.Threading;

namespace SnapKit;

/// <summary>
/// Compacts the Large Object Heap once SnapKit returns to idle in the system tray
/// (all capture, editor, pin, and dialog windows closed) so temporary 4K / scrolling / video
/// pixel buffers are returned promptly to the OS instead of sitting fragmented in working set.
/// </summary>
internal static class MemoryTrimmer
{
    private static readonly object Gate = new();
    private static DispatcherTimer? _timer;
    private static int _trimming;

    public static void ScheduleIdleTrim(int delayMs = 3500)
    {
        var app = Application.Current;
        if (app == null || app.Dispatcher.HasShutdownStarted)
            return;

        void Arm()
        {
            lock (Gate)
            {
                if (_timer == null)
                {
                    _timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle, app.Dispatcher)
                    {
                        Interval = TimeSpan.FromMilliseconds(Math.Max(500, delayMs))
                    };
                    _timer.Tick += OnTick;
                }
                else
                {
                    _timer.Stop();
                    _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(500, delayMs));
                }
                _timer.Start();
            }
        }

        if (app.Dispatcher.CheckAccess())
            Arm();
        else
            app.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Arm));
    }

    private static void OnTick(object? sender, EventArgs e)
    {
        lock (Gate)
            _timer?.Stop();

        var app = Application.Current;
        if (app == null || app.Dispatcher.HasShutdownStarted)
            return;

        // Only compact when zero WPF windows are open (truly idle in the tray).
        if (app.Windows.Count > 0)
            return;

        if (Interlocked.CompareExchange(ref _trimming, 1, 0) != 0)
            return;

        _ = Task.Run(() =>
        {
            try
            {
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            }
            catch
            {
                // Best-effort idle memory compaction.
            }
            finally
            {
                Interlocked.Exchange(ref _trimming, 0);
            }
        });
    }
}
