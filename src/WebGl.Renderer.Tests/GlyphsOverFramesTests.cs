using DIR.Lib;
using SharpAstro.Fonts.Rendering;
using SharpAstro.Fonts.Tables.Cmap;
using SharpAstro.Raster;
using Shouldly;
using System.Text;
using WebGl.Renderer.Tests.Fakes;
using static WebGl.Renderer.Tests.Fakes.TestGeometry;
using Xunit;

namespace WebGl.Renderer.Tests;

/// <summary>
/// With <see cref="WebGlRenderer.RequestFrame"/> set, the pictures of new characters are made over several frames.
/// The clock moves one millisecond at each reading, so a picture costs one millisecond and nothing waits on a real one.
/// A frame that follows one with characters waiting is measured too: after n pictures, it took n + 1 ms without them.
/// A page with work of its own is the clock moved by hand between two draws.
/// </summary>
public sealed class GlyphsOverFramesTests : IDisposable
{
    private static readonly string FontPath = Path.Combine("Fonts", "DejaVuSans.ttf");
    private static readonly string EmojiFontPath = Path.Combine("Fonts", "Noto-COLRv1-subset.ttf");
    private static readonly RGBAColor32 Ink = new(255, 255, 255, 255);

    // Ten different characters, none of them blank.
    private const string Ten = "abcdefghij";

    // Sixty, the ten above among them: more than any frame of a slow page here makes.
    private const string Sixty = Ten + "klmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ01234567";

    private readonly FakeWebGlBridge _bridge = new();
    private readonly WebGlRenderer _renderer;
    private readonly StepClock _clock = new();
    private int _requests;
    private DirectoryInfo? _cacheDirectory;

    public GlyphsOverFramesTests()
    {
        _renderer = WebGlRenderer.Create(_bridge, "frames-canvas", 400, 300);
        _renderer.Clock = _clock;
    }

    public void Dispose()
    {
        _renderer.Dispose();
        _cacheDirectory?.Delete(recursive: true);
    }

    [Fact]
    public void AFrame_StopsWhenItsTimeIsUsedUp_AndAsksForAnotherOnce()
    {
        _renderer.RequestFrame = () => _requests++;
        var held = _renderer.Atlas.Footprint.Glyphs;

        _renderer.Clear(new RGBAColor32(0, 0, 0, 255));
        Draw(_renderer, Ten);
        _requests.ShouldBe(0, "asked at the end of the frame, not inside it");
        _renderer.Present();

        (_renderer.Atlas.Footprint.Glyphs - held).ShouldBe(4, "4 ms of pictures at 1 ms each");
        Quads(_bridge).Count.ShouldBe(4);
        _renderer.GlyphsWaiting.ShouldBeTrue();
        _requests.ShouldBe(1);
    }

    [Fact]
    public void AFrame_WithNoTimeAtAll_StillMakesOnePicture()
    {
        _renderer.RequestFrame = () => _requests++;
        _renderer.GlyphTimePerFrame = TimeSpan.Zero;

        for (var frame = 1; frame <= 3; frame++)
        {
            Frame(_renderer, Ten);
            Quads(_bridge).Count.ShouldBe(frame);
        }
        _requests.ShouldBe(3);
    }

    [Fact]
    public void EveryFrame_DrawsInTheFinishedPlaces_AndTheLastEqualsAllAtOnce_ThenNothingMoreIsAsked()
    {
        const string text = "The quick brown fox\njumps over Ünïcödé dogs";
        var allAtOnce = new FakeWebGlBridge();
        using var reference = WebGlRenderer.Create(allAtOnce, "at-once-canvas", 400, 300);
        Frame(reference, text, TextAlign.Center);
        var finished = Quads(allAtOnce);
        _renderer.RequestFrame = () => _requests++;

        var frames = 0;
        do
        {
            Frame(_renderer, text, TextAlign.Center);
            frames++;
            var quads = Quads(_bridge);
            quads.ShouldAllBe(quad => finished.Contains(quad));
            _requests.ShouldBe(_renderer.GlyphsWaiting ? frames : frames - 1);
        }
        while (_renderer.GlyphsWaiting && frames < 100);

        _renderer.GlyphsWaiting.ShouldBeFalse();
        frames.ShouldBeGreaterThan(3);
        _bridge.Flushes[^1].Vertices.ShouldBe(allAtOnce.Flushes[^1].Vertices);

        var readings = _clock.Readings;
        Frame(_renderer, text, TextAlign.Center);
        _requests.ShouldBe(frames - 1);
        _clock.Readings.ShouldBe(readings, "a glyph known to be there is not timed");
        _bridge.Flushes[^1].Vertices.ShouldBe(allAtOnce.Flushes[^1].Vertices);
    }

