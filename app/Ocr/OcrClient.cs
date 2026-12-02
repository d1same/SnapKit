using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Threading;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace SnapKit;

internal static class OcrClient
{
    public static Task<OcrPage> RecognizeAsync(PixelBuffer source, CancellationToken token = default, bool takeOwnership = false)
    {
        var input = takeOwnership ? source : source.Clone();
        var done = new TaskCompletionSource<OcrPage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => Run(input, done, token))
        {
            IsBackground = true,
            Name = "SnapKit OCR"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static void Run(PixelBuffer source, TaskCompletionSource<OcrPage> done, CancellationToken token)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        _ = dispatcher.InvokeAsync(async () =>
        {
            try
            {
                done.TrySetResult(await Recognize(source, token));
            }
            catch (OperationCanceledException)
            {
                done.TrySetCanceled(token);
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
            finally
            {
                dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
            }
        });
        Dispatcher.Run();
    }

    private static async Task<OcrPage> Recognize(PixelBuffer source, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (source.Width < 3 || source.Height < 3)
            throw new InvalidOperationException("That area is too small to read.");

        var engine = OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine == null)
            throw new InvalidOperationException("Windows OCR has no language installed. Add one in Settings, under Time & language, then Language & region.");

        var working = source;
        int engineMax = (int)OcrEngine.MaxImageDimension;
        int maxEdge = engineMax > 0 ? Math.Min(4000, engineMax) : 4000;
        if (source.Width > maxEdge || source.Height > maxEdge)
        {
            double scale = Math.Min(maxEdge / (double)source.Width, maxEdge / (double)source.Height);
            int targetW = Math.Max(3, (int)Math.Round(source.Width * scale));
            int targetH = Math.Max(3, (int)Math.Round(source.Height * scale));
            working = source.Resize(targetW, targetH);
        }

        working.ForceOpaque();
        token.ThrowIfCancellationRequested();
        using var bitmap = CopySoftwareBitmap(working);
        var result = await engine.RecognizeAsync(bitmap).AsTask(token);
        var words = new List<OcrToken>();
        if (result?.Lines != null)
        {
            int lineIndex = 0;
            foreach (var line in result.Lines)
            {
                string lineText = line.Text ?? "";
                if (line.Words != null)
                {
                    int keptStart = words.Count;
                    foreach (var word in line.Words)
                    {
                        var bounds = word.BoundingRect;
                        if (bounds.Width < 1 || bounds.Height < 1 || string.IsNullOrWhiteSpace(word.Text))
                            continue;
                        var mapped = OcrMap.ToImagePixels(
                            new OcrBox(bounds.X, bounds.Y, bounds.Width, bounds.Height),
                            bitmap.PixelWidth,
                            bitmap.PixelHeight,
                            source.Width,
                            source.Height);
                        words.Add(new OcrToken
                        {
                            Text = word.Text.Trim(),
                            Line = lineIndex,
                            LineText = lineText,
                            WordsInLine = 0,
                            X = mapped.X,
                            Y = mapped.Y,
                            Width = mapped.Width,
                            Height = mapped.Height
                        });
                    }
                    int keptCount = words.Count - keptStart;
                    for (int k = keptStart; k < words.Count; k++)
                    {
                        var existing = words[k];
                        words[k] = new OcrToken
                        {
                            Text = existing.Text,
                            Line = existing.Line,
                            LineText = existing.LineText,
                            WordsInLine = keptCount,
                            X = existing.X,
                            Y = existing.Y,
                            Width = existing.Width,
                            Height = existing.Height
                        };
                    }
                }
                lineIndex++;
            }
        }

        return new OcrPage
        {
            Text = (result?.Text ?? "").Trim(),
            Words = words
        };
    }

    private static SoftwareBitmap CopySoftwareBitmap(PixelBuffer source)
    {
        // Wrap the existing managed array directly as an IBuffer (avoids 2 extra full-frame LOH copies).
        var ibuf = source.Pixels.AsBuffer(0, source.Width * source.Height * 4);
        return SoftwareBitmap.CreateCopyFromBuffer(
            ibuf,
            BitmapPixelFormat.Bgra8,
            source.Width,
            source.Height,
            BitmapAlphaMode.Premultiplied);
    }
}
