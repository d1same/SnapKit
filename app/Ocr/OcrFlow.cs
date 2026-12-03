using System.Windows;
using System.Windows.Input;

namespace SnapKit;

internal static class OcrFlow
{
    private static int _busy;

    public static void Start(
        PixelBuffer image,
        Action<string>? status,
        Window? owner,
        Func<bool>? closeOnClickAway = null,
        bool takeOwnership = false)
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            status?.Invoke("OCR is already running.");
            return;
        }

        PixelBuffer snapshot;
        try
        {
            snapshot = takeOwnership ? image : image.Clone();
            snapshot.ForceOpaque();
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _busy, 0);
            status?.Invoke(ex.Message);
            return;
        }

        Unstick(owner);
        status?.Invoke("Reading text…");
        _ = Finish(snapshot, status, owner, closeOnClickAway);
    }

    private static async Task Finish(PixelBuffer snapshot, Action<string>? status, Window? owner, Func<bool>? closeOnClickAway)
    {
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        try
        {
            // Snapshot is already opaque and private to this OCR flow; OcrClient only reads (or resizes to a separate buffer).
            var page = await OcrClient.RecognizeAsync(snapshot, timeoutCts.Token, takeOwnership: true);
            Present(owner, snapshot, page, null, status, closeOnClickAway);
        }
        catch (OperationCanceledException)
        {
            Present(owner, snapshot, null, "OCR took too long. You can keep editing.", status, closeOnClickAway);
        }
        catch (Exception ex)
        {
            Present(owner, snapshot, null, ex.Message, status, closeOnClickAway);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
            Unstick(owner);
        }
    }

    private static void Present(Window? owner, PixelBuffer image, OcrPage? page, string? error, Action<string>? status, Func<bool>? closeOnClickAway)
    {
        void Show()
        {
            Unstick(owner);
            status?.Invoke(error ?? (page == null || page.Words.Count == 0 ? "No text found" : "Drag across the words you want."));
            IDisposable? pause = null;
            try
            {
                Window window = error != null || page == null
                    ? new OcrWindow("", error ?? "OCR failed.")
                    : new OcrSelectWindow(image, page);
                ClickAway.Attach(window, window.Close, closeOnClickAway ?? (() => false));
                pause = owner == null ? null : ClickAway.Pause(owner);
                if (pause != null)
                {
                    var capturedPause = pause;
                    window.Closed += (_, _) => capturedPause.Dispose();
                }
                window.Show();
                window.Activate();
                pause = null; // owned by window.Closed now
            }
            catch (Exception ex)
            {
                pause?.Dispose();
                status?.Invoke(ex.Message);
            }
        }

        var dispatcher = owner?.Dispatcher ?? Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
            Show();
        else
            dispatcher.BeginInvoke(Show);
    }

    private static void Unstick(Window? owner)
    {
        void Work()
        {
            try
            {
                Mouse.Capture(null);
                if (owner != null)
                    owner.IsEnabled = true;
            }
            catch
            {
                // Input is already free.
            }
        }

        var dispatcher = owner?.Dispatcher ?? Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
            Work();
        else
            dispatcher.BeginInvoke(Work);
    }
}
