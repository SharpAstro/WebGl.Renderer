# SharpAstro.WebGl

The package of the WebGl.Renderer repo (namespace `WebGl.Renderer`).

WebGL2 rendering backend for [DIR.Lib](https://github.com/SharpAstro/DIR.Lib)'s
`Renderer<TSurface>`, hosted in Blazor WebAssembly. The browser sibling of
[SdlVulkan.Renderer](https://github.com/SharpAstro/SdlVulkan.Renderer) — same drawing
contract, same MTSDF text pipeline, same shared `SdfFontAtlas` core.

## Architecture

- **Command-buffer interop, not chatty GL calls.** Every `Renderer` method synchronously appends
  fixed-stride opcode records + raw vertex floats to in-memory streams (`WebGlContext`); one
  `Present()` hands both to the JS shim (`wwwroot/webgl-renderer.js`) in a single `[JSImport]`
  call, and the shim replays them as `gl.*` calls. Atlas texture traffic rides a separate
  `SyncAtlas` call that fires only when glyph pages actually changed.
- **Text is our own rasterizer, end to end.** Glyphs come from SharpAstro.Fonts's managed
  `ManagedFontRasterizer` as MTSDF bitmaps, packed by the shared `SdfFontAtlas` core
  (`framesInFlight: 1`, `synchronousRasterize: true` for single-threaded WASM), uploaded via
  `texSubImage2D`, and drawn with the same `median()` + analytic-`sdfEdge` fragment shader as
  the desktop Vulkan renderer. No CSS fonts, no canvas text APIs.
- **The GL/Vulkan NDC Y-flip lives in the JS-side projection matrix** — shader bodies are
  byte-identical ports of VkPipelineSet's GLSL.
- **Custom pipelines** (`RegisterPipeline`) bring their own GLSL ES 3.00, persistent buffers, a std140
  uniform block and, since 1.33, images: `LoadTextureAsync` has the browser decode a URL into a texture
  that `BindTexture` puts on unit 0 for the pipeline's `uTexture` sampler.
- Pre-bake a `.sdfg` glyph cache at build time (see `SdfGlyphDiskCache`), fetch it into the WASM
  in-memory FS, and startup performs zero rasterization.

## Usage (Blazor WASM)

```
dotnet add package SharpAstro.WebGl
```

Up to 1.41 the package was published as `WebGl.Renderer`, now deprecated in favour of this id
(SharpAstro/.github#20). The assembly and the `WebGl.Renderer` namespace keep their names.

```csharp
var renderer = await WebGlRenderer.CreateAsync("my-canvas", 760, 840);
renderer.Clear(background);
/* Renderer<WebGlContext> draw calls — FillRectangle, DrawText, ... */
renderer.Present();
```

The JS shim ships as a static web asset (`_content/SharpAstro.WebGl/webgl-renderer.js`, `_content/WebGl.Renderer/` before 2.1) — no
consumer wiring beyond the NuGet reference.

The browser `KeyboardEvent.Key` to `InputKey` map ships with the package as `WebInputMapping`, the
analogue of SdlVulkan.Renderer's `SdlInputMapping` (it also maps the modifiers to `InputModifier`).
`WebGlCanvas` applies it for you: `OnInputKey` delivers a `CanvasKeyEventArgs` (`InputKey`,
`InputModifier` and the raw event) for every keydown that maps to something, beside the raw
`OnKeyDown`.

## Text that was not drawn before

Making the picture of a new character takes a while in a browser, and a page of new Chinese text needs many. Set
`RequestFrame` and a frame makes only those that fit in `GlyphTimePerFrame`, leaving the others' places empty; it calls
`RequestFrame` at the end of `Present` until the text is complete. The host draws again at the next animation frame, not
inside the call:

```csharp
renderer.RequestFrame = () => js.InvokeVoidAsync("requestDraw", self);
```

```js
window.requestDraw = page => requestAnimationFrame(() => page.invokeMethodAsync("Draw"));
```

Here `self` is a `DotNetObjectReference` to the component whose `[JSInvokable] Draw` calls `Clear`, the draw calls and
`Present`. Leave `RequestFrame` null (the default), or set it to null for one frame, to get every picture at once, as a
capture of a single frame needs.

Left alone, `GlyphTimePerFrame` is 4 ms, or what the last frame took without its pictures when that is longer, and never
more than 100 ms. A page that takes 60 ms to repaint therefore spends about that on pictures too, so that the text does
not cost one repaint for each character. The first two frames of a new text have 4 ms, since only a frame that follows
one with characters waiting is measured. Set the property to have the same time in every frame.

A picture already in the atlas, however it got there (a call on `Atlas`, a pre-baked `.sdfg`, `PrimeFonts`), is drawn
at once. Those of a `.sdfg` count from the frame after its first use, or at once after `PrimeFonts` (up to 96 glyphs are
inserted per frame, and `PrimeFonts` runs at most 8 such rounds).

## A browser that runs WebAssembly slowly

Edge switches its WebAssembly compiler off while "Enhance your security on the web" applies to a site, and .NET then runs
ten to thirty times slower. `BrowserSpeedCheck` tells the visitor, judging by work the app does anyway:

```csharp
await using var check = new BrowserSpeedCheck(js, "my-app.slowBrowserNotice");
var reading = await check.JudgeAsync(elapsed, expectedReferenceSorts: 3000); // measured once on the published build
await check.ShowNoticeAsync("The catalog took 20 s to load", reading);       // nothing unless slow, and in Edge
```

Only judge a build published with `RunAOTCompilation`. For a browser with no WebAssembly at all, where .NET cannot start,
load the module from index.html:

```html
<script type="module" src="_content/SharpAstro.WebGl/slow-browser-notice.js"></script>
```

## Tests

`src/WebGl.Renderer.Tests` runs headless on desktop .NET: command-stream encoding goldens,
shader-source sanity, and real-font text encoding over a fake JS bridge. Real-browser
compile/visual coverage happens in the consuming app (see the chess project's Chess.Web).
