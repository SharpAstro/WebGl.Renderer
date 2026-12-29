using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DIR.Lib;
using SharpAstro.Raster;
using SharpAstro.Fonts.Rendering;
using WebGl.Renderer.Interop;

namespace WebGl.Renderer;

/// <summary>
/// WebGL2 backend for <see cref="Renderer{TSurface}"/>, hosted in Blazor WebAssembly. Every draw
/// method synchronously appends to <see cref="WebGlContext"/>'s command/vertex streams; one
/// <see cref="Present"/> per frame hands both to the JS shim in a single interop call (plus a
/// separate atlas-sync call when glyph pages changed). Text renders through the shared
/// <see cref="SdfFontAtlas"/> core (DIR.Lib) with the same MTSDF shader math as the desktop
/// Vulkan renderer — our own managed rasterizer, no browser text APIs. A colour glyph (COLR/CBDT
/// emoji) routes instead to <see cref="WebGlColorGlyphAtlas"/>, a second RGBA bitmap atlas the
/// MTSDF field cannot represent — see the text-rendering partial's class doc for the routing rule.
///
/// <para>Frame shape (mirrors the Chess.Web canvas pattern, render-on-demand, no RAF loop):
/// <c>Clear(bg)</c> → GameUI/caller issues draws → <c>Present()</c>. A host that sets <see cref="RequestFrame"/>
/// is asked for another one while new characters wait for their pictures.</para>
/// </summary>
public sealed partial class WebGlRenderer : Renderer<WebGlContext>
{
    private readonly IWebGlBridge _bridge;
    private readonly SdfFontAtlas _atlas;
    private readonly WebGlSdfAtlasBackend _atlasBackend;
    private readonly WebGlColorGlyphAtlas _colorGlyphAtlas;
    private readonly ManagedFontRasterizer _rasterizer;
    private readonly bool _ownsRasterizer;

    // Tracked as int so custom pipeline ids (which continue past the fixed PipelineId table)
    // share the same redundant-switch elision as the built-ins.
    private int? _activePipeline;
    private RGBAColor32? _activeColor;

    // WhenPipelineReadyAsync's one task per pipeline id. The renderer lives on the browser's single thread.
    private readonly Dictionary<int, Task> _pipelineReady = [];

    private WebGlRenderer(WebGlContext ctx, IWebGlBridge bridge,
        ManagedFontRasterizer rasterizer, bool ownsRasterizer, SdfGlyphDiskCache? diskCache)
        : base(ctx)
    {
        _bridge = bridge;
        _rasterizer = rasterizer;
        _ownsRasterizer = ownsRasterizer;
        // Backend before atlas: the core ctor allocates page 0 and fires OnPageCreated(0) inline.
        _atlasBackend = new WebGlSdfAtlasBackend(ctx);
        _atlas = new SdfFontAtlas(rasterizer,
            maxTextureDimension: ctx.MaxTextureSize,
            framesInFlight: 1,                 // no frame pipelining in WebGL
            backend: _atlasBackend,
            diskCache: diskCache,
            synchronousRasterize: true);       // browser WASM: no real thread pool without COOP/COEP
        _colorGlyphAtlas = new WebGlColorGlyphAtlas(ctx, rasterizer, ctx.MaxTextureSize, _frameGlyphs);
    }

    /// <summary>
    /// Async because <c>[JSImport]</c> requires its ES module loaded first (JSHost.ImportAsync);
    /// everything after that — including every render method — is synchronous.
    /// A pre-baked <c>.sdfg</c> written into <paramref name="diskCache"/>'s directory before this
    /// call gives zero-rasterization startup (the atlas bulk-loads it on first glyph use).
    /// </summary>
    [SupportedOSPlatform("browser")]
    public static async Task<WebGlRenderer> CreateAsync(string canvasId, uint width, uint height,
        ManagedFontRasterizer? rasterizer = null, SdfGlyphDiskCache? diskCache = null)
    {
        // Version-stamped import: the path is NOT fingerprinted by Blazor's asset pipeline, so
        // without the query a browser pairs a CACHED module from a previous package version with
        // the new assembly (e.g. "registerPipeline must be a Function but was undefined" on a
        // static host right after a deploy). The informational version changes per package build.
        await System.Runtime.InteropServices.JavaScript.JSHost.ImportAsync(
            JsWebGlBridge.ModuleName, "../" + StaticAssets.Versioned("webgl-renderer.js"));
        return Create(new JsWebGlBridge(), canvasId, width, height, rasterizer, diskCache);
    }

