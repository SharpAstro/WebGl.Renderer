namespace WebGl.Renderer;

/// <summary>
/// Command-stream opcodes. Every record is a fixed <see cref="WebGlContext.SlotsPerRecord"/>
/// int32 slots: slot 0 = the opcode, slots 1..7 = payload (int32 or float32 bits, reinterpreted
/// per opcode). Fixed stride keeps the JS interpreter a flat indexed loop — no length-prefix
/// parsing, no per-record branching on size. Float payloads are stored via BitConverter
/// SingleToInt32Bits and recovered JS-side through a Float32Array view over the same buffer.
/// </summary>
public enum Opcode
{
    /// <summary>w, h (i32). Resizes the drawing buffer; JS recomputes and caches the ortho
    /// projection (with the GL Y-flip — .NET never sees NDC).</summary>
    SetViewport = 1,

    /// <summary>r, g, b, a (f32, 0..1). gl.clearColor + gl.clear(COLOR_BUFFER_BIT).</summary>
    Clear = 2,

    /// <summary>pipelineId (i32, a <see cref="PipelineId"/>). Looks up {program, blend state,
    /// vertex layout} in the JS pipeline table; gl.useProgram + blendFuncSeparate.</summary>
    UseProgram = 3,

    /// <summary>r, g, b, a (f32, 0..1). uniform4f(uColor) — the push-constant color analog.</summary>
    SetColor = 4,

    /// <summary>value (f32). uniform1f(uExtra) — ellipse strokeWidth (px) | halfWidth | sdfEdge |
    /// isColored, depending on the active pipeline.</summary>
    SetExtra = 5,

    /// <summary>pageId (i32). Binds the atlas page texture to unit 0 for subsequent draws.</summary>
    BindTexture = 6,

    /// <summary>pageId, dim (i32). Allocates a pageId-slotted WebGLTexture (RGBA8, dim²,
    /// LINEAR, CLAMP_TO_EDGE, no mips) — the ISdfAtlasBackend.OnPageCreated analog.</summary>
    CreatePage = 7,

    /// <summary>pageId (i32). gl.deleteTexture + removes the slot (indices above shift down,
    /// mirroring the atlas core's descending RemoveAt teardown).</summary>
    DestroyPage = 8,

    /// <summary>pageId, x, y, w, h, transferOffset, transferLength (i32). texSubImage2D from a
    /// view over the transfer buffer at [transferOffset, transferOffset+transferLength).</summary>
    UploadTexSubImage = 9,

    /// <summary>x, y, w, h (i32). gl.enable(SCISSOR_TEST) + gl.scissor. Y is given in top-left
    /// screen space; JS converts to GL's bottom-left origin using the cached viewport height.</summary>
    SetScissor = 10,

    /// <summary>gl.disable(SCISSOR_TEST).</summary>
    ClearScissor = 11,

    /// <summary>firstFloat, vertexCount (i32). firstFloat indexes the vertex stream in FLOATS
    /// (byte offset = firstFloat*4) — a raw float offset stays exact when pipelines with
    /// different strides (2f/4f/6f) interleave in one buffer, where a vertex-index encoding
    /// would need stride-divisibility invariants. JS sets the bound pipeline's attribute
    /// pointers at that byte offset and drawArrays(TRIANGLES, 0, vertexCount).</summary>
    Draw = 12,

    /// <summary>bufferId, firstVertex, vertexCount (i32). Draws from a PERSISTENT GPU buffer
    /// (<see cref="WebGlRenderer.CreateBuffer"/>) with the active custom pipeline's per-vertex
    /// layout and topology — attribute pointers at offset 0, firstVertex passed to drawArrays.
    /// The per-frame dynamic vertex stream is untouched (geometry uploads once, not per frame).</summary>
    DrawBuffer = 13,

    /// <summary>vertexBufferId, vertexCount, instanceBufferId, instanceCount (i32).
    /// gl.drawArraysInstanced with the active custom pipeline's split layout: per-vertex
    /// attributes from the first persistent buffer (divisor 0), per-instance attributes from
    /// the second (divisor 1). Both buffers persistent — a pan/zoom re-uploads only the UBO.</summary>
    DrawInstanced = 14,

