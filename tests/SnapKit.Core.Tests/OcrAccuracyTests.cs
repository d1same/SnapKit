namespace SnapKit.Core.Tests;

public class OcrAccuracyTests
{
    [Theory]
    [InlineData("2O26-12-O8", "2026-12-08")]
    [InlineData("$1,2O0.5O", "$1,200.50")]
    [InlineData("($4O.OO)", "($40.00)")]
    [InlineData("192.168.O.l", "192.168.0.1")]
    [InlineData("1OO%", "100%")]
    [InlineData("vO.5.6", "v0.5.6")]
    [InlineData("192Ox1O8O", "1920x1080")]
    [InlineData("12:I5", "12:15")]
    [InlineData("O.5", "0.5")]
    [InlineData("1O0px", "100px")]
    [InlineData("|00ms", "100ms")]
    [InlineData("#FF3B3O", "#FF3B30")]
    [InlineData("#0A84lF", "#0A841F")]
    [InlineData("0x1O", "0x10")]
    [InlineData("OxFFl0", "0xFF10")]
    [InlineData("he1lo", "hello")]
    [InlineData("fi1e", "file")]
    [InlineData("fi|e", "file")]
    [InlineData("tab1e", "table")]
    [InlineData("c0py", "copy")]
    [InlineData("0pen", "Open")]
    [InlineData("(fi1e),", "(file),")]
    public void FixToken_resolves_clear_zero_O_and_one_l_I_confusions(string input, string expected)
    {
        Assert.Equal(expected, OcrTextFixer.FixToken(input));
    }

    [Theory]
    [InlineData("9PHTKVBK521J")]
    [InlineData("INC-4821")]
    [InlineData("P@ssw0rd")]
    [InlineData("user01")]
    [InlineData("eth0")]
    [InlineData("sha256")]
    [InlineData("CO2")]
    [InlineData("H2O")]
    [InlineData("5G")]
    [InlineData("x64")]
    [InlineData("MP4")]
    [InlineData("30fps")]
    [InlineData("OAuth")]
    [InlineData("iOS")]
    [InlineData("#foo")]
    [InlineData("|")]
    [InlineData("2l")]
    [InlineData("log10")]
    [InlineData("Hello")]
    [InlineData("100")]
    public void FixToken_preserves_serials_passwords_identifiers_and_units(string token)
    {
        Assert.Equal(token, OcrTextFixer.FixToken(token));
    }

    [Fact]
    public void FixLine_updates_only_corrected_tokens_and_preserves_spacing()
    {
        string raw = "Host: 192.168.O.l   Port: 8O8O   Key: 9PHTKVBK521J";
        var rawWords = new[] { "Host:", "192.168.O.l", "Port:", "8O8O", "Key:", "9PHTKVBK521J" };
        var fixedWords = rawWords.Select(OcrTextFixer.FixToken).ToArray();

        string result = OcrTextFixer.FixLine(raw, rawWords, fixedWords);
        Assert.Equal("Host: 192.168.0.1   Port: 8080   Key: 9PHTKVBK521J", result);
    }

    [Fact]
    public void Preprocess_upscales_small_dark_capture_and_inverts_to_dark_on_light()
    {
        var dark = new PixelBuffer(200, 60);
        dark.Fill(20, 20, 20, 255); // dark terminal background
        dark.FillRect(40, 20, 12, 20, 245, 245, 245, 255); // bright glyph stroke

        var prepared = OcrPreprocess.Prepare(dark, engineMaxDimension: 4000);

        Assert.True(prepared.Inverted);
        Assert.True(prepared.ScaleX >= 2.5);
        Assert.True(prepared.PadX >= 8);
        Assert.True(prepared.PadY >= 8);

        // Background quiet zone should be light (>200) and glyph interior dark (<60).
        var (bgB, bgG, bgR, bgA) = prepared.Buffer.GetPixel(2, 2);
        Assert.Equal(255, bgA);
        Assert.True(bgR > 200 && bgG > 200 && bgB > 200);

        int glyphX = prepared.PadX + (int)Math.Round(46 * prepared.ScaleX);
        int glyphY = prepared.PadY + (int)Math.Round(30 * prepared.ScaleY);
        var (gB, gG, gR, _) = prepared.Buffer.GetPixel(glyphX, glyphY);
        Assert.True(gR < 60 && gG < 60 && gB < 60);
    }

    [Fact]
    public void Preprocess_keeps_light_capture_non_inverted_and_respects_max_edge()
    {
        var light = new PixelBuffer(300, 100);
        light.Fill(250, 250, 250, 255);
        light.FillRect(50, 30, 10, 20, 15, 15, 15, 255);

        var prepared = OcrPreprocess.Prepare(light, engineMaxDimension: 4000);
        Assert.False(prepared.Inverted);
        Assert.True(prepared.Buffer.Width <= 3200);
        Assert.True(prepared.Buffer.Height <= 3200);
    }

    [Fact]
    public void OcrMap_roundtrips_padded_scaled_coordinates_precisely()
    {
        int srcW = 400, srcH = 120;
        double scale = 2.0;
        int padX = 32, padY = 32;
        var engineBox = new OcrBox(padX + 50 * scale, padY + 20 * scale, 80 * scale, 18 * scale);

        var mapped = OcrMap.ToImagePixels(engineBox, padX, padY, scale, scale, srcW, srcH);

        Assert.Equal(50, mapped.X, precision: 2);
        Assert.Equal(20, mapped.Y, precision: 2);
        Assert.Equal(80, mapped.Width, precision: 2);
        Assert.Equal(18, mapped.Height, precision: 2);
    }

    [Fact]
    public void Magnifier_resize_always_stays_square()
    {
        var mag = new Annotation
        {
            Kind = AnnotationKind.Magnifier,
            Points = { new PointD(10, 10), new PointD(90, 90) }
        };
        var anchor = AnnotationHandles.AnchorFor(mag, AnnotationHandleKind.SouthEast);
        AnnotationHandles.ApplyResize(mag, AnnotationHandleKind.SouthEast, anchor, new PointD(170, 120), constrain: false);

        var (_, _, w, h) = ShapeMath.Bounds(mag.Points);
        Assert.Equal(w, h, precision: 2);
    }
}
