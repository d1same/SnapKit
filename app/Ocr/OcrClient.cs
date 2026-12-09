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

        int engineMax = (int)OcrEngine.MaxImageDimension;
        var primary = OcrPreprocess.Prepare(source, engineMax);
        token.ThrowIfCancellationRequested();

        var page = await RecognizePreparedAsync(engine, primary, source.Width, source.Height, token);

        // If the screenshot has mixed dark + light panels or primary returned very little text,
        // try the opposite polarity and keep whichever pass detected more readable text.
        if (page.Words.Count == 0 || (primary.IsMixedContrast && page.Text.Length < 24))
        {
            token.ThrowIfCancellationRequested();
            var alt = OcrPreprocess.Prepare(source, engineMax, forceInvert: !primary.Inverted);
            var altPage = await RecognizePreparedAsync(engine, alt, source.Width, source.Height, token);
            if (ScorePage(altPage) > ScorePage(page))
                page = altPage;
        }

        return page;
    }

    private static async Task<OcrPage> RecognizePreparedAsync(
        OcrEngine engine,
        OcrPreparedImage prepared,
        int sourceWidth,
        int sourceHeight,
        CancellationToken token)
    {
        using var bitmap = CopySoftwareBitmap(prepared.Buffer);
        var result = await engine.RecognizeAsync(bitmap).AsTask(token);
        var words = new List<OcrToken>();
        var fixedLines = new List<string>();
        if (result?.Lines != null)
        {
            int lineIndex = 0;
            foreach (var line in result.Lines)
            {
                string rawLineText = (line.Text ?? "").Trim();
                if (line.Words != null)
                {
                    int keptStart = words.Count;
                    var rawTokens = new List<string>();
                    var fixedTokens = new List<string>();
                    foreach (var word in line.Words)
                    {
                        var bounds = word.BoundingRect;
                        if (bounds.Width < 1 || bounds.Height < 1 || string.IsNullOrWhiteSpace(word.Text))
                            continue;
                        var mapped = OcrMap.ToImagePixels(
                            new OcrBox(bounds.X, bounds.Y, bounds.Width, bounds.Height),
                            prepared.PadX,
                            prepared.PadY,
                            prepared.ScaleX,
                            prepared.ScaleY,
                            sourceWidth,
                            sourceHeight);
                        if (mapped.Width < 0.5 || mapped.Height < 0.5)
                            continue;

                        string rawText = word.Text.Trim();
                        string cleanText = OcrTextFixer.FixToken(rawText);
                        rawTokens.Add(rawText);
                        fixedTokens.Add(cleanText);
                        words.Add(new OcrToken
                        {
                            Text = cleanText,
                            Line = lineIndex,
                            LineText = rawLineText,
                            WordsInLine = 0,
                            X = mapped.X,
                            Y = mapped.Y,
                            Width = mapped.Width,
                            Height = mapped.Height
                        });
                    }
                    int keptCount = words.Count - keptStart;
                    string fixedLine = keptCount > 0
                        ? OcrTextFixer.FixLine(rawLineText, rawTokens, fixedTokens)
                        : rawLineText;
                    if (!string.IsNullOrWhiteSpace(fixedLine))
                        fixedLines.Add(fixedLine);

                    for (int k = keptStart; k < words.Count; k++)
                    {
                        var existing = words[k];
                        words[k] = new OcrToken
                        {
                            Text = existing.Text,
                            Line = existing.Line,
                            LineText = fixedLine,
                            WordsInLine = keptCount,
                            X = existing.X,
                            Y = existing.Y,
                            Width = existing.Width,
                            Height = existing.Height
                        };
                    }
                }
                else if (!string.IsNullOrWhiteSpace(rawLineText))
                {
                    fixedLines.Add(rawLineText);
                }
                lineIndex++;
            }
        }

        string fullText = fixedLines.Count > 0
            ? string.Join(Environment.NewLine, fixedLines)
            : (result?.Text ?? "").Trim();

        return new OcrPage
        {
            Text = fullText,
            Words = words
        };
    }

    private static int ScorePage(OcrPage page)
    {
        int score = 0;
        for (int i = 0; i < page.Words.Count; i++)
        {
            string t = page.Words[i].Text;
            for (int c = 0; c < t.Length; c++)
            {
                if (char.IsLetterOrDigit(t[c]))
                    score += 2;
                else if (!char.IsWhiteSpace(t[c]))
                    score += 1;
            }
        }
        return score;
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
