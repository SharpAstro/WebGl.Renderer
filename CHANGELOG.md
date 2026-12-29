# Changelog

Release notes for WebGl.Renderer, one entry per `Major.Minor`, newest first.

The version NUMBER is not here: it lives in `src/Directory.Build.props` (`VersionMajorMinor`), and the
build job reads that property back rather than restating it, so a package can never declare a version
this file disagrees with. Bump it there and add the entry here, in the same commit.

## 3.5

**While `RequestFrame` is set, a frame spends as long on new pictures as the page needs for the rest of its frame**
(WebGl.Renderer #37). No API added or removed, but `GlyphTimePerFrame` has a new default. A page that takes long to
repaint paid one whole repaint for each new Chinese character, so the text was long in coming. Several pictures now share
one repaint.

- Left alone, `GlyphTimePerFrame` is 4 ms, or what the last frame took from `Clear` to the end of `Present` without its
  pictures when that is longer, and never more than 100 ms. A frame then takes at most about twice what the page needs
  anyway, plus the picture begun last. Only a frame that follows one with characters waiting is measured, so the first
  two frames of a new text keep 4 ms.
- A host that wants the old behaviour sets `GlyphTimePerFrame` to 4 ms. A set value is kept exactly.
- It takes SharpAstro.Fonts 3.10, where a distance field picture costs about half as much (Fonts.Lib #65). The package
  asks for it, so a consumer that pins SharpAstro.Fonts lower moves its pin.

## 3.4

**A glyph that is already in the atlas is drawn at once while `RequestFrame` is set, however it got there**
(WebGl.Renderer #35). No API added or removed. It takes SharpAstro.DIR 14.16, whose `HasGlyph` and `HasGlyphByGid` say
whether a picture is there, so a consumer that pins SharpAstro.DIR lower moves its pin, as 3.1 was a minor for its
dependencies.

- A picture from a pre-baked `.sdfg`, `PrimeFonts` or a call on `Atlas` no longer waits for a later frame once new
  characters have used up this one's time.
- Those of a `.sdfg` count from the frame after its first use, or at once after `PrimeFonts` (up to 96 glyphs are
  inserted per frame, and `PrimeFonts` runs at most 8 such rounds).

## 3.3

**New characters can fill in over several frames, so text that was not drawn before no longer has to hold the page**
(WebGl.Renderer #33). Additive. It takes SharpAstro.DIR 14.15, whose `MeasureGlyph` lays text out from the outlines
without making a picture.

- A host that wires nothing looks as before: one frame has every character, and holds the page as long as making their
  pictures takes.
- A host that wants short frames sets `RequestFrame`, which schedules a draw for the next animation frame. A frame then
  makes pictures for `GlyphTimePerFrame` (at least one), leaves the other characters' places empty, and calls
  `RequestFrame` at the end of `Present` until the text is complete. `GlyphsWaiting` says so to a host that draws until
  all is there. Nothing moves as the characters arrive. tianwen needs to set it for tianwen #3018.
- An emoji is still made at once, since its size is known only from its picture.
- A character too large for a page of the atlas is never waited for, and a text that needs more pages than the atlas has
  stops asking.

## 3.2

**A notice for a browser that runs WebAssembly slowly, or not at all.** Additive. Edge switches its WebAssembly compiler
off while "Enhance your security on the web" applies to a site, .NET then runs ten to thirty times slower, and no page can
switch it back on. tianwen's site has told its visitors so since 2026-12-01 (tianwen #2607); this is that notice, for any
consumer.

- `BrowserSpeedCheck.JudgeAsync(work, expectedReferenceSorts)` sets work the host did anyway against this computer's own
  speed, which is one sort of 4096 numbers, under a millisecond on a desktop and as fast with the compiler off as on. It
  returns a `BrowserSpeedReading`, whose `IsSlow` starts at three times the expected duration. The host measures
  `expectedReferenceSorts` once on its published build. Judge only a build compiled ahead of time: an interpreted one is
  slow in every browser.
- `BrowserSpeedCheck.ShowNoticeAsync(what, reading)` shows a slow reading, in Edge only, with the setting to change. A
  dismissal is remembered under the host's own localStorage key.
- `_content/SharpAstro.WebGl/slow-browser-notice.js`, loaded from index.html with `<script type="module">`, says that the
  site cannot run where there is no WebAssembly, which .NET cannot do. It also sets `data-no-webassembly` on the root
  element, for the host to hide its loading text.
- The notice brings its own style at zero specificity, so any rule of the host's wins. The variables
  `--slow-browser-notice-background`, `-text`, `-border` and `-dim` recolour it.

**What is white in a colour glyph stays white, and its edge has no dark rim.** (A fix, in the releases of 3.2 after 3.2.931, with
SdlVulkan.Renderer's of 9.4, whose `tex.frag` this shader transcribes: SharpAstro/SdlVulkan.Renderer#251.) The shader guessed from each
texel whether a glyph has colours of its own, white being an outline's, so the white in an emoji was drawn in the text's ink: dark on a
light page. The kind is now told to it on `uExtra`, always 1 here, since the atlas holds colour glyphs alone. The atlas is premultiplied
too: where an emoji lies between two pixels, its edge took black from the empty texels beside it.

## 3.1

**Dependencies only: SharpAstro.DIR 14.6 and the SharpAstro codec packages at 4.7** (were 14.0 and 4.1). This repo pins
the codec packages transitively, so building it against a DIR.Lib checkout at 14.5 or later, which needs 4.7, failed to
restore with NU1109 (package downgrade), and so did a consumer that builds both from source, as chess does.

What the crossed DIR.Lib releases bring here: SharpAstro.Fonts 3.2, whose glyph bitmaps are drawn by SharpAstro.Raster's
`PolygonRasterizer` (14.5), and a bold or mono run that finds a symbol its own face lacks in another face (14.4). DIR.Lib
14.2's line and ellipse change does not reach this renderer, which overrides `DrawLine`, `DrawEllipse` and `FillEllipse`.

Not included: `Renderer.ColorGlyphTint` (DIR.Lib 14.1). Setting it has no effect here; colour glyphs keep their own colours.

## 3.0

**Built on SharpAstro.DIR 14.0 (Codecs 4.x, Fonts.Lib 3.0; 13.0 moved its raster types and the glyph rasterizer
out).** `RGBAColor32`, `ContentTransform`, `Rotation90` and `RgbaImage` are now in namespace `SharpAstro.Raster`
(package SharpAstro.Raster 4.1); `ManagedFontRasterizer` is in `SharpAstro.Fonts.Rendering`, `DIR.Lib.GlyphBitmap`
became `SharpAstro.Fonts.Rendering.RgbaGlyphBitmap`, and `GlyphMapHint` is in `SharpAstro.Fonts.Tables.Cmap`
(package SharpAstro.Fonts 3.0). Nothing forwards. `Renderer<T>`, `RectInt`, `InputKey` and the `SdfFontAtlas` core
stay in DIR.Lib. Both packages arrive transitively through SharpAstro.DIR.

This is a major release because the public signatures name the moved types (`WebGlRenderer.Create`'s
`ManagedFontRasterizer` parameter, the `ContentTransform` override, every `RGBAColor32` parameter), and a 2.x WebGl
does not load beside DIR.Lib 13 or 14. A consumer adds `using SharpAstro.Raster;` /
`using SharpAstro.Fonts.Rendering;` where it names those types and renames `GlyphBitmap` to `RgbaGlyphBitmap`. It takes
3.0 together with SharpAstro.DIR 14.0 and every SharpAstro codec package at 4.x (a 3.x SharpAstro.Raster beside
SharpAstro.Codecs.Abstractions 4.x declares `RGBAColor32` twice, CS0433), and with the releases built on it,
SharpAstro.Console 7.0 and SharpAstro.SdlVulkan 9.0. No renderer behaviour change: the encoded commands and pixels
are the same as on DIR.Lib 12.

## 2.1

**The JS modules are served at `_content/SharpAstro.WebGl/`**, following the package id, instead of
`_content/WebGl.Renderer/`, where 2.0 pinned them. The Razor SDK serves a library's wwwroot at
`_content/$(PackageId)/`, so the pin was the odd one out; it is gone, and `StaticAssets.BasePath` is the one place the
library names the path for its three imports (`WebGlRenderer`, `WebGlCanvas`, `CanvasTextOverlay`), with the
version query they share. `StaticAssetsTests` holds it to the package id. A consumer changes nothing: the library
imports its own modules, and no consumer page loads them by path. A page that preloads one moves its URL.

## 2.0

**The package moves under the `SharpAstro.` prefix** (SharpAstro/.github#20), on DIR.Lib's own move: `WebGl.Renderer`
is now `SharpAstro.WebGl`, and the dependency `DIR.Lib` 11.81 is now `SharpAstro.DIR` 12.0 (DIR.Lib 11.140 under its
new id). Only the package ids change: the assembly, the csproj, the namespace and the renderer code are 1.41's,
and the static web assets stay at `_content/WebGl.Renderer/` (`StaticWebAssetBasePath` is now stated, since the SDK
derives it from the package id). A consumer moves its `WebGl.Renderer` and `DIR.Lib` references in one commit; a
graph holding an old id beside a package that depends on the new one restores the same assembly twice (CS0433),
which is why this is a major release. `WebGl.Renderer` is deprecated on nuget.org.

One behaviour change comes with the newer DIR.Lib: the browser's Menu key (`ContextMenu`) now maps to `InputKey.Menu`,
which DIR.Lib added in 11.114 and SDL already produces. `EveryKeySdlProducesIsReachableFromTheBrowser` caught it
missing as soon as the build took a DIR.Lib that has the key.

## 1.41

**Built against DIR.Lib 11.81 (was 11.79).** No renderer code change; a lockstep release with Console.Lib and
SdlVulkan.Renderer. Both crossed minors are additive:

- **11.81: F1 on a menu shows its keys.** `MenuModel.ShowingHelp` turns the card into a list of the keys that menu
  answers to (`HelpLines`: arrows, Enter, the row digits, Tab only when there is a Back or close control, then the
  host's own `HostHelp`). F1 or Esc closes it; every other key is swallowed while it is open. `MenuLayout` declares F1
  on the column and Esc on the title, so a host routing through `InputRouter` gets it with no change. A host that takes
  Esc or Backspace before the router should skip that while `ShowingHelp` is true, or Esc goes back instead of closing
  the list.
- 11.80: SVG icons and images with clips, masks, markers, images, patterns and text.

## 1.40

**Built against DIR.Lib 11.79 (was 11.62).** No renderer code change; a lockstep release with Console.Lib and
SdlVulkan.Renderer. Every crossed minor is additive in API (DIR.Lib's newest breaking release is 11.25), but two change
what is drawn:

- **BEHAVIOUR CHANGE (DIR.Lib 11.66):** a stack declared `WithScroll` whose controller draws a bar now measures its cross
  extent with the bar column added, always, so an Auto-width scrolled list can come out up to 6 design units wider.
- **Visible change (DIR.Lib 11.72):** a node pairing `Background` with a border rounded on all four sides fills inside the
  rounded outline, so its square corners show what is beneath.
- **11.79: a menu panel's Back and close controls are reachable by keyboard** (Tab / Shift+Tab; arrows stay on the rows;
  Enter runs the focused control). 11.69 and 11.74: the overlay menu panel and its Back / close controls. 11.70: the
  inspector core in Release, off unless opted in. 11.78: SVG icons.

## 1.39

**Built against DIR.Lib 11.62 (was 10.4).** Chess pins DIR.Lib 11.x, so NuGet has been loading this package, compiled
against 10.4, on an 11.x DIR.Lib, across a MAJOR version whose 11.0 removed and changed API: any member that went
would only surface at run time, in the browser, as a `MissingMethodException`. Rebuilt against the current DIR.Lib
with no source change: it compiles with no errors or obsolete-API warnings, and the 144 tests pass. No API change.

## 1.38

**The browser key map ships with the renderer, level with the SDL one.** Every browser app on
WebGl.Renderer kept its own copy of the `KeyboardEvent.Key` to DIR.Lib `InputKey` table; SDL apps get
theirs from `SdlInputMapping`. Now the browser has the same.

- **`WebInputMapping`** maps a Blazor `KeyboardEventArgs` (Key, Code, Shift/Ctrl/Alt) to `InputKey` and
  `InputModifier`, producing the same `InputKey` values as `SdlInputMapping` (`ToInputKey`,
  `ToInputModifier`, `ToInput`).
- **`=` and the `Code` fallback**: `=` maps to `Plus` like `+`, and where `Key` does not name the key
  (a shifted or layout-changed character such as `!` on Digit1) the physical `Code` decides, so the key
  lands where SDL lands.
- **Keypad choice**: NumpadAdd, NumpadSubtract, NumpadDecimal, NumpadDivide and NumpadEnter map by
  `Code` (Plus, Minus, Period, Slash, Enter). Keypad digits are deliberately not mapped by `Code`
  (NumLock-off Numpad5 is `Clear` and must not become D5), and NumpadMultiply has no `InputKey`, so it
  is `None`.
- **`WebGlCanvas.OnInputKey`** delivers a `CanvasKeyEventArgs` (`InputKey`, `InputModifier`, raw
  `KeyboardEventArgs`) for each keydown that maps to something other than `InputKey.None`. `OnKeyDown`
  still fires raw for every key, first.

Follow-ups, not part of this release: tianwen's Planner drops its own `MapKey` in favour of
`OnInputKey`; the DIR.Lib README line about who owns the browser key map is updated.

## 1.37

**Registering a pipeline no longer waits for the shader compiler.** `link()` compiled, linked and then
asked `COMPILE_STATUS` and `LINK_STATUS` straight away, and asking is what makes the main thread wait for
the driver: in TianWen's web orrery one `getProgramParameter` held the first frame that drew a planet for
129 ms (Adreno X1-85 through ANGLE D3D11, measured by `FrameHitchProbe` against the deployed showcase).
Where the browser offers `KHR_parallel_shader_compile` the driver now links on its own threads.

- **`WebGlRenderer.WhenPipelineReadyAsync(PipelineHandle)`** completes once the program has linked,
  asking `COMPLETION_STATUS_KHR` once an animation frame and never waiting; it faults with the compile or
  link log. A consumer that must not stall draws a stand-in until it completes and redraws then. One task
  per pipeline. It completes at once where the browser lacks the extension.
- **A pipeline used before it has linked waits, as every use did before**, so a consumer that never asks
  draws exactly what it drew. The uniforms are read on that first use, not at registration.
- **A failed compile or link now throws on the pipeline's first use** (or faults its ready task), with
  the same message and log as before, rather than from `RegisterPipeline`. The fixed table compiles the
  same way, so its four programs link in parallel at startup.

## 1.36

**Ellipses at any affine placement, anti-aliased, with a pixel-width stroke.** DIR.Lib 10.4
declares the shape on `Renderer<TSurface>` and states the rule every backend implements: with
`r = |local|`, the signed pixel distance to the boundary is `d = (r - 1) / |grad r|`, a fill covers
`clamp(0.5 - d, 0, 1)`, a stroke of width `w` covers `clamp(0.5 + w/2 - |d|, 0, 1)`, and the
footprint is the corners grown by `w/2 + 1` px along each axis. The Ellipse pipeline's fragment
shader is that rule with the gradient read off `dFdx`/`dFdy` of the interpolated radius (core in
GLSL ES 3.00), so a local distance becomes pixels for any rotation, scale or shear.

- **The affine `FillEllipse` and `DrawEllipse` are overridden** as one padded quad each, in place
  of the base's coverage default, which on this backend would have been one command-buffer draw
  per span crossing into JS.
- **The rect ring converts nothing any more.** `DrawEllipse(rect, ..)` used to derive a local hole
  fraction from the SHORTER semi-axis while the Vulkan renderer derived its own from the LONGER, so
  the same call drew two different rings on the two backends; both rect overloads now expand
  through DIR.Lib's one `Renderer.EllipseCorners` and `uExtra` carries the stroke as the pixel
  width it is.
- **The edge is anti-aliased**, where the unit-disc discard it replaces read 0 or 255 and nothing
  between.

**Requires DIR.Lib 10.4**, the release that declares the shape and states the rule. The pin moves
with it. The wire protocol is unchanged: same pipeline id, same `pos + local` vertex, same
`SetExtra` slot, now a pixel width rather than a fraction.

## 1.35

**Rebuilt against DIR.Lib 10.2**, which is additive: popover triggers and groups, presses declared on a
tab item, and layout scroll containers. Nothing here changed to take it and all 60 tests pass as they
were; the minor keeps the chain in step, so a consumer taking 1.35 gets the DIR.Lib this was built and
tested against.

## 1.34

**Colour glyphs (COLR/CBDT emoji).** `DrawText`/`MeasureText` now route a colour glyph -- Noto
COLRv1's emoji included -- to a new RGBA bitmap atlas (`WebGlColorGlyphAtlas`) and a new
`PipelineId.ColorGlyph` pipeline, instead of rendering it as a single-colour MTSDF silhouette.
Routing is decided from the rasterizer's own `IsColored` result, never a Unicode-range heuristic:
a monochrome outline glyph that happens to sit inside a Unicode "emoji" block (a chess piece in a
symbol font, U+2654-265F) stays on the existing MTSDF `Sdf` pipeline exactly as before.

The fragment shader is `SdlVulkan.Renderer`'s `tex.frag` transcribed byte-for-byte: a colour glyph
keeps its own RGB, and its alpha is multiplied by the draw colour's alpha, so a label fading out
fades its trailing emoji with it.

Four new wire-protocol opcodes (`CreateColorPage` / `DestroyColorPage` / `UploadColorTexSubImage` /
`BindColorTexture`, 17-20) give the colour-glyph atlas its own page table, kept apart from the SDF
atlas's for the same reason consumer textures got their own table in 1.33: a page id must stay
stable across the two atlases' independent page lifecycles. Packing is a simple fixed-size shelf
packer (documented as a v1 simplification, matching `WebGlSdfAtlasBackend`'s own full-width-scanline
upload shortcut); a glyph's colouredness and its packed pixels are each cached once per (font,
glyph, size), so a repeated draw costs nothing beyond the first frame.

Additive: nothing that existed changes, and a consumer that never draws a colour glyph emits the
same byte stream as before (the new pipeline's `UseProgram`/`SetColor` records are only emitted
when at least one colour glyph was actually drawn).

## 1.33

**A custom pipeline can sample an image.** `LoadTextureAsync(url, wrapS, wrapT)` fetches an image and
uploads it as an RGBA8 texture, `BindTexture(handle)` puts it on unit 0 for the draws that follow (the
unit every program's `uTexture` already reads), and `DestroyTexture` deletes it. Additive: nothing that
existed changes, and a consumer that never loads a texture emits the same byte stream as before.

Until now the only textures were the SDF atlas pages, so a consumer with a baked texture had no way to
draw it: TianWen's browser sky map could not show the Milky Way background its desktop sibling draws.

Three decisions worth knowing:

- **The browser decodes, with `premultiplyAlpha` and `colorSpaceConversion` both `"none"`.** The image
  goes through `createImageBitmap`, off the main thread, and the texels are the file's own bytes. A
  consumer ships a PNG and the browser's decoder does the work, instead of a WebAssembly module
  decompressing raw bytes and handing megabytes across the interop boundary.
- **Consumer textures have their own table and their own bind opcode (`BindImageTexture`, 16).** An atlas
  page destroy splices the page table, which renumbers it; a consumer handle held across that would point
  at a different texture. Here a destroy nulls the slot, as for buffers.
- **Bind every frame.** Text draws bind atlas pages to the same unit, so a binding does not survive into
  the next frame's stream.

Also new: `OpcodeWireProtocolTests` reads the shipped `webgl-renderer.js` and holds its `OP` table to the
`Opcode` enum, names and numbers both ways. Nothing held them together before.

## 1.32

**Rebuilt against DIR.Lib 10.0**, which cut seven things the 9.x line had kept alive for consumers that
had stopped using them. **Not one of them reaches this library**: no source file changed, and the Debug
build -- the one that would report a cut inside a `#if DEBUG` block, as it did for SdlVulkan.Renderer's
inspector -- is clean too.

That is the useful thing to record. The DOM surface takes its behaviour from the shared engine, so a
release that REMOVES a pixel-host seam (`IPixelWidget.HitTestAndDispatch`, `IKeyboardClaimant`,
`PixelWidgetBase.RenderDropdownMenu`) touches nothing here by construction, and the declared dependency
range is the whole of the change.

A minor, as every rebuild across a DIR.Lib major has been here: 9.0 was breaking and this library went
1.x to 1.x through it.

## 1.31

**Rebuilt against DIR.Lib 9.4.** One minor this time, not three: `Layout.Node.Wrap` gained
`FirstLineReserve` (the FIRST line stops short, so a run flows under a floated corner rather than
beside it on every line the way a `Dock` would), `LeadingGap` on a child (group separation that is
suppressed when the child begins a line) and `MaxLines` (the tail is DROPPED past the cap rather than
clipped, because a clipped child still registers its region and keeps taking the clicks aimed at what
covers it). All three are engine-level, so the DOM surface gets them for free.

A currency rebuild: nothing here calls them yet.

## 1.30

**Rebuilt against DIR.Lib 9.3**, from 9.0 -- so this one crosses three minors, not one. It picks up 9.1's
pointer rule, 9.2's `InputRouter` / `Popover` / `Content.Slider` wave and 9.3's `Layout.Builder.Dropdown`,
none of which this renderer calls yet; what it gains today is being on the same engine as the rest of the
chain.

Sitting on 9.0 was the risk, not the move off it. 9.1 added an optional parameter to a record's primary
constructor, which is source-compatible and a BINARY break: a consumer left on the old build throws
`MissingMethodException` against the published package while compiling perfectly against a sibling
checkout. `UseLocalDirLib` means a dev box never exercises the difference, so the gap can widen for three
minors without anything failing locally -- which is what happened here.

## 1.29

Rebuilt against **DIR.Lib 9.0** (from 8.19). Its break is in the pre-layout scale's currency, and this
backend calls none of the affected APIs — it is repinned so a consumer holding several backends cannot
end up unifying two DIR.Lib majors by luck.

**`ContentTransform` is now applied, not just stored** — phase 1b of chess's content-transform plan,
and the last backend that ignored it. A host can rotate the whole frame in 90° steps, scale it
uniformly and translate it, and text turns with everything else because glyph quads go through the
same projection.

The transform crosses the bridge as its six affine coefficients (new opcode `SetContentTransform`),
not as a finished matrix, and the compose happens in `webgl-renderer.js`. That split is deliberate:
the projection is JS-side because that is where the GL NDC Y-flip lives, and because JS builds a
projection at surface creation, before .NET has sent a single command — so whatever composes the two
has to be able to rebuild on its own. It does: the surface stores the transform and re-folds it every
time the projection is rebuilt, so a resize does not need .NET to re-send anything.

**Nothing changes for a consumer that never sets one.** The command is emitted only when the value
changes, and the identity reproduces the previous projection exactly, so an existing host's command
stream is byte-identical to what it was.

Verification is split the same way the code is. Nine tests cover the wire contract and the emission
policy (which six numbers, in which order, and on which frames). The compose itself is JS, which this
repo's CI does not run, so it was checked by executing the shipped function against an independent
transform-then-project reference over 16,000 points across all four rotations, five scales and random
viewports — agreement to 1.7e-5, which is float32 storage rounding.

*Later in 1.29:* republished so the **DIR.Lib floor this package declares** moves onto the 9.0 build
that takes `SharpAstro.Fonts` 1.12.901, and with it `SharpAstro.Png` 3.14. Nothing here changed: the
pin is `9.0.*` and floats onto it by itself. The publish is the whole of it. A package declares the
floor its own pack resolved, and NuGet hands a consumer exactly that floor for a transitive
dependency, never the newest — so anyone reaching Png only through this backend was restoring a
decoder six published families behind the Codecs repo, and would have kept restoring it however often
Fonts.Lib or DIR.Lib republished.

## 1.28

Rebuilt against **DIR.Lib 8.19**, from 8.13, so this backend is compiled and tested against the
version a consumer will actually load rather than relying on NuGet unifying it upward.

Nothing here needed code. The six minors crossed are additive or fixes — the icon family grew
(`Search`, `Pan`, `IBeam`), `FloatingPalette` arrived and was finished, a text selection's fill moved
under its glyphs, and SharpAstro.Fonts 1.12 capped TrueType hinting recursion so a self-calling font
program can no longer exhaust the stack. The one flagged behaviour change in the range, 8.13's move
of the text baseline onto the face, was already this backend's own 1.27 work.

## 1.27

Follows DIR.Lib 8.13, whose `DrawText` now seats the baseline on the FACE's metrics instead of on the
run's own ink, and takes the same fix here.

Centring the measured bounds made the baseline a function of the text: "a" landed at one height, "b"
lower because its ascender inflated the box, "g" higher because its descender did. A single label never
looks wrong; a ROW of independently centred labels cannot agree, which is where it shows -- a board's
file letters step at b, d and g, a toolbar steps wherever one caption carries a descender.

The formula itself is no longer restated here. It now lives in `DIR.Lib.TextBaseline`
(`LineHeightFactor`, `LineHeight`, `WithinLine`), because it previously existed in four copies -- this
renderer, RgbaImageRenderer, WebGlRenderer, and a fourth INVERTED copy in MathLayout.GlyphBox that was
reconstructed from a comment describing the others. That fourth copy is what broke when the original
changed.

Face metrics come from `SdfFontAtlas.Rasterizer.GetVerticalMetrics`, already reachable; a face declaring
no hhea falls back to the run's ink exactly as before.

This also brings the rastered text into agreement with `CanvasTextLayer`, the selectable DOM overlay
drawn over it: the browser has always centred a run by CSS line box -- i.e. by font metrics, the
content-independent way -- so the two layers disagreed by exactly the amount this fixes.

The DIR.Lib pin jumps 8.3 -> 8.13, which this was overdue for. Every minor crossed is additive: DIR.Lib's
newest MIGRATION entry is still 8.0's TabBar-becomes-a-widget, which this does not use.

## 1.26

Follows DIR.Lib to 8.3, with nothing to port -- the tab strip becomes a shared Layout tree
(TabStripTree), plus CompositeWidget&lt;TSurface&gt; and IconKind.Plus / Minus, all additive over the
8.0 this already declared.

Same reason as the 8.0 bump one entry down, and it is worth restating because it is the reason this
family bumps pins it does not need: a consumer pins 8.3, so a backend declaring 8.0 makes that
consumer's graph unify DIR.Lib upward BY VERSION rather than by intent. The resolve is right by
accident either way; declaring it is what makes it right on purpose.

## 1.25

A finger no longer costs a wasted interop crossing per move, and DIR.Lib goes to 8.0.
A touch reaches a consumer TWICE: once as the touch events webgl-canvas.js bridges, and once
as the pointer stream, which fires for touch as well. WebGlCanvas.HandlePointerMoveAsync
already discarded the second (IsBridgedTouch), so behaviour was right -- but it discarded it
only AFTER Blazor had serialized a full PointerEventArgs and crossed into .NET, which is the
whole cost of an event that was never going to be used. Measured in a Chrome trace of a real
touch session on a consumer: 812 pointermove dispatches, 0.657 s, ~0.81 ms each, every one
thrown away, about 5.6% of the main thread's busy time. The canvas now stops a touch-sourced
pointermove at the target, which works because Blazor DELEGATES (one listener per event type
on document) and uses the capture phase only for its non-bubbling set, which pointermove is
not in. Mouse and pen are untouched: they have no bridge, so the pointer stream IS their
input. Pure optimization, not a behaviour change -- if Blazor ever stopped delegating, the
events would reach .NET again and IsBridgedTouch would discard them exactly as before.
DIR.Lib 8.0 is a follow with nothing to port: its one break is TabBar becoming a widget, which
this backend references zero times. Taken now because a consumer already pins 8.0, and a
backend still declaring 7.29 makes that consumer's graph unify DIR.Lib by version rather than
by intent, which is the arrangement this family keeps paying for when a member lags.

## 1.24

DrawInstanced takes a firstInstance offset, so ONE persistent instance buffer can be drawn
as several independent ranges. Binary-breaking (an added optional parameter), source-compatible.
WebGL2 has no baseInstance draw argument -- that is desktop GL 4.2 and WebGL2 never picked it
up -- so it is expressed the only way the API allows: the per-instance attributes are pointed
at firstInstance * iStride before the draw, which is exactly equivalent for a divisor-1
attribute and costs nothing extra, since the draw re-binds those attributes anyway.
Motivating consumer: a spatially-chunked star field that submits only the sky regions a view
can see. Without an offset its only options were one draw over the whole buffer (which is
what TianWen's web atlas did -- 2.5M instances every frame regardless of the view) or a
separate buffer per chunk.

## 1.23

Follows DIR.Lib to 7.29, closing a two-minor lag: this backend sat on 7.27 while the rest of
the family moved to 7.28, so the package graph was unifying DIR.Lib by taking the highest
version rather than by intent -- the standing smell this repo's pin comment has warned about
since 1.12. Nothing backend-specific: 7.29's breaking surface is the widget layer (text-field
rendering, per-window settings, the typed dropdown) and this is a Renderer implementation,
which touches none of it.

## 1.21

Follows DIR.Lib to 7.21 with the rest of the family. Nothing backend-specific.

## 1.20

Follows DIR.Lib to 7.19 with the rest of the family, inheriting the three theme marks
from the shared painter with no code of its own. Taken in the same cut as
SdlVulkan.Renderer 7.14: the family lands together or it does not land.

## 1.19

No backend code change: the lockstep rebuild that re-pins DIR.Lib 7.14 -> 7.18, keeping
this the member that moves WITH the family rather than the one found two minors behind.
7.18's Layout.Content.Icon is painted by DIR.Lib's PixelWidgetBase, which this backend
inherits, so the icons arrive here for free.

## 1.18

Lockstep rebuild against DIR.Lib 7.14 (7.11 -> 7.14). No renderer code change. The whole range
is upstream text metrics, which this backend feels in full: a canvas is a pixel surface, and
MSDF text here comes off the shared SdfFontAtlas core.
DIR.Lib 7.12 is additive: TextInputRenderer takes a palette, the shape TabBar got in 7.10.
DIR.Lib 7.13 bounds the SDF atlas's rasterize retry, so a glyph that can never rasterize is
given up on instead of being re-claimed every frame and pinning IsDirty true -- worth more here
than anywhere, because a single-threaded WASM runtime has no second thread to hide a render that
never settles. It ALSO carried an unannounced measurement fix, only written up in 7.14's notes:
a whitespace advance now comes from the font rather than the 'n' glyph, and in DejaVu every
measured space had been 1.99x too wide, so space-padded text measures narrower from 7.13 on.
U+2007 FIGURE SPACE is the pad that keeps a column aligned, digit-width by definition.
DIR.Lib 7.14 makes TextFit.ShrinkToWidth return a size it actually measured, so a run fitted
with TextTrim.Shrink stops drawing a fraction of a pixel past its rect. Shrink is opt-in and
the default is End, so a consumer that never asks for it renders byte-identically.
Released alongside Console.Lib 4.20 and SdlVulkan.Renderer 7.11, moving with the family rather
than being found behind it -- the hazard 1.14 and 1.15 both closed, and 1.16 restated.

## 1.17

The canvas listens on POINTER events (@onpointerdown/move/up) instead of the mouse
compatibility ones. webgl-canvas.js has always called setPointerCapture on pointerdown, and
capture is defined over the pointer family, so the capture governed one event stream while
the app listened to another -- whether a drag that left the canvas kept being delivered was
left to per-browser compatibility-event behaviour. Now they are the same family.
TOUCH IS FILTERED OUT of the new handlers (PointerType == "touch"), which is load-bearing
rather than tidiness: pointer events fire for fingers too, and the JS touch bridge already
synthesises one-finger pan and two-finger pinch, so forwarding both would deliver every
touch drag twice and hand the pinch's first finger to the pan path as well.
Also NEW: @onpointercancel, reported as an up at the last position. There was no cancel path
at all, so a gesture the browser or the device took over (pen out of range, tab losing the
pointer) never sent an up and left the consumer's drag latched down indefinitely.
Consumer-visible: the three handlers now receive PointerEventArgs. It derives from
MouseEventArgs and CanvasPointerEventArgs still carries the base type, so consumer code
compiles unchanged; a consumer that wants the pointer type can now cast for it.

## 1.16

Lockstep rebuild against DIR.Lib 7.8 (7.5 -> 7.8; nothing in 7.6 or 7.7 touched this backend).
No renderer code change. 7.8 makes the PIXEL painter fit every text run to the rect the layout
engine arranged for it -- 7.7 had shipped Layout.Content.Text.Trim as a declaration only the
cell painter acted on, so on a GPU surface an over-wide run still drew over its neighbour.
TextTrim gains Shrink (scale down, keep every character) and None (draw whole and overhang, the
previous behaviour). BEHAVIOUR CHANGE upstream, not additive: a run left on the default
TextTrim.End now ellipsizes here where it used to overhang. Moved with the family this time
rather than being found two minors behind, which is the hazard 1.14 and 1.15 both closed.
Later in 1.16, no X.Y bump and NO value change: src/Directory.Build.props now STATES
AssemblyVersion = $(VersionMajorMinor).0.0 instead of leaving it to the SDK default. The default
resolved to the same 1.16.0.0, so nothing shipped differently -- the point is that a default is
fragile. The moment any csproj here sets its own AssemblyVersion it wins silently, and CI stamps
-p:Version and -p:FileVersion but never -p:AssemblyVersion, so nothing would correct it. That is
exactly how DIR.Lib shipped 6.4.0.0 for two majors and SdlVulkan.Renderer shipped 6.11.0.0. All
seven sibling repos now state the rule once, in the props file, with none left in any csproj.

## 1.15

Lockstep rebuild against DIR.Lib 7.5, and the version is no longer written here. 7.5 resolves
a font by its DECLARED family rather than by file identity, so every face in a family is
reachable and a run a face cannot cover falls back per run instead of per request; additive,
so this renderer paints byte-identically. Rebuilt because 1.14 left this the last sibling on
7.4 once DIR.Lib, Console.Lib and SdlVulkan.Renderer moved, which is the same split-DIR.Lib
hazard 1.14 itself set out to close.

## 1.14

Lockstep rebuild against DIR.Lib 7.4, no code change. This was the last sibling left on an
older DIR.Lib: 1.13 rebuilt against 7.0 while Console.Lib and SdlVulkan.Renderer have since
moved to 7.4, so a consumer holding both a desktop and a web renderer restored two DIR.Lib
versions and unified on the higher one by luck rather than by intent. 7.4 itself adds
PixelMeasureContext per-axis scales plus a CellAuthored factory, and PixelWidgetBase
Arrange/Paint/RenderLayout overloads taking the measure CONTEXT instead of a bare dpiScale;
both additive, with the scalar overloads delegating through an isotropic context, so this
renderer paints byte-identically.

## 1.13

Lockstep rebuild against DIR.Lib 7.0, where DeviceTransform became ContentTransform. A pure
rebuild: this backend never referenced the renamed property, so no source changed and 34/34
tests pass untouched. It is still worth cutting, because the alternative is a consumer on
DIR.Lib 7.0 resolving a WebGl.Renderer compiled against 6.21 and trusting that the two never
meet -- which happens to hold today and is not a thing to leave to luck.
NOT included: composing ContentTransform into uProj. VkRenderer folds the transform into its
projection (SdlVulkan.Renderer 7.0); this backend builds uProj JS-side in webgl-renderer.js
and ignores the transform, so a rotated or safe-area-offset frame stays Vulkan-only.
Re-pins DIR.Lib 6.21.* -> 7.0.*.

## 1.12

WebGlRenderer.FillRoundedRectangle: a GPU override of DIR.Lib 6.20's scanline
fallback. One rounded-box SDF quad per rect instead of one FillRectangle per row -- which
matters more here than on Vulkan, since every span would be its own command-buffer record
crossing into JS. New PipelineId.RoundRect (id 4) + shader pair; the box parameters ride
on VERTEX ATTRIBUTES because uExtra is a single float and a rounded box needs three.
Custom pipeline ids now start at 5, automatically: the JS side allocates them as
pipelines.length, so there was no constant to update.
Re-pins DIR.Lib 6.14.* -> 6.21.* (FillRoundedRectangle 6.20, Layout.Node.Radius 6.21).
