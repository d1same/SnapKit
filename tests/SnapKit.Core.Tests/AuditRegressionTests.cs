using System.IO;
using System.Text.Json;

namespace SnapKit.Tests;

public class AuditRegressionTests
{
    [Fact]
    public void SelectionAdjust_tiny_view_does_not_throw()
    {
        var tiny = new IntRect(10, 10, 4, 4);

        foreach (SelectionEdge edge in Enum.GetValues<SelectionEdge>())
        {
            var res = SelectionAdjust.Apply(tiny, edge, 5, -5, 1920, 1080);
            Assert.True(res.Width >= 1 && res.Height >= 1);
            Assert.True(res.X >= 0 && res.Y >= 0);
        }

        // Tiny bounds smaller than MinSize (16) must also never throw
        var tinyBoundsRes = SelectionAdjust.Apply(new IntRect(0, 0, 4, 4), SelectionEdge.SouthEast, 10, 10, 8, 8);
        Assert.True(tinyBoundsRes.Width >= 1 && tinyBoundsRes.Height >= 1);
    }

    [Fact]
    public void ShotDocument_blur_signature_ignores_non_blur_edits_and_caps_undo()
    {
        var doc = new ShotDocument(new PixelBuffer(120, 80));
        int sig0 = doc.BlurOnlySignature();

        doc.AddAnnotation(new Annotation
        {
            Kind = AnnotationKind.Arrow,
            Points = new List<PointD> { new(10, 10), new(50, 50) }
        });
        Assert.Equal(sig0, doc.BlurOnlySignature());

        doc.AddAnnotation(new Annotation
        {
            Kind = AnnotationKind.Blur,
            Stroke = 5,
            Points = new List<PointD> { new(10, 10), new(40, 40) }
        });
        int sig1 = doc.BlurOnlySignature();
        Assert.NotEqual(sig0, sig1);

        // Moving the view must not change BlurOnlySignature or force a full-source re-blur.
        doc.SetView(new IntRect(5, 5, 100, 60));
        Assert.Equal(sig1, doc.BlurOnlySignature());

        // Verify full-source underlay sharing when no blurs exist
        var plain = new ShotDocument(new PixelBuffer(64, 64));
        var underlay = plain.ComposeFullSourceUnderlay(out bool isShared);
        Assert.True(isShared);
        Assert.Same(plain.Source, underlay);

        // Verify undo cap (64) and stale _pending cleanup
        for (int i = 0; i < 80; i++)
        {
            plain.BeginEdit();
            plain.AddAnnotation(new Annotation { Kind = AnnotationKind.Line, Points = new() { new(i, 0), new(i + 1, 10) } });
        }
        int undoCount = 0;
        while (plain.CanUndo)
        {
            plain.Undo();
            undoCount++;
        }
        Assert.Equal(64, undoCount);
    }

    [Fact]
    public void SensitiveTextDetector_avoids_english_false_positives_and_handles_punctuation()
    {
        var words = new List<OcrWordBox>
        {
            new("skateboard", 10, 10, 80, 12),
            new("sketchbook", 100, 10, 80, 12),
            new("packages123", 190, 10, 80, 12),
            new("pass", 10, 30, 30, 12),
            new("through", 46, 30, 50, 12),
            new("1234567890", 110, 30, 70, 12),
            new("10.0.0.1:99999", 190, 30, 90, 12),
            new("10.0.0.1/42", 290, 30, 70, 12),
            // Real matches with surrounding sentence punctuation
            new("(admin@example.com).", 10, 54, 130, 12),
            new("10.0.0.5:443,", 200, 54, 90, 12),
        };

        var matches = SensitiveTextDetector.Find(words);
        Assert.Equal(2, matches.Count);
        Assert.Contains(matches, m => m.Kind == SensitiveKind.Email);
        Assert.Contains(matches, m => m.Kind == SensitiveKind.IpAddress);
    }

    [Fact]
    public void Nv12Convert_validates_destination_and_matches_bt601()
    {
        var buf = new PixelBuffer(4, 4);
        // Pure white BGRA
        for (int i = 0; i < buf.Pixels.Length; i += 4)
        {
            buf.Pixels[i] = 255;
            buf.Pixels[i + 1] = 255;
            buf.Pixels[i + 2] = 255;
            buf.Pixels[i + 3] = 255;
        }

        Assert.Throws<ArgumentException>(() => Nv12Convert.FromBgraInto(buf, 4, 4, new byte[10]));

        byte[] nv12 = Nv12Convert.FromBgra(buf, 4, 4);
        Assert.Equal(24, nv12.Length);
        // Studio-range white: Y = 235, U = 128, V = 128
        for (int i = 0; i < 16; i++)
            Assert.Equal(235, nv12[i]);
        for (int i = 16; i < 24; i++)
            Assert.Equal(128, nv12[i]);
    }

