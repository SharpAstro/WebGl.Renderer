# TextFramePage

How long is the longest frame when 40 and when 100 Chinese characters come that were not drawn before
(WebGl.Renderer #33)? This page draws such text in a browser and prints the answer. A person opens it once; no test
reads it.

From the repository root, on this source (after):

```
dotnet run --project tools/TextFramePage -c Release -p:UseLocalDirLib=false
```

On the released 3.2 package (before):

```
dotnet run --project tools/TextFramePage -c Release "-p:WebGlPackage=3.2.*"
```

Then open <http://localhost:5233> and keep the tab in front. The run starts by itself; copy the lines it prints. Stop
one run with Ctrl+C before the other: both use that address.

- `-p:UseLocalDirLib=false` takes SharpAstro.DIR from NuGet, as CI does, where a `DIR.Lib` clone lies beside this one.
  The printed lines name the SharpAstro.DIR version either way.
- The page draws with `C:\Windows\Fonts\NotoSansSC-Regular.ttf`, copied into `wwwroot/fonts` (ignored by git). Name
  another font with Chinese characters with `-p:PageFont=<path>`.
- .NET runs interpreted here (no AOT), so a site published with AOT is faster.
- Compare the two SHA-256 lines only from the same browser on the same computer.
- On this source the page sets `RequestFrame`, so a new text fills in over several frames: watch that the characters
  appear in their places and nothing moves. "frames until complete" says how many it took.
- "time until complete" is how long the reader waits for the whole text (WebGl.Renderer #37).
- This page repaints in very little time, so a frame here stays near the 4 ms that pictures always get, and the time
  until complete shows mostly how much cheaper a picture became with SharpAstro.Fonts 3.10. What a frame gains from a
  long repaint (3.5 gives the pictures as long as the page needs) shows only on a page that has one.
