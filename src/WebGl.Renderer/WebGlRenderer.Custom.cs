using System.Runtime.InteropServices;
using DIR.Lib;
using SharpAstro.Raster;

namespace WebGl.Renderer;

/// <summary>
/// Consumer-pipeline extensibility (1.3): register custom GLSL ES 3.00 pipelines past the fixed
/// four, upload persistent GPU geometry once, and draw it (optionally instanced) inside the
/// normal frame stream — the seam a GPU sky map / particle field / custom effect builds on.
/// General primitives only; domain pipelines (shaders, geometry, UBO layouts) live in consumers.
/// </summary>
public sealed partial class WebGlRenderer
{
    /// <summary>
    /// Registers a custom pipeline and starts compiling it; the returned handle selects it via
    /// <see cref="UsePipeline"/>. Registration is one bridge call and does not wait for the shader
    /// compiler (where the browser has <c>KHR_parallel_shader_compile</c>, the driver links on its own
    /// threads): the first frame that DRAWS with the pipeline waits for whatever is left of the link,
    /// as every registration once did. Register at load time, not per frame, and a consumer that must
    /// not stall draws a stand-in until <see cref="WhenPipelineReadyAsync"/> completes.
    /// </summary>
    public PipelineHandle RegisterPipeline(CustomPipelineDescriptor descriptor)
    {
        var triples = new int[descriptor.Attribs.Length * 3];
        for (var i = 0; i < descriptor.Attribs.Length; i++)
        {
            var a = descriptor.Attribs[i];
            triples[i * 3] = a.Location;
            triples[i * 3 + 1] = a.Floats;
            triples[i * 3 + 2] = a.PerInstance ? 1 : 0;
        }
        var id = _bridge.RegisterPipeline(Surface.SurfaceId,
            descriptor.VertexSource, descriptor.FragmentSource,
            triples, (int)descriptor.Topology, (int)descriptor.Blend, descriptor.UniformBlockName);
        return new PipelineHandle(id);
    }

    /// <summary>
    /// Completes once <paramref name="pipeline"/>'s program has linked, without the main thread ever
    /// waiting for it: the driver is asked once an animation frame. Until then a draw with the pipeline
    /// would wait for the compiler (a 129 ms link was the whole of the frame that first drew TianWen's
    /// orrery bodies), so draw a stand-in while <see cref="Task.IsCompleted"/> is false and redraw when it
    /// completes. Faults with the compile or link log when the program failed. Completes at once where
    /// the browser lacks <c>KHR_parallel_shader_compile</c>. One task per pipeline, however often asked.
    /// </summary>
    public Task WhenPipelineReadyAsync(PipelineHandle pipeline)
    {
        if (!_pipelineReady.TryGetValue(pipeline.Id, out var ready))
        {
            _pipelineReady[pipeline.Id] = ready = _bridge.WhenPipelineReadyAsync(Surface.SurfaceId, pipeline.Id);
        }
        return ready;
    }

    /// <summary>Creates a persistent GPU buffer from float data (STATIC_DRAW). Geometry uploads
    /// once here; frames reference it via <see cref="DrawBuffer"/>/<see cref="DrawInstanced"/>.</summary>
    public GpuBufferHandle CreateBuffer(ReadOnlySpan<float> data)
        => new(_bridge.CreateBuffer(Surface.SurfaceId, MemoryMarshal.AsBytes(data)));

    /// <summary>Replaces a persistent buffer's contents (rare — a geometry rebuild, never per frame).</summary>
    public void UpdateBuffer(GpuBufferHandle buffer, ReadOnlySpan<float> data)
        => _bridge.UpdateBuffer(Surface.SurfaceId, buffer.Id, MemoryMarshal.AsBytes(data));

    /// <summary>Deletes a persistent buffer. The handle must not be drawn afterwards.</summary>
    public void DestroyBuffer(GpuBufferHandle buffer)
        => _bridge.DestroyBuffer(Surface.SurfaceId, buffer.Id);