    /// <summary>Bridge-injected factory — the testability seam (tests pass a recording fake).</summary>
    internal static WebGlRenderer Create(IWebGlBridge bridge, string canvasId, uint width, uint height,
        ManagedFontRasterizer? rasterizer = null, SdfGlyphDiskCache? diskCache = null)
    {
        var surfaceId = bridge.InitContext(canvasId);
        var ctx = new WebGlContext(canvasId, surfaceId, width, height,
            bridge.GetMaxTextureSize(surfaceId), bridge.GetGlVersion(surfaceId));
        bridge.CompilePipelines(surfaceId,
            WebGlPipelines.VertexSources, WebGlPipelines.FragmentSources, WebGlPipelines.FloatsPerVertex);
        return new WebGlRenderer(ctx, bridge, rasterizer ?? new ManagedFontRasterizer(),
            ownsRasterizer: rasterizer is null, diskCache);
    }

    public override uint Width => Surface.Width;
    public override uint Height => Surface.Height;

    /// <summary>The shared atlas — exposed for prewarm/diagnostics (e.g. FrameStats).</summary>
    public SdfFontAtlas Atlas => _atlas;

    /// <summary>The colour-glyph atlas, for the tests.</summary>
    internal WebGlColorGlyphAtlas ColorGlyphAtlas => _colorGlyphAtlas;

    // ---- frame lifecycle -------------------------------------------------------------------------

    /// <summary>Start a frame: reset the draw streams, run the atlas's bounded drains, and record
    /// the clear. Call once per render, before any draw method.</summary>
    public void Clear(RGBAColor32 background)
    {
        Surface.BeginFrame();
        // The new stream carries no scissor, so the base must not still believe one is live: a widget
        // that threw between its push and its pop would otherwise leave every later frame clipped to a
        // rect nobody can name, which reads as content vanishing rather than as the bug behind it.
        ResetClipStack();
        _activePipeline = null;
        _activeColor = null;
        _frameGlyphs.Start();
        _atlas.BeginFrame();
        Surface.Emit(Opcode.Clear, [
            WebGlContext.F(background.RedF), WebGlContext.F(background.GreenF),
            WebGlContext.F(background.BlueF), WebGlContext.F(background.AlphaF)]);
    }

    /// <summary>Flush the frame to the GPU: one atlas-sync interop call when glyph pages changed
    /// (for a pre-baked atlas: once, at startup), then one draw-stream interop call. Synchronous. Then, where
    /// characters wait and <see cref="RequestFrame"/> is set, it is called.</summary>
    public void Present()
    {
        var atlasDirty = _atlasBackend.SyncDirtyPages(_atlas);
        // The colour-glyph atlas is a second, independent page table (its own opcodes, its own
        // dirty tracking) -- OR the two: either one having fresh pixels must trigger the SyncAtlas
        // call, and a consumer that never draws a colour glyph must see no change at all.
        var colorAtlasDirty = _colorGlyphAtlas.SyncDirtyPages();
        if (atlasDirty || colorAtlasDirty || Surface.AtlasCommands.Count > 0)
        {
            _bridge.SyncAtlas(Surface.SurfaceId,
                CollectionsMarshal.AsSpan(Surface.AtlasCommands),
                CollectionsMarshal.AsSpan(Surface.Transfer));
            Surface.ClearAtlasStream();
        }
        _bridge.Flush(Surface.SurfaceId,
            CollectionsMarshal.AsSpan(Surface.Commands),
            CollectionsMarshal.AsSpan(Surface.Vertices));
        AskForTheRest();
        // After the asking, which decides whether anything is left waiting.
        _frameGlyphs.End();
    }

