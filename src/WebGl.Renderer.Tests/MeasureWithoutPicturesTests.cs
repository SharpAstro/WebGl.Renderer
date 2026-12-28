using DIR.Lib;
using SharpAstro.Fonts.Rendering;
using SharpAstro.Fonts.Tables.Cmap;
using SharpAstro.Raster;
using Shouldly;
using WebGl.Renderer.Tests.Fakes;
using static WebGl.Renderer.Tests.Fakes.TestGeometry;
using Xunit;

namespace WebGl.Renderer.Tests;

/// <summary>Text is measured and laid out from the outlines: no picture is made for it, and no number moves.</summary>
public sealed class MeasureWithoutPicturesTests : IDisposable
{
    private static readonly string FontPath = Path.Combine("Fonts", "DejaVuSans.ttf");

    private readonly FakeWebGlBridge _bridge = new();
    private readonly WebGlRenderer _renderer;

    public MeasureWithoutPicturesTests() => _renderer = WebGlRenderer.Create(_bridge, "measure-canvas", 400, 300);

    public void Dispose() => _renderer.Dispose();

    private static readonly string ChessFontPath = Path.Combine("Fonts", "Merida.ttf");
    private static readonly string EmojiFontPath = Path.Combine("Fonts", "Noto-COLRv1-subset.ttf");

    // U+4E2D is a character DejaVu lacks.
    public static TheoryData<string, bool> InkOnly => new()
    {
        { "Ünïcödé\u4E2D", false },
        { "Ünïcödé\u4E2D", true },
        { "♔♞", false },
        { "♔♞", true },
    };

    private static string FontOf(string text) => text[0] == '♔' ? ChessFontPath : FontPath;

    [Theory]
    [MemberData(nameof(InkOnly))]
    public void MeasureText_MakesNoPicture(string text, bool shapedByGlyphId)
    {
        if (shapedByGlyphId) _renderer.TextShaper = new GlyphIdShaper();
        // The MTSDF atlas counts a blank as a glyph it holds, though it has no picture, and what the face lacks is
        // drawn as one. So that one goes in before the count is taken.
        if (text.Contains('\u4E2D')) _renderer.MeasureText("\u4E2D", FontOf(text), 32f);
        var held = _renderer.Atlas.Footprint.Glyphs;

        var (width, height) = _renderer.MeasureText(text, FontOf(text), 32f);

        width.ShouldBeGreaterThan(0f);
        height.ShouldBeGreaterThan(0f);
        _renderer.Atlas.Footprint.Glyphs.ShouldBe(held, "MTSDF pictures");
        _renderer.ColorGlyphAtlas.PicturesMade.ShouldBe(0, "RGBA pictures");
    }

    [Fact]
    public void DrawText_AnOutlineGlyph_IsNotDrawnInColourToLearnThatItHasNone()
    {
        _renderer.DrawText("Ünïcödé\u4E2D", FontPath, 32f, new RGBAColor32(255, 255, 255, 255), Rect(0, 0, 400, 300));
        _renderer.DrawText("♔", ChessFontPath, 32f, new RGBAColor32(255, 255, 255, 255), Rect(0, 0, 400, 300));

        _renderer.ColorGlyphAtlas.PicturesMade.ShouldBe(0);
    }

    [Theory]
    [InlineData("  Ünïcödé Ågé q\u4E2D  ", false)]
    [InlineData("  Ünïcödé Ågé q\u4E2D  ", true)]
    [InlineData("♔♞ ♜", false)]
    [InlineData("♔♞ ♜", true)]
    public void MeasureText_GivesWhatThePicturesGive_ToTheBit(string text, bool shapedByGlyphId)
    {
        if (shapedByGlyphId) _renderer.TextShaper = new GlyphIdShaper();
        var font = FontOf(text.TrimStart());
        using var drawing = WebGlRenderer.Create(new FakeWebGlBridge(), "pictures-canvas", 400, 300);

        foreach (var fontSize in (float[])[11f, 32f, 57.5f])
        {
            var expected = FromThePictures(drawing, text, font, fontSize, _renderer.TextShaper);

            var (width, height) = _renderer.MeasureText(text, font, fontSize);

            BitConverter.SingleToInt32Bits(width).ShouldBe(BitConverter.SingleToInt32Bits(expected.Width), $"width at {fontSize}");
            BitConverter.SingleToInt32Bits(height).ShouldBe(BitConverter.SingleToInt32Bits(expected.Height), $"height at {fontSize}");
        }
    }

    /// <summary>The one exception: a colour glyph's size is known only from its picture.</summary>
    [Fact]
    public void MeasureText_AnEmoji_IsStillDrawnToBeMeasured()
    {
        var (width, _) = _renderer.MeasureText("\U0001F5BC", EmojiFontPath, 32f);

        width.ShouldBeGreaterThan(0f);
        _renderer.ColorGlyphAtlas.PicturesMade.ShouldBe(1);
        _renderer.ColorGlyphAtlas.PageCount.ShouldBe(1);
    }

