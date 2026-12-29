using DIR.Lib;
using SharpAstro.Fonts.Rendering;

namespace WebGl.Renderer;

public sealed partial class WebGlRenderer
{
    private readonly FrameGlyphs _frameGlyphs = new();

    // A frame's time for pictures while the host has not set one: at least the first, and at most the second, so that one
    // slow frame (a garbage collection) does not hold the next one for as long.
    private static readonly TimeSpan LeastGlyphTimePerFrame = TimeSpan.FromMilliseconds(4);
    private static readonly TimeSpan MostGlyphTimePerFrame = TimeSpan.FromMilliseconds(100);

    // The host's own value, which turns the rule off.
    private TimeSpan? _glyphTimePerFrame;

    // How many frames since the last complete one found no room in the atlas.
    private int _noRoomFrames;

    private Action? _requestFrame;

    /// <summary>
    /// Set it and a frame makes only as many pictures of new characters as fit in <see cref="GlyphTimePerFrame"/>: the
    /// rest stay empty in their places, and this is called at the end of <see cref="Present"/> so that another frame is
    /// drawn. Schedule that draw for the next animation frame; do not draw inside the call. Null (the default) makes
    /// every picture in the frame that needs it, however long that takes.
    /// <para>A capture of a single frame leaves this null, or sets it to null for that frame.</para>
    /// <para>A picture already in <see cref="Atlas"/>, however it got there, is drawn at once. Those of a pre-baked
    /// <c>.sdfg</c> count from the frame after its first use, or at once after <see cref="PrimeFonts"/> (up to 96 glyphs
    /// are inserted per frame, and <see cref="PrimeFonts"/> runs at most 8 such rounds).</para>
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
                _frameGlyphs.Forget();
                _noRoomFrames = 0;
            }
        }
    }

    /// <summary>
    /// The time one frame spends on pictures of new characters while <see cref="RequestFrame"/> is set. A frame always
    /// makes at least one. An emoji is made at once, since its size is known only from its picture, and its time counts.
    /// <para>Left alone, it is 4 ms, or what the last frame took from <see cref="Clear"/> to the end of
    /// <see cref="Present"/> without its pictures when that is longer, and never more than 100 ms. So a page that takes
    /// long to repaint gets several pictures out of one repaint, and a frame takes at most about twice what the page
    /// needs anyway, plus the picture begun last. Only a frame that follows one with characters waiting is measured: the
    /// first two frames of a new text have 4 ms. Read after <see cref="Present"/>, it is the time of the next frame.</para>
    /// <para>Once set, it is that value in every frame.</para>
    /// </summary>
    public TimeSpan GlyphTimePerFrame
    {
        get => _glyphTimePerFrame ?? TimeSpan.FromTicks(
            Math.Clamp(_frameGlyphs.Rest.Ticks, LeastGlyphTimePerFrame.Ticks, MostGlyphTimePerFrame.Ticks));
        set => _glyphTimePerFrame = value;
    }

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

    // The glyph to draw now, or false for one that waits. None waits while RequestFrame is null.
    private bool TryFetchSdfGlyph(in ShapedGlyph sg, string fontFamily, float fontSize, out SdfFontAtlas.GlyphInfo glyph)
    {
        // Neither of these reads the clock: a frame that is not timed, and a glyph the atlas already has.
        if (!_frameGlyphs.Timed || HasSdfGlyph(in sg, fontFamily))
        {
            glyph = ResolveSdfGlyph(in sg, fontFamily, fontSize);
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

        return true;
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