    public override void Resize(uint width, uint height)
    {
        // Only marks the surface size dirty; the SetViewport command is (re)emitted by the next
        // Surface.BeginFrame(). Emitting it here would be discarded by the Clear() -> BeginFrame()
        // that opens the render pass the consumer runs right after Resize() -- see WebGlContext.
        Surface.Resize(width, height);
    }

    /// <summary>
    /// The content→device transform, folded into the projection so the whole frame — text included —
    /// rotates and scales as one. This is the WebGL half of what the Vulkan backend does in
    /// <c>VkRenderer.UpdateProjection</c>; with it a browser host can do the across-the-table 180°
    /// that Android already does.
    /// <para>Only the six affine coefficients cross the bridge, not a finished matrix: the projection
    /// stays JS-side, because that is where the GL NDC Y-flip lives, and because JS builds a projection
    /// at surface creation — before .NET has sent a single command — so whatever composes the two has
    /// to be able to rebuild on its own.</para>
    /// </summary>
    public override ContentTransform ContentTransform
    {
        get => base.ContentTransform;
        set
        {
            base.ContentTransform = value;
            Surface.SetContentTransform(value.ToMatrix3x2());
        }
    }

    public override void Dispose()
    {
        _atlas.Dispose();   // fires OnPageDestroyed per page into the (now-moot) atlas stream
        _bridge.DisposeContext(Surface.SurfaceId);
        if (_ownsRasterizer) _rasterizer.Dispose();
    }

    // ---- pipeline/uniform state tracking ----------------------------------------------------------

    private void EnsurePipeline(PipelineId pipeline) => EnsurePipelineId((int)pipeline);

    private void EnsurePipelineId(int pipelineId)
    {
        if (_activePipeline == pipelineId) return;
        Surface.Emit(Opcode.UseProgram, [pipelineId]);
        _activePipeline = pipelineId;
        _activeColor = null; // uColor lives per program — rebind after a program switch
    }

    private void EnsureColor(RGBAColor32 color)
    {
        if (_activeColor == color) return;
        Surface.Emit(Opcode.SetColor, [
            WebGlContext.F(color.RedF), WebGlContext.F(color.GreenF),
            WebGlContext.F(color.BlueF), WebGlContext.F(color.AlphaF)]);
        _activeColor = color;
    }

    private void EmitDraw(ReadOnlySpan<float> verts, int floatsPerVertex)
    {
        var firstFloat = Surface.AppendVertices(verts);
        Surface.Emit(Opcode.Draw, [firstFloat, verts.Length / floatsPerVertex]);
    }

    // ---- solid shapes (Flat pipeline) ---------------------------------------------------------------

    private static void WriteQuad(Span<float> v, float x0, float y0, float x1, float y1)
    {
        v[0] = x0; v[1] = y0;
        v[2] = x1; v[3] = y0;
        v[4] = x1; v[5] = y1;
        v[6] = x0; v[7] = y0;
        v[8] = x1; v[9] = y1;
        v[10] = x0; v[11] = y1;
    }

    public override void FillRectangle(in RectInt rect, RGBAColor32 fillColor)
    {
        EnsurePipeline(PipelineId.Flat);
        EnsureColor(fillColor);
        Span<float> v = stackalloc float[12];
        WriteQuad(v, rect.UpperLeft.X, rect.UpperLeft.Y, rect.LowerRight.X, rect.LowerRight.Y);
        EmitDraw(v, 2);
    }