    // MeasureText's sum, over glyphs that are in the atlas with their pictures.
    private static (float Width, float Height) FromThePictures(WebGlRenderer drawing, string text, string font,
        float fontSize, ITextShaper shaper)
    {
        var shaped = new List<ShapedGlyph>();
        shaper.Shape(text, font, fontSize, drawing.Atlas.Rasterizer, shaped);
        var scale = drawing.Atlas.GetGlyphScale(fontSize);
        float width = 0f, maxAscent = 0f, maxDescent = 0f;
        foreach (var sg in shaped)
        {
            var glyph = sg.Glyph is { } id
                ? drawing.Atlas.GetGlyphByGid(font, id.Gid, id.Type1Name)
                : drawing.Atlas.GetGlyph(font, fontSize, sg.Source);
            var bearingY = glyph.BearingY * scale;
            width += glyph.AdvanceX * scale + sg.XAdvanceAdjust;
            maxAscent = Math.Max(maxAscent, bearingY);
            maxDescent = Math.Max(maxDescent, glyph.Height * scale - bearingY);
        }
        return (width, maxAscent + maxDescent);
    }

    // Names every glyph by its id, as a substituting shaper does, and moves one now and then.
    private sealed class GlyphIdShaper : ITextShaper
    {
        public void Shape(ReadOnlySpan<char> text, string fontPath, float fontSize,
            ManagedFontRasterizer rasterizer, List<ShapedGlyph> output)
        {
            output.Clear();
            foreach (var rune in text.EnumerateRunes())
            {
                var id = rasterizer.ResolveGlyphIdentity(fontPath, rune, charCode: -1, GlyphMapHint.Auto);
                output.Add(new ShapedGlyph(rune, id, output.Count, XAdvanceAdjust: output.Count % 3 == 0 ? -0.5f : 0f,
                    XOffset: 0f, YOffset: 0f));
            }
        }
    }

    // x0, y0, x1, y1 of each quad, as DrawText gave them on SharpAstro.DIR 14.6, when pass 1 made every picture.
    private static readonly float[] QuadsBefore =
    [
        109.35156f, 108.77812f, 131.85156f, 142.77812f,
        132.77344f, 120.27812f, 152.27344f, 142.27812f,
        150.05469f, 113.77812f, 164.05469f, 142.27812f,
        160.94531f, 120.27812f, 179.44531f, 142.77812f,
        178.53906f, 113.77812f, 199.03906f, 142.77812f,
        198.11719f, 113.77812f, 218.11719f, 142.77812f,
        218.42969f, 112.27812f, 238.92969f, 142.77812f,
        246.78906f, 108.27812f, 272.78906f, 142.27812f,
        270.1797f, 120.27812f, 290.1797f, 149.27812f,
        290.4922f, 112.27812f, 310.9922f, 142.77812f,
        93.890625f, 161.87813f, 111.890625f, 184.37813f,
        110.5625f, 161.87813f, 131.0625f, 184.37813f,
        130.25f, 161.87813f, 148.75f, 184.37813f,
        147.84375f, 161.87813f, 168.34375f, 184.37813f,
        168.42188f, 161.87813f, 187.92188f, 183.87813f,
        187.70312f, 155.37813f, 207.70312f, 184.37813f,
        219.6875f, 155.37813f, 226.6875f, 183.87813f,
        228.57812f, 155.37813f, 235.57812f, 183.87813f,
        236.96875f, 161.87813f, 256.46875f, 183.87813f,
        256.25f, 161.87813f, 276.75f, 184.37813f,
        286.10938f, 161.87813f, 306.10938f, 190.87813f,
    ];

    [Fact]
    public void DrawText_TheQuadsStandWhereTheyStoodWhenEveryGlyphWasMadeToLayItOut()
    {
        _renderer.Clear(new RGBAColor32(0, 0, 0, 255));
        _renderer.DrawText("  Ünïcödé Ågé \nsecond line q", FontPath, 32f, new RGBAColor32(255, 255, 255, 255),
            Rect(0, 0, 400, 300), TextAlign.Center, TextAlign.Center);
        _renderer.Present();

        var draw = Cmd.Decode(_bridge.Flushes[^1].Commands).Single(c => c.Op == Opcode.Draw);
        var vertices = _bridge.Flushes[^1].Vertices.AsSpan(draw.Slots[0], draw.Slots[1] * 4);
        var quads = new List<float>();
        for (var first = 0; first < vertices.Length; first += 6 * 4)
        {
            // Vertex 0 is the top left corner, vertex 2 the bottom right one; each is x, y, u, v.
            quads.AddRange([vertices[first], vertices[first + 1], vertices[first + 8], vertices[first + 9]]);
        }

        quads.ToArray().ShouldBe(QuadsBefore, "actual: " + string.Join(", ",
            quads.Select(q => q.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "f")));
    }
}
