using DIR.Lib;
using SharpAstro.Fonts.Rendering;

namespace WebGl.Renderer;

public sealed partial class WebGlRenderer
{
    private readonly FrameGlyphs _frameGlyphs = new();

    // The glyphs this renderer has fetched from the MTSDF atlas, per font: the page each is on and that page's stamp then.
    // A stamp that changed means the page was recycled and the glyph is unknown again. The atlas cannot be asked without
    // making the picture: on a synchronous one, rasterizeOnMiss: false makes it all the same. They are kept while
    // RequestFrame is null too, so that what such a frame drew is not waited for once it is set.
    private readonly Dictionary<string, Dictionary<(uint Gid, string? Type1Name), (int Page, long Stamp)>> _resident = [];

    // How many frames since the last complete one found no room in the atlas.
    private int _noRoomFrames;

    private Action? _requestFrame;

    /// <summary>
    /// Set it and a frame makes only as many pictures of new characters as fit in <see cref="GlyphTimePerFrame"/>: the
    /// rest stay empty in their places, and this is called at the end of <see cref="Present"/> so that another frame is
    /// drawn. Schedule that draw for the next animation frame; do not draw inside the call. Null (the default) makes
    /// every picture in the frame that needs it, however long that takes.
    /// <para>A capture of a single frame leaves this null, or sets it to null for that frame.</para>
    /// <para>The renderer knows only the characters it has drawn itself. One whose picture reached the atlas another way,
    /// from a pre-baked <c>.sdfg</c>, <see cref="PrimeFonts"/> or <see cref="Atlas"/>, counts as new at its first draw: it
    /// can wait for a later frame though its picture is there, once new characters have used up this one's time.</para>
    /// <para>It stops being called when a text can never be complete, because it needs more pages than the atlas has.
    /// A later draw by the host, of a smaller text, asks again.</para>
    /// </summary>
    public Action? RequestFrame
    {
        get => _requestFrame;
        set
        {
            _requestFrame = value;
            _frameGlyphs.Timed = value is not null;
            if (value is null)
            {
                // Nothing waits for a host that gets every picture at once.
                _frameGlyphs.Waiting = false;
                _noRoomFrames = 0;
            }
        }
    }

    /// <summary>
    /// The time one frame spends on pictures of new characters while <see cref="RequestFrame"/> is set, 4 ms by
    /// default. A frame always makes at least one. An emoji is made at once, since its size is known only from its
    /// picture, and its time counts.
    /// </summary>
    public TimeSpan GlyphTimePerFrame { get; set; } = TimeSpan.FromMilliseconds(4);

    /// <summary>
    /// Whether this frame left a character for a later one, for a host that draws until all is there. Only ever true
    /// while <see cref="RequestFrame"/> is set; read it after <see cref="Present"/>. It is false in the frame that gives
    /// up on a text too large for the atlas.
    /// </summary>
    public bool GlyphsWaiting => _frameGlyphs.Waiting;

    /// <summary>The clock the pictures are timed by, for the tests.</summary>
    internal TimeProvider Clock
    {
        set => _frameGlyphs.Clock = value;
    }

    private Dictionary<(uint Gid, string? Type1Name), (int Page, long Stamp)> ResidentGlyphs(string fontFamily)
    {
        if (!_resident.TryGetValue(fontFamily, out var glyphs)) _resident[fontFamily] = glyphs = [];
        return glyphs;
    }

    // The glyph to draw now, or false for one that waits. None waits while RequestFrame is null.
    private bool TryFetchSdfGlyph(in ShapedGlyph sg, (uint Gid, string? Type1Name) id, string fontFamily, float fontSize,
        Dictionary<(uint Gid, string? Type1Name), (int Page, long Stamp)> resident, out SdfFontAtlas.GlyphInfo glyph)
    {
        if (resident.TryGetValue(id, out var at) && _atlas.PageStamp(at.Page) == at.Stamp)
        {
            glyph = ResolveSdfGlyph(in sg, fontFamily, fontSize);
            return true;
        }

        if (!_frameGlyphs.Timed)
        {
            glyph = ResolveSdfGlyph(in sg, fontFamily, fontSize);
            if (glyph.IsFinal) Remember(resident, id, in glyph);
            return true;
        }

        // Once the atlas is full the rest would be drawn to be thrown away.
        if (_frameGlyphs.NoRoom || (_frameGlyphs.MadeOne && _frameGlyphs.Spent >= GlyphTimePerFrame))
        {
            _frameGlyphs.Waiting = true;
            glyph = default;
            return false;
        }

        var began = _frameGlyphs.Begin();
        glyph = ResolveSdfGlyph(in sg, fontFamily, fontSize);
        _frameGlyphs.Stop(began);
        _frameGlyphs.MadeOne = true;

        if (!glyph.IsFinal)
        {
            _frameGlyphs.NoRoom = _frameGlyphs.Waiting = true;
            return false;
        }

        Remember(resident, id, in glyph);
        return true;
    }

    private void Remember(Dictionary<(uint Gid, string? Type1Name), (int Page, long Stamp)> resident,
        (uint Gid, string? Type1Name) id, in SdfFontAtlas.GlyphInfo glyph)
    {
        // A blank is on no page, but a wipe drops it too, and a wipe changes page 0's stamp.
        var page = 0;
        if (glyph.Width > 0) _atlas.DecodePage(in glyph, out page, out _, out _);
        resident[id] = (page, _atlas.PageStamp(page));
    }

    // At the end of a frame: ask for another while characters wait, but never without end.
    private void AskForTheRest()
    {
        if (_requestFrame is not { } request) return;

        if (_frameGlyphs.NoRoom)
        {
            // The atlas wipes itself before the next frame, which may give the whole text room. Full a second time with
            // no complete frame in between, the text needs more pages than there are.
            if (++_noRoomFrames >= 2)
            {
                _noRoomFrames = 0;
                _frameGlyphs.Waiting = false;
            }
        }
        else if (!_frameGlyphs.Waiting)
        {
            _noRoomFrames = 0;
        }

        if (_frameGlyphs.Waiting) request();
    }
}