    /// <summary>Batches consecutive same-color rects into one vertex run + one draw — on WebGL the
    /// dominant cost is draw-call count, so runs matter more than they did under Vulkan.</summary>
    public override void FillRectangles(ReadOnlySpan<(RectInt Rect, RGBAColor32 Color)> rectangles)
    {
        if (rectangles.IsEmpty) return;
        EnsurePipeline(PipelineId.Flat);

        var i = 0;
        Span<float> quad = stackalloc float[12];
        while (i < rectangles.Length)
        {
            var runColor = rectangles[i].Color;
            var runStart = i;
            while (i < rectangles.Length && rectangles[i].Color == runColor) i++;

            EnsureColor(runColor);
            var firstFloat = Surface.Vertices.Count;
            for (var j = runStart; j < i; j++)
            {
                ref readonly var rect = ref rectangles[j].Rect;
                WriteQuad(quad, rect.UpperLeft.X, rect.UpperLeft.Y, rect.LowerRight.X, rect.LowerRight.Y);
                Surface.AppendVertices(quad);
            }
            Surface.Emit(Opcode.Draw, [firstFloat, (i - runStart) * 6]);
        }
    }

    public override void DrawRectangle(in RectInt rect, RGBAColor32 strokeColor, int strokeWidth)
    {
        EnsurePipeline(PipelineId.Flat);
        EnsureColor(strokeColor);
        float x0 = rect.UpperLeft.X, y0 = rect.UpperLeft.Y;
        float x1 = rect.LowerRight.X, y1 = rect.LowerRight.Y;
        var sw = strokeWidth;
        // Four bars in one 24-vertex run + one draw (mirrors VkRenderer.DrawRectangle).
        Span<float> v = stackalloc float[48];
        WriteQuad(v[..12], x0, y0, x1, y0 + sw);             // top
        WriteQuad(v[12..24], x0, y1 - sw, x1, y1);            // bottom
        WriteQuad(v[24..36], x0, y0 + sw, x0 + sw, y1 - sw);  // left
        WriteQuad(v[36..48], x1 - sw, y0 + sw, x1, y1 - sw);  // right
        EmitDraw(v, 2);
    }

    // ---- lines (Stroke pipeline: quad expansion in the vertex shader) --------------------------------

    public override void DrawLine(float x0, float y0, float x1, float y1, RGBAColor32 color, int thickness = 1)
    {
        EnsurePipeline(PipelineId.Stroke);
        EnsureColor(color);
        Surface.Emit(Opcode.SetExtra, [WebGlContext.F(thickness / 2f)]);
        Span<float> v = stackalloc float[36];
        WriteStrokeSegment(v, x0, y0, x1, y1);
        EmitDraw(v, 6);
    }

    /// <summary>Batched polyline: every segment's 6 stroke vertices go into ONE vertex run + one
    /// <see cref="Opcode.Draw"/> (Stroke pipeline), instead of the base class's one-DrawLine-per-segment
    /// loop (N segments = N gl.drawArrays + N attribute rebinds). Geometry is byte-identical to calling
    /// <see cref="DrawLine"/> per consecutive pair; thickness (the Stroke halfWidth uniform) is uniform
    /// across the run, so it is set once. Mirrors the run-batching in <see cref="FillRectangles"/>.</summary>
    public override void DrawPolyline(ReadOnlySpan<(float X, float Y)> points, RGBAColor32 color, int thickness = 1)
    {
        if (points.Length < 2) return;
        EnsurePipeline(PipelineId.Stroke);
        EnsureColor(color);
        Surface.Emit(Opcode.SetExtra, [WebGlContext.F(thickness / 2f)]);

        var firstFloat = Surface.Vertices.Count;
        Span<float> seg = stackalloc float[36];
        var vertexCount = 0;
        for (var i = 1; i < points.Length; i++)
        {
            WriteStrokeSegment(seg, points[i - 1].X, points[i - 1].Y, points[i].X, points[i].Y);
            Surface.AppendVertices(seg);
            vertexCount += 6;
        }
        if (vertexCount > 0)
            Surface.Emit(Opcode.Draw, [firstFloat, vertexCount]);
    }