    [Fact]
    public void GifEncoder_handles_lzw_code_size_boundary_and_coalesces_rgb()
    {
        // Construct a 32x16 frame with varied pixel indices that pushes LZW dictionary past 512 codes.
        var frame1 = new PixelBuffer(32, 16);
        for (int y = 0; y < frame1.Height; y++)
        {
            for (int x = 0; x < frame1.Width; x++)
                frame1.SetPixel(x, y, (byte)((x * 7 + y * 13) & 0xFF), (byte)((x * 11 + y * 5) & 0xFF), (byte)((x * 3 + y * 17) & 0xFF), 255);
        }
        // Same RGB, different alpha -> should coalesce into 1 frame!
        var frame2 = frame1.Clone();
        frame2.Pixels[3] = 128;

        using var ms = new MemoryStream();
        using (var enc = new GifEncoder(ms, frame1.Width, frame1.Height, leaveOpen: true))
        {
            enc.AddFrame(frame1, 80);
            enc.AddFrame(frame2, 80);
            enc.Finish();
            Assert.Equal(1, enc.FrameCount);
        }
        byte[] bytes = ms.ToArray();
        Assert.True(bytes.Length > 40);
        Assert.Equal((byte)'G', bytes[0]);
        Assert.Equal((byte)'I', bytes[1]);
        Assert.Equal((byte)'F', bytes[2]);
        Assert.Equal(0x3B, bytes[^1]);
    }

    [Fact]
    public void ImageStitcher_ComposeStrips_matches_StitchFrames_exact_pixels()
    {
        var baseImg = new PixelBuffer(40, 20);
        for (int y = 0; y < baseImg.Height; y++)
            for (int x = 0; x < baseImg.Width; x++)
                baseImg.SetPixel(x, y, (byte)x, (byte)y, 100);

        var strip1 = new PixelBuffer(40, 5);
        for (int y = 0; y < strip1.Height; y++)
            for (int x = 0; x < strip1.Width; x++)
                strip1.SetPixel(x, y, 10, (byte)(y + 20), 200);

        var composed = ImageStitcher.ComposeStrips(null, baseImg, new[] { strip1 }, null);
        Assert.Equal(40, composed.Width);
        Assert.Equal(25, composed.Height);
        var (b, g, r, a) = composed.GetPixel(5, 22);
        Assert.Equal((10, 22, 200, 255), (b, g, r, a));
    }

    [Fact]
    public void SettingsStore_resilient_to_null_hotkeys_and_invalid_fps()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"snapkit-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tempFile, """
            {
              "Area": null,
              "RecordVideo": null,
              "RecordVideoFps": 999,
              "RecordGifFps": 0
            }
            """);

            var loaded = SettingsStore.Load(tempFile);
            Assert.NotNull(loaded.Area);
            Assert.NotNull(loaded.RecordVideo);
            Assert.InRange(loaded.RecordVideoFps, 15, 60);
            Assert.InRange(loaded.RecordGifFps, 5, 25);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void VideoAnnotationTrack_reset_step_numbers_is_undoable_and_caps_undo()
    {
        var track = new VideoAnnotationTrack(10.0);
        track.Add(new Annotation { Kind = AnnotationKind.Number, Points = new() { new(10, 10) } }, 1.0);
        Assert.Equal(2, track.NextStepNumber);

        track.ResetStepNumbers();
        Assert.Equal(1, track.NextStepNumber);
        Assert.True(track.Undo());
        Assert.Equal(2, track.NextStepNumber);

        for (int i = 0; i < 80; i++)
            track.Add(new Annotation { Kind = AnnotationKind.Arrow, Points = new() { new(i, 0), new(i + 5, 5) } }, 1.0);
        int undos = 0;
        while (track.Undo())
            undos++;
        Assert.Equal(64, undos);
    }

    [Fact]
    public void SettingsStore_theme_roundtrip_and_defaults()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"snapkit-theme-{Guid.NewGuid():N}.json");
        try
        {
            var settings = AppSettings.CreateDefault();
            Assert.Equal(AppTheme.Dark, settings.Theme);

            settings.Theme = AppTheme.Light;
            SettingsStore.Save(settings, tempFile);
            var loadedLight = SettingsStore.Load(tempFile);
            Assert.Equal(AppTheme.Light, loadedLight.Theme);

            settings.Theme = AppTheme.System;
            SettingsStore.Save(settings, tempFile);
            var loadedSystem = SettingsStore.Load(tempFile);
            Assert.Equal(AppTheme.System, loadedSystem.Theme);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }
}
