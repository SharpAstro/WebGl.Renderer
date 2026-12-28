using DIR.Lib;
using SharpAstro.Fonts.Rendering;
using SharpAstro.Fonts.Tables.Cmap;

namespace WebGl.Renderer.Tests.Fakes;

/// <summary>Names every glyph by its id, as a substituting shaper does, and moves one now and then.</summary>
internal sealed class GlyphIdShaper : ITextShaper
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