    /// <summary>Batched dashed polyline: every visible dash across every segment goes into ONE vertex
    /// run + one <see cref="Opcode.Draw"/>. Dash pattern resets at each vertex (no phase continuity),
    /// matching the base <c>DrawLineDashed</c> semantics. Degrades to <see cref="DrawPolyline"/> when
    /// either length is non-positive.</summary>
    public override void DrawPolylineDashed(ReadOnlySpan<(float X, float Y)> points, RGBAColor32 color,
        float dashLength, float gapLength, int thickness = 1)
    {
        if (points.Length < 2) return;
        if (dashLength <= 0f || gapLength <= 0f) { DrawPolyline(points, color, thickness); return; }
        EnsurePipeline(PipelineId.Stroke);
        EnsureColor(color);
        Surface.Emit(Opcode.SetExtra, [WebGlContext.F(thickness / 2f)]);

        var firstFloat = Surface.Vertices.Count;
        Span<float> seg = stackalloc float[36];
        var vertexCount = 0;
        var period = dashLength + gapLength;
        for (var i = 1; i < points.Length; i++)
        {
            float x0 = points[i - 1].X, y0 = points[i - 1].Y;
            var dx = points[i].X - x0;
            var dy = points[i].Y - y0;
            var len = MathF.Sqrt(dx * dx + dy * dy);
            if (len <= 0f) continue;
            var ux = dx / len;
            var uy = dy / len;
            for (var t = 0f; t < len; t += period)
            {
                var dashEnd = MathF.Min(t + dashLength, len);
                WriteStrokeSegment(seg, x0 + ux * t, y0 + uy * t, x0 + ux * dashEnd, y0 + uy * dashEnd);
                Surface.AppendVertices(seg);
                vertexCount += 6;
            }
        }
        if (vertexCount > 0)
            Surface.Emit(Opcode.Draw, [firstFloat, vertexCount]);
    }

    // 6 verts × (P0, P1, params(side, end)); the VS does pos = mix(P0,P1,end) + normal*side*halfWidth.
    private static void WriteStrokeSegment(Span<float> v, float x0, float y0, float x1, float y1)
    {
        WriteStrokeVertex(v, 0, x0, y0, x1, y1, -1f, 0f);
        WriteStrokeVertex(v, 6, x0, y0, x1, y1, +1f, 0f);
        WriteStrokeVertex(v, 12, x0, y0, x1, y1, +1f, 1f);
        WriteStrokeVertex(v, 18, x0, y0, x1, y1, -1f, 0f);
        WriteStrokeVertex(v, 24, x0, y0, x1, y1, +1f, 1f);
        WriteStrokeVertex(v, 30, x0, y0, x1, y1, -1f, 1f);
    }

    private static void WriteStrokeVertex(Span<float> v, int at,
        float p0x, float p0y, float p1x, float p1y, float side, float end)
    {
        v[at] = p0x; v[at + 1] = p0y;
        v[at + 2] = p1x; v[at + 3] = p1y;
        v[at + 4] = side; v[at + 5] = end;
    }

    // ---- ellipses (Ellipse pipeline: the pixel-distance rule in the fragment shader) -----------------