    /// <summary>
    /// Uploads the pipeline's std140 uniform block (the per-frame view state; e.g. a sky map's
    /// 112-byte view matrix + viewport block). Executes immediately — call before
    /// <see cref="Present"/> and the frame's draws see the new values; the pan/zoom hot path is
    /// exactly this call plus the unchanged command stream.
    /// </summary>
    public void SetUniformBlock(PipelineHandle pipeline, ReadOnlySpan<byte> data)
        => _bridge.SetUniformBlock(Surface.SurfaceId, pipeline.Id, data);

    /// <summary>Selects a custom pipeline for subsequent draw records (the custom analog of the
    /// internal fixed-pipeline switch; also applies its blend state).</summary>
    public void UsePipeline(PipelineHandle pipeline) => EnsurePipelineId(pipeline.Id);

    /// <summary>Sets the active pipeline's <c>uColor</c> uniform (the push-constant color analog
    /// — e.g. a line set's color), when the shader declares it.</summary>
    public void SetPipelineColor(RGBAColor32 color) => EnsureColor(color);

    /// <summary>Draws <paramref name="count"/> vertices from a persistent buffer with the active
    /// custom pipeline's per-vertex layout and topology, starting at <paramref name="first"/>.</summary>
    public void DrawBuffer(GpuBufferHandle buffer, int first, int count)
        => Surface.Emit(Opcode.DrawBuffer, [buffer.Id, first, count]);

    /// <summary>Instanced draw: per-vertex attributes from <paramref name="vertices"/> (divisor 0),
    /// per-instance attributes from <paramref name="instances"/> (divisor 1), both persistent.
    ///
    /// <para><paramref name="firstInstance"/> draws the instance range
    /// <c>[firstInstance, firstInstance + instanceCount)</c>, so ONE persistent buffer can hold
    /// several independently-drawn groups. WebGL2 has no <c>baseInstance</c> parameter (that is a
    /// desktop-GL 4.2 feature), so this is expressed the only way the API allows: by pointing the
    /// per-instance attributes at a byte offset before the draw. The cost is the attribute
    /// re-binding the draw already does, which is why a caller can afford one draw per group.</para>
    ///
    /// <para>The motivating consumer is a spatially-chunked star field, where the buffer is grouped
    /// by sky region so a view can submit only the regions it can see.</para>
    /// </summary>
    public void DrawInstanced(GpuBufferHandle vertices, int vertexCount, GpuBufferHandle instances, int instanceCount, int firstInstance = 0)
        => Surface.Emit(Opcode.DrawInstanced, [vertices.Id, vertexCount, instances.Id, instanceCount, firstInstance]);

    /// <summary>
    /// Fetches an image from <paramref name="url"/> (resolved against the document base) and uploads it
    /// as an RGBA8 texture a custom pipeline can sample through <c>uniform sampler2D uTexture</c>.
    /// </summary>
    /// <remarks>
    /// <para>The browser decodes the image, off the main thread, with no premultiplication and no colour
    /// conversion, so the texels are the file's own bytes. That is the point of the seam: a baked texture
    /// (a sky background, a data map) ships as a PNG the browser decodes natively, instead of as raw bytes
    /// a WebAssembly module has to decompress and hand across.</para>
    /// <para>Linear filtering, no mipmaps. Faults when the request fails or the image cannot be decoded;
    /// a consumer that treats the texture as optional catches that and carries on without it.</para>
    /// </remarks>
    public async Task<TextureHandle> LoadTextureAsync(string url,
        TextureWrap wrapS = TextureWrap.ClampToEdge, TextureWrap wrapT = TextureWrap.ClampToEdge)
        => new(await _bridge.LoadImageTextureAsync(Surface.SurfaceId, url, (int)wrapS, (int)wrapT));

    /// <summary>
    /// Binds a consumer texture to unit 0 for the draw records that follow. Emit it after
    /// <see cref="UsePipeline"/> and before the draw, every frame: text draws bind atlas pages to the
    /// same unit, so a binding does not survive into the next frame's stream.
    /// </summary>
    public void BindTexture(TextureHandle texture) => Surface.Emit(Opcode.BindImageTexture, [texture.Id]);

    /// <summary>Deletes a consumer texture. The handle must not be bound afterwards.</summary>
    public void DestroyTexture(TextureHandle texture) => _bridge.DestroyImageTexture(Surface.SurfaceId, texture.Id);
}