    /// <summary>m11, m12, m21, m22, m31, m32 (f32) — the content→device affine from
    /// <see cref="DIR.Lib.Renderer{TSurface}.ContentTransform"/>, in the row-vector convention
    /// <c>System.Numerics.Matrix3x2</c> uses. JS stores it on the surface and folds it in FRONT of the
    /// screen→NDC projection, so the whole frame — text included — rotates and scales as one.
    /// <para>Stored JS-side rather than applied once, because the projection is rebuilt whenever the
    /// viewport changes; and the transform is sent as the affine rather than as a finished matrix
    /// because JS owns the projection (it builds one at surface creation, before .NET has sent
    /// anything) and with it the GL NDC Y-flip.</para>
    /// <para>Emitted only when the value CHANGES, so a consumer that never sets a transform produces
    /// the same byte stream it did before this opcode existed.</para></summary>
    SetContentTransform = 15,

    /// <summary>textureId (i32). Binds a CONSUMER texture (<see cref="WebGlRenderer.LoadTextureAsync"/>)
    /// to unit 0, which every program's <c>uTexture</c> sampler reads. Distinct from
    /// <see cref="BindTexture"/>, whose ids index the atlas page table: the two tables are kept apart
    /// because a page destroy renumbers its table and a consumer handle must stay stable.</summary>
    BindImageTexture = 16,

    /// <summary>pageId, dim (i32). Allocates a pageId-slotted RGBA8 WebGLTexture in the COLOUR-GLYPH
    /// page table (<see cref="WebGlColorGlyphAtlas"/>) — a separate table from the SDF atlas's
    /// (<see cref="CreatePage"/>), so the two never contend for the same id space.</summary>
    CreateColorPage = 17,

    /// <summary>pageId (i32). gl.deleteTexture on a colour-glyph page + removes the slot (same
    /// descending-index contract as <see cref="DestroyPage"/>).</summary>
    DestroyColorPage = 18,

    /// <summary>pageId, x, y, w, h, transferOffset, transferLength (i32). texSubImage2D into a
    /// colour-glyph page from a view over the transfer buffer — the <see cref="UploadTexSubImage"/>
    /// analog for <see cref="WebGlColorGlyphAtlas"/>.</summary>
    UploadColorTexSubImage = 19,

    /// <summary>pageId (i32). Binds a colour-glyph atlas page to unit 0 for subsequent draws — the
    /// <see cref="BindTexture"/> analog for the colour-glyph page table.</summary>
    BindColorTexture = 20,
}

/// <summary>
/// Pipeline identities, mirroring VkPipelineSet's pipeline objects. A JS-side table maps each id
/// to {compiled program, blend state, vertex stride/layout}. Ids are wire protocol — keep stable.
/// </summary>
public enum PipelineId
{
    /// <summary>Solid fill, pos(2f), standard over-blend.</summary>
    Flat = 0,
    /// <summary>Anti-aliased disc/ring by pixel distance, pos+local(4f); uExtra = strokeWidth in px, 0 fills.</summary>
    Ellipse = 1,
    /// <summary>GPU line-segment expansion, P0+P1+params(6f); uExtra = halfWidth.</summary>
    Stroke = 2,
    /// <summary>MTSDF text, pos+uv(4f); uExtra = sdfEdge (analytic AA half-band).</summary>
    Sdf = 3,
    /// <summary>Rounded-box fill, pos+localPx+halfPx+radiusPx(7f); no uExtra -- a rounded box needs
    /// three parameters, so they ride on the vertex attributes instead.</summary>
    RoundRect = 4,
    /// <summary>Colour glyph (COLR/CBDT emoji), pos+uv(4f); samples the colour-glyph atlas page
    /// bound via <see cref="Opcode.BindColorTexture"/>; uExtra = isColored, always 1 here. Own RGB,
    /// alpha modulated by <c>uColor.a</c> — the rule that lets a faded label fade its emoji too.</summary>
    ColorGlyph = 5,
}