    /// <summary>
    /// The one draw behind every ellipse entry point: six vertices of <c>pos + local</c> on the
    /// Ellipse pipeline, with <paramref name="strokeWidth"/> in PIXELS on <c>uExtra</c>, 0 being the
    /// fill. The rule the shader evaluates is the one on the base's corner
    /// <c>DrawEllipse(c00, c10, c11, c01, colour, strokeWidth)</c>, and so is the footprint: the
    /// corners grown by <c>w/2 + 1</c> px along each axis, which is where the anti-aliased rim lands.
    /// The same padding SdlVulkan.Renderer's <c>EllipseQuad</c> applies.
    /// </summary>
    private void EmitEllipseQuad((float X, float Y) c00, (float X, float Y) c10,
                                 (float X, float Y) c11, (float X, float Y) c01,
                                 RGBAColor32 color, float strokeWidth)
    {
        // The corners imply the axes, as in the base default: c10 - c00 spans 2u, c01 - c00 spans 2v.
        // c11 is implied by the other three and is not read.
        var ux = (c10.X - c00.X) * 0.5f;
        var uy = (c10.Y - c00.Y) * 0.5f;
        var vx = (c01.X - c00.X) * 0.5f;
        var vy = (c01.Y - c00.Y) * 0.5f;
        var cx = c00.X + ux + vx;
        var cy = c00.Y + uy + vy;

        var pad = (strokeWidth * 0.5f) + 1f;
        var eu = 1f + (pad / MathF.Max(MathF.Sqrt((ux * ux) + (uy * uy)), 1e-6f));
        var ev = 1f + (pad / MathF.Max(MathF.Sqrt((vx * vx) + (vy * vy)), 1e-6f));

        EnsurePipeline(PipelineId.Ellipse);
        EnsureColor(color);
        Surface.Emit(Opcode.SetExtra, [WebGlContext.F(strokeWidth)]);

        // 6 verts x (pos, local); local runs a little past +-1 by the padding, and the FS reads only
        // its length.
        Span<float> v = stackalloc float[24];
        WriteEllipseVertex(v, 0, cx - (eu * ux) - (ev * vx), cy - (eu * uy) - (ev * vy), -eu, -ev);
        WriteEllipseVertex(v, 4, cx + (eu * ux) - (ev * vx), cy + (eu * uy) - (ev * vy), +eu, -ev);
        WriteEllipseVertex(v, 8, cx + (eu * ux) + (ev * vx), cy + (eu * uy) + (ev * vy), +eu, +ev);
        WriteEllipseVertex(v, 12, cx - (eu * ux) - (ev * vx), cy - (eu * uy) - (ev * vy), -eu, -ev);
        WriteEllipseVertex(v, 16, cx + (eu * ux) + (ev * vx), cy + (eu * uy) + (ev * vy), +eu, +ev);
        WriteEllipseVertex(v, 20, cx - (eu * ux) + (ev * vx), cy - (eu * uy) + (ev * vy), -eu, +ev);
        EmitDraw(v, 4);
    }

    private static void WriteEllipseVertex(Span<float> v, int at, float x, float y, float localX, float localY)
    {
        v[at] = x; v[at + 1] = y;
        v[at + 2] = localX; v[at + 3] = localY;
    }

    public override void FillEllipse(in RectInt rect, RGBAColor32 fillColor)
    {
        // DIR.Lib's one rect-to-corners expansion, so this backend and Vulkan cannot each pick their own.
        var (c00, c10, c11, c01) = EllipseCorners(rect);
        FillEllipse(c00, c10, c11, c01, fillColor);
    }

    /// <inheritdoc/>
    /// <remarks>One quad on the Ellipse pipeline in place of the base coverage default; the rule
    /// both implement is stated once on the base declaration.</remarks>
    public override void FillEllipse((float X, float Y) c00, (float X, float Y) c10,
                                     (float X, float Y) c11, (float X, float Y) c01, RGBAColor32 fillColor)
        => EmitEllipseQuad(c00, c10, c11, c01, fillColor, strokeWidth: 0f);

    /// <inheritdoc/>
    /// <remarks>One quad on the Ellipse pipeline in place of the base coverage default; the rule
    /// both implement is stated once on the base declaration.</remarks>
    public override void DrawEllipse((float X, float Y) c00, (float X, float Y) c10,
                                     (float X, float Y) c11, (float X, float Y) c01,
                                     RGBAColor32 strokeColor, float strokeWidth)
    {
        if (strokeWidth <= 0f) return;
        EmitEllipseQuad(c00, c10, c11, c01, strokeColor, strokeWidth);
    }