    [Fact]
    public void APageThatTakesLonger_GetsMorePictures_FromTheThirdFrameOn()
    {
        _renderer.RequestFrame = () => _requests++;

        // The page takes 20 ms of its own in every frame. The first two still have 4 ms.
        SlowFrame(Sixty, 20).ShouldBe(4);
        _renderer.GlyphTimePerFrame.ShouldBe(Ms(4), "the first frame of a text is not measured");
        SlowFrame(Sixty, 20).ShouldBe(4);

        // Frame two took its 20 ms and the 5 ms around its four pictures.
        _renderer.GlyphTimePerFrame.ShouldBe(Ms(25));
        SlowFrame(Sixty, 20).ShouldBe(25);
    }

    [Fact]
    public void ASlowFrame_GivesTheNextOneNoMoreThanTheLimit()
    {
        _renderer.RequestFrame = () => _requests++;

        SlowFrame(Sixty, 1000);
        SlowFrame(Sixty, 1000);

        _renderer.GlyphsWaiting.ShouldBeTrue();
        _renderer.GlyphTimePerFrame.ShouldBe(Ms(100));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 2)]
    [InlineData(7, 7)]
    public void ASetTime_IsKept_BesideASlowPage(int milliseconds, int pictures)
    {
        _renderer.RequestFrame = () => _requests++;
        _renderer.GlyphTimePerFrame = Ms(milliseconds);

        for (var frame = 1; frame <= 4; frame++)
        {
            SlowFrame(Sixty, 50).ShouldBe(pictures);
            _renderer.GlyphTimePerFrame.ShouldBe(Ms(milliseconds));
        }
    }

    [Fact]
    public void AfterACompleteText_TheNextOneStartsAtFourMilliseconds()
    {
        _renderer.RequestFrame = () => _requests++;
        SlowFrame(Ten, 50);
        SlowFrame(Ten, 50);
        _renderer.GlyphTimePerFrame.ShouldBe(Ms(55));
        SlowFrame(Ten, 50);
        _renderer.GlyphsWaiting.ShouldBeFalse();
        _renderer.GlyphTimePerFrame.ShouldBe(Ms(4));

        // The frame that brings new characters follows a complete one, so no clock is read but for its pictures.
        var readings = _clock.Readings;
        SlowFrame(Sixty, 50).ShouldBe(4);
        _clock.Readings.ShouldBe(readings + 2 * 4);
    }

    [Fact]
    public void SettingRequestFrameToNull_ForgetsWhatTheLastFrameTook()
    {
        _renderer.RequestFrame = () => _requests++;
        SlowFrame(Sixty, 50);
        SlowFrame(Sixty, 50);
        _renderer.GlyphTimePerFrame.ShouldBe(Ms(55));

        _renderer.RequestFrame = null;

        _renderer.GlyphTimePerFrame.ShouldBe(Ms(4));
        _renderer.RequestFrame = () => _requests++;
        var readings = _clock.Readings;
        SlowFrame(Sixty, 50).ShouldBe(4);
        _clock.Readings.ShouldBe(readings + 2 * 4);
    }

    [Fact]
    public void AfterAFrameGivenUpHalfWay_NothingIsLeftOfWhatTheOneBeforeItTook()
    {
        _renderer.RequestFrame = () => _requests++;
        SlowFrame(Sixty, 50);
        SlowFrame(Sixty, 50);

        // Cleared and never presented, with nothing of it waiting.
        _renderer.Clear(new RGBAColor32(0, 0, 0, 255));
        _renderer.GlyphTimePerFrame.ShouldBe(Ms(55), "the frame given up still has the figure");

        SlowFrame(Sixty, 50).ShouldBe(4);
        _renderer.GlyphTimePerFrame.ShouldBe(Ms(4), "it follows a frame that waited for nothing, so it is not measured");
    }

    [Fact]
    public void AnEmojisTime_IsNotTakenForThePages()
    {
        _renderer.RequestFrame = () => _requests++;
        Frame(_renderer, Ten);

        // In the second frame an emoji is made that takes 30 ms. The reading that begins it is 30 ms on as well, and
        // that much is the page's.
        _renderer.Clear(new RGBAColor32(0, 0, 0, 255));
        _clock.Step = 30;
        _renderer.DrawText("\U0001F5BC", EmojiFontPath, 32f, Ink, Rect(0, 0, 400, 300), TextAlign.Near);
        _clock.Step = 1;
        Draw(_renderer, Ten);
        _renderer.Present();

        _renderer.ColorGlyphAtlas.PicturesMade.ShouldBe(1);
        _renderer.GlyphsWaiting.ShouldBeTrue();
        // 30 before the emoji, and 1 before and 1 after the one letter. With the emoji's own 30 ms it would be 62.
        _renderer.GlyphTimePerFrame.ShouldBe(Ms(32));
    }

    [Fact]
    public void SeveralDrawTextCalls_ShareTheTimeOfOneFrame()
    {
        _renderer.RequestFrame = () => _requests++;
        var held = _renderer.Atlas.Footprint.Glyphs;

        _renderer.Clear(new RGBAColor32(0, 0, 0, 255));
        Draw(_renderer, "abc");
        Draw(_renderer, "defgh");
        Draw(_renderer, "ij");
        _renderer.Present();

        (_renderer.Atlas.Footprint.Glyphs - held).ShouldBe(4);
        Quads(_bridge).Count.ShouldBe(4);
        _requests.ShouldBe(1, "once per frame, however many texts wait");
    }

    [Fact]
    public void AnEmojiInTheLine_IsMadeAtOnce_AndItsTimeCounts()
    {
        _renderer.TextShaper = new EmojiAmongOutlinesShaper(_renderer);
        _renderer.RequestFrame = () => _requests++;

        _renderer.Clear(new RGBAColor32(0, 0, 0, 255));
        // Five outlines, then the emoji: it is made by the measuring of the line, before the first of them is fetched.
        _renderer.DrawText("abcde\U0001F5BC", EmojiFontPath, 32f, Ink, Rect(0, 0, 400, 300), TextAlign.Near);
        _renderer.Present();

        _renderer.ColorGlyphAtlas.PicturesMade.ShouldBe(1);
        var draws = Cmd.Decode(_bridge.Flushes[^1].Commands).Where(c => c.Op == Opcode.Draw).ToList();
        // The emoji's millisecond leaves three of the four for outlines.
        draws.Select(d => d.Slots[1] / 6).ShouldBe([3, 1]);
        _renderer.GlyphsWaiting.ShouldBeTrue();
        _requests.ShouldBe(1);
    }

    [Fact]
    public void WithoutRequestFrame_OneFrameHasEveryPicture_AndTheClockIsNotRead()
    {
        _renderer.GlyphTimePerFrame = TimeSpan.Zero;

        Frame(_renderer, Ten);

        Quads(_bridge).Count.ShouldBe(10);
        _renderer.GlyphsWaiting.ShouldBeFalse();
        _clock.Readings.ShouldBe(0);
    }

    [Fact]
    public void WhatAFrameWithoutRequestFrameDrew_IsNotWaitedFor()
    {
        Frame(_renderer, Ten);
        _renderer.RequestFrame = () => _requests++;
        _renderer.GlyphTimePerFrame = TimeSpan.Zero;

        // k is new and takes all the frame's time; the ten after it are in the atlas.
        Frame(_renderer, "k" + Ten);

        Quads(_bridge).Count.ShouldBe(11);
        _renderer.GlyphsWaiting.ShouldBeFalse();
        _requests.ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatADirectCallPutInTheAtlas_IsNotWaitedFor(bool byGlyphId)
    {
        if (byGlyphId) _renderer.TextShaper = new GlyphIdShaper();
        foreach (var rune in Ten.EnumerateRunes())
        {
            if (!byGlyphId)
            {
                _renderer.Atlas.GetGlyph(FontPath, 16f, rune);
                continue;
            }
            var id = _renderer.Atlas.Rasterizer.ResolveGlyphIdentity(FontPath, rune, charCode: -1, GlyphMapHint.Auto);
            _renderer.Atlas.GetGlyphByGid(FontPath, id.Gid, id.Type1Name);
        }
        _renderer.RequestFrame = () => _requests++;
        _renderer.GlyphTimePerFrame = TimeSpan.Zero;

        Frame(_renderer, "k" + Ten);

        Quads(_bridge).Count.ShouldBe(11);
        _renderer.GlyphsWaiting.ShouldBeFalse();
        _requests.ShouldBe(0);
    }

    [Fact]
    public void WhatPrimeFontsReadFromAnSdfg_IsNotWaitedFor()
    {
        using var cache = BakedCacheOfTen();
        var bridge = new FakeWebGlBridge();
        using var baked = WebGlRenderer.Create(bridge, "baked-canvas", 400, 300, diskCache: cache);
        baked.Clock = _clock;
        baked.PrimeFonts(FontPath);
        baked.RequestFrame = () => _requests++;
        baked.GlyphTimePerFrame = TimeSpan.Zero;

        Frame(baked, "k" + Ten);

        Quads(bridge).Count.ShouldBe(11);
        baked.GlyphsWaiting.ShouldBeFalse();
        _requests.ShouldBe(0);
    }

    [Fact]
    public void WhatAnSdfgHolds_IsDrawnFromTheFrameAfterItsFirstUse()
    {
        using var cache = BakedCacheOfTen();
        var bridge = new FakeWebGlBridge();
        using var baked = WebGlRenderer.Create(bridge, "baked-canvas", 400, 300, diskCache: cache);
        baked.Clock = _clock;
        baked.RequestFrame = () => _requests++;
        baked.GlyphTimePerFrame = TimeSpan.Zero;

        Frame(baked, Ten);
        Quads(bridge).Count.ShouldBe(1);
        _requests.ShouldBe(1);

        // Its BeginFrame inserts what the first use read from the file.
        Frame(baked, Ten);

        Quads(bridge).Count.ShouldBe(10);
        baked.GlyphsWaiting.ShouldBeFalse();
        _requests.ShouldBe(1);
    }

    // A .sdfg that holds the pictures of Ten, opened as a pre-baked one is.
    private SdfGlyphDiskCache BakedCacheOfTen()
    {
        _cacheDirectory = Directory.CreateTempSubdirectory("webgl-sdfg-");
        using (var writer = Open(readOnly: false))
        using (var first = WebGlRenderer.Create(new FakeWebGlBridge(), "baking-canvas", 400, 300, diskCache: writer))
        {
            Frame(first, Ten);
        }
        return Open(readOnly: true);

        SdfGlyphDiskCache Open(bool readOnly) =>
            new(_cacheDirectory.FullName, SdfFontAtlas.SdfRasterSize, SdfFontAtlas.SdfSpread, readOnly);
    }

    [Fact]
    public void SettingRequestFrameToNull_LeavesNothingWaiting()
    {
        _renderer.RequestFrame = () => _requests++;
        Frame(_renderer, Ten);
        _renderer.GlyphsWaiting.ShouldBeTrue();

        _renderer.RequestFrame = null;

        _renderer.GlyphsWaiting.ShouldBeFalse();
    }

    [Fact]
    public void AGlyphLargerThanAPage_IsNotWaitedFor_AndTheOnesAfterItStillCome()
    {
        var bridge = new FakeWebGlBridge { MaxTextureSize = 64 };
        using var small = WebGlRenderer.Create(bridge, "small-page-canvas", 400, 300);
        small.Clock = _clock;
        small.RequestFrame = () => _requests++;
        small.GlyphTimePerFrame = TimeSpan.Zero;
        // The case is there only if W does not fit a page and the two others do.
        small.Atlas.MeasureGlyph(FontPath, new Rune('W')).Width.ShouldBeGreaterThan(small.Atlas.PageDimension);
        small.Atlas.MeasureGlyph(FontPath, new Rune('i')).Width.ShouldBeLessThanOrEqualTo(small.Atlas.PageDimension);
        var held = small.Atlas.Footprint.Glyphs;

        var frames = 0;
        do
        {
            Frame(small, "Wil");
            frames++;
        }
        while (small.GlyphsWaiting && frames < 20);

        frames.ShouldBe(2);
        _requests.ShouldBe(1);
        Quads(bridge).Count.ShouldBe(2);
        (small.Atlas.Footprint.Glyphs - held).ShouldBe(2);
    }

    [Fact]
    public void ATextThatNeedsMorePagesThanThereAre_StopsAsking_AndASmallerOneAsksAgain()
    {
        const string text = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var bridge = new FakeWebGlBridge { MaxTextureSize = 64 };
        using var small = WebGlRenderer.Create(bridge, "few-pages-canvas", 400, 300);
        small.Clock = _clock;
        small.RequestFrame = () => _requests++;

        var frames = 0;
        do
        {
            Frame(small, text);
            frames++;
        }
        while (small.GlyphsWaiting && frames < 200);

        small.GlyphsWaiting.ShouldBeFalse("the asking ends");
        _requests.ShouldBe(frames - 1);
        Quads(bridge).Count.ShouldBeLessThan(text.Length, "else the text fits and the case is not there");

        _requests = 0;
        small.GlyphTimePerFrame = TimeSpan.Zero;
        frames = 0;
        do
        {
            Frame(small, "il");
            frames++;
        }
        while (small.GlyphsWaiting && frames < 20);

        small.GlyphsWaiting.ShouldBeFalse();
        _requests.ShouldBeGreaterThan(0);
        Quads(bridge).Count.ShouldBe(2);
    }

    private static void Draw(WebGlRenderer renderer, string text, TextAlign align = TextAlign.Near)
        => renderer.DrawText(text, FontPath, 16f, Ink, Rect(0, 0, 400, 300), align, align);

    private static void Frame(WebGlRenderer renderer, string text, TextAlign align = TextAlign.Near)
    {
        renderer.Clear(new RGBAColor32(0, 0, 0, 255));
        Draw(renderer, text, align);
        renderer.Present();
    }

    // A frame of a page that has work of its own, between a first draw and the text's: how many pictures it made.
    private int SlowFrame(string text, int ownMilliseconds)
    {
        var held = _renderer.Atlas.Footprint.Glyphs;
        _renderer.Clear(new RGBAColor32(0, 0, 0, 255));
        _renderer.FillRectangle(Rect(0, 0, 10, 10), Ink);
        _clock.Advance(ownMilliseconds);
        Draw(_renderer, text);
        _renderer.Present();
        return _renderer.Atlas.Footprint.Glyphs - held;
    }

    private static TimeSpan Ms(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    // The top left and bottom right corner of every glyph quad the last frame drew.
    private static List<(float X0, float Y0, float X1, float Y1)> Quads(FakeWebGlBridge bridge)
    {
        var (commands, vertices) = bridge.Flushes[^1];
        var quads = new List<(float, float, float, float)>();
        foreach (var draw in Cmd.Decode(commands).Where(c => c.Op == Opcode.Draw))
        {
            // Six vertices of x, y, u, v per quad: vertex 0 is the top left corner, vertex 2 the bottom right one.
            for (var first = draw.Slots[0]; first < draw.Slots[0] + draw.Slots[1] * 4; first += 6 * 4)
            {
                quads.Add((vertices[first], vertices[first + 1], vertices[first + 8], vertices[first + 9]));
            }
        }
        return quads;
    }

    private sealed class StepClock : TimeProvider
    {
        private long _now;

        public int Readings { get; private set; }

        public override long TimestampFrequency => 1000;

        /// <summary>How far each reading moves the clock.</summary>
        public int Step { get; set; } = 1;

        /// <summary>Time that passes with no reading.</summary>
        public void Advance(int milliseconds) => _now += milliseconds;

        public override long GetTimestamp()
        {
            Readings++;
            return _now += Step;
        }
    }

    // One face for a line with an emoji: the emoji subset's own layer glyphs are its outlines, so the letters of the
    // text are given those, and the emoji its own glyph.
    private sealed class EmojiAmongOutlinesShaper : ITextShaper
    {
        private readonly List<uint> _outlines = [];

        public EmojiAmongOutlinesShaper(WebGlRenderer renderer)
        {
            var emoji = renderer.Atlas.Rasterizer
                .ResolveGlyphIdentity(EmojiFontPath, new Rune(0x1F5BC), charCode: -1, GlyphMapHint.Auto).Gid;
            var camera = renderer.Atlas.Rasterizer
                .ResolveGlyphIdentity(EmojiFontPath, new Rune(0x1F4F7), charCode: -1, GlyphMapHint.Auto).Gid;
            for (uint gid = 1; gid < 200 && _outlines.Count < 5; gid++)
            {
                if (gid == emoji || gid == camera) continue;
                var metrics = renderer.Atlas.MeasureGlyphByGid(EmojiFontPath, gid);
                if (metrics.Width > 0 && metrics.Height > 0) _outlines.Add(gid);
            }
            _outlines.Count.ShouldBe(5, "outline glyphs in the emoji face");
        }

        public void Shape(ReadOnlySpan<char> text, string fontPath, float fontSize,
            ManagedFontRasterizer rasterizer, List<ShapedGlyph> output)
        {
            output.Clear();
            foreach (var rune in text.EnumerateRunes())
            {
                var id = rasterizer.ResolveGlyphIdentity(fontPath, rune, charCode: -1, GlyphMapHint.Auto);
                if (rune.IsAscii) id = id with { Gid = _outlines[rune.Value - 'a'], Type1Name = null };
                output.Add(new ShapedGlyph(rune, id, output.Count, XAdvanceAdjust: 0f, XOffset: 0f, YOffset: 0f));
            }
        }
    }
}