    /// <summary>
    /// Rounded-rect fill as a SINGLE distance-field quad, replacing the base class's
    /// one-span-per-row scanline fallback. That fallback is especially costly here: every span
    /// would be its own command-buffer draw crossing into JS, so a 200px panel would cost 200
    /// records instead of one.
    /// <para>
    /// One quad also means every pixel is covered exactly once, so a translucent fill blends the
    /// same amount in the corners as in the middle -- the property the CPU fallback emits
    /// non-overlapping spans to preserve.
    /// </para>
    /// A zero (or negative) radius delegates to <see cref="FillRectangle"/>, so the square path
    /// is untouched. The radius clamps to half the shorter side, matching the base class.
    /// </summary>
    public override void FillRoundedRectangle(in RectInt rect, RGBAColor32 fillColor, float cornerRadius)
    {
        float x0 = Math.Min(rect.UpperLeft.X, rect.LowerRight.X);
        float x1 = Math.Max(rect.UpperLeft.X, rect.LowerRight.X);
        float y0 = Math.Min(rect.UpperLeft.Y, rect.LowerRight.Y);
        float y1 = Math.Max(rect.UpperLeft.Y, rect.LowerRight.Y);
        var halfW = (x1 - x0) * 0.5f;
        var halfH = (y1 - y0) * 0.5f;
        if (halfW <= 0f || halfH <= 0f) return;

        var radius = MathF.Min(cornerRadius, MathF.Min(halfW, halfH));
        if (radius <= 0f)
        {
            FillRectangle(in rect, fillColor);
            return;
        }

        EnsurePipeline(PipelineId.RoundRect);
        EnsureColor(fillColor);

        // 6 verts x (pos, localPx, halfPx, radiusPx). The last three are identical at every vertex --
        // constant across the quad, so interpolation reproduces them per fragment and no uniform is
        // needed (uExtra is a single float; a rounded box needs three parameters).
        Span<float> v = stackalloc float[42];
        WriteRoundRectVertex(v, 0, x0, y0, -halfW, -halfH, halfW, halfH, radius);
        WriteRoundRectVertex(v, 7, x1, y0, +halfW, -halfH, halfW, halfH, radius);
        WriteRoundRectVertex(v, 14, x1, y1, +halfW, +halfH, halfW, halfH, radius);
        WriteRoundRectVertex(v, 21, x0, y0, -halfW, -halfH, halfW, halfH, radius);
        WriteRoundRectVertex(v, 28, x1, y1, +halfW, +halfH, halfW, halfH, radius);
        WriteRoundRectVertex(v, 35, x0, y1, -halfW, +halfH, halfW, halfH, radius);
        EmitDraw(v, 7);
    }

    private static void WriteRoundRectVertex(Span<float> v, int at,
        float x, float y, float localX, float localY, float halfW, float halfH, float radius)
    {
        v[at] = x; v[at + 1] = y;
        v[at + 2] = localX; v[at + 3] = localY;
        v[at + 4] = halfW; v[at + 5] = halfH;
        v[at + 6] = radius;
    }

    public override void DrawEllipse(in RectInt rect, RGBAColor32 strokeColor, float strokeWidth = 1f)
    {
        // Nothing is converted here. This used to derive a local hole fraction from the SHORTER
        // semi-axis while the Vulkan renderer derived its own from the LONGER, so the same call drew
        // two different rings; the stroke now reaches the shader as the pixel width it is, through
        // DIR.Lib's one rect-to-corners expansion.
        var (c00, c10, c11, c01) = EllipseCorners(rect);
        DrawEllipse(c00, c10, c11, c01, strokeColor, strokeWidth);
    }

    // ---- clip ------------------------------------------------------------------------------------
    // The base owns the region stack and hands down ONE absolute rect, already normalized and already
    // intersected with every enclosing clip (DIR.Lib 7.27). So these are a straight translation to the
    // scissor opcodes with no history and nothing to combine -- which is the whole point of the seam:
    // a backend that got PushClip/PopClip instead had to intersect nested regions itself, and restoring
    // the enclosing one meant re-pushing a rect the inner widget has no business knowing.

    protected override void ApplyClip(in RectInt rect)
        => Surface.Emit(Opcode.SetScissor,
            [rect.UpperLeft.X, rect.UpperLeft.Y, (int)rect.Width, (int)rect.Height]);

    protected override void ClearClip() => Surface.Emit(Opcode.ClearScissor, []);
}
