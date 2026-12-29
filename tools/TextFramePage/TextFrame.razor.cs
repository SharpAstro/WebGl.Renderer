using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using DIR.Lib;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using SharpAstro.Fonts.Rendering;
using SharpAstro.Raster;
using WebGl.Renderer;

namespace TextFramePage;

/// <summary>
/// Draws Chinese text that was not drawn before and reports how long the frames took: <see cref="Rounds"/> rounds, each
/// with one text per entry of <see cref="Counts"/>, on a requestAnimationFrame loop.
/// </summary>
public sealed partial class TextFrame : ComponentBase, IDisposable
{
    private const string FontFile = "fonts/page-font.ttf";
    private const string FontId = "mem:page-font";
    private const int Rounds = 5;

    /// <summary>The most frames one text may take. A frame makes at least one picture, so the longest text here needs
    /// about 100.</summary>
    private const int MaxFramesPerText = 600;
    private const int CharactersPerLine = 20;
    private const float FontSize = 32f;
    private const int Margin = 20;

    /// <summary>The distance in code points from one new character to the next, from U+4E00 on.</summary>
    private const int CodePointStep = 5;

    private static readonly int[] Counts = [40, 100];
    private static readonly RGBAColor32 Background = new(20, 20, 24, 255);
    private static readonly RGBAColor32 Ink = new(235, 235, 235, 255);

    [Inject]
    private HttpClient Http { get; set; } = default!;

    [Inject]
    private IJSRuntime JS { get; set; } = default!;

    private byte[]? _font;
    private string _status = "Loading the font.";
    private string? _report;
    private WebGlRenderer? _renderer;
    private int _nextCodePoint = 0x4E00;

    /// <summary>One text's run: the longest gap between two animation frames, the longest time in .NET from Clear to
    /// the end of Present, the frames until the text was complete, and the time until then, from the animation frame
    /// before the first draw to the one after the last.</summary>
    private readonly record struct Sample(double GapMs, double NetMs, int Frames, double CompleteMs);

    protected override async Task OnInitializedAsync()
    {
        using var response = await Http.GetAsync(FontFile);
        var bytes = response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync() : [];
        if (!IsFont(bytes))
        {
            _status = "No font. Stop the page and run it again with -p:PageFont=<path of a .ttf or .otf with Chinese "
                + "characters, such as NotoSansSC-Regular.ttf>.";
            return;
        }
        _font = bytes;
        _status = "Running.";
    }

    private static bool IsFont(ReadOnlySpan<byte> bytes)
        => bytes.StartsWith((ReadOnlySpan<byte>)[0, 1, 0, 0]) || bytes.StartsWith("OTTO"u8);

    private async Task RunAsync(CanvasMetrics metrics)
    {
        try
        {
            var rasterizer = new ManagedFontRasterizer();
            rasterizer.RegisterFontFromMemory(FontId, _font!);
            _renderer = await WebGlRenderer.CreateAsync("text", metrics.BackingWidth, metrics.BackingHeight, rasterizer);
            await JS.InvokeVoidAsync("textFrame.watchVisibility");
#if !RELEASED_PACKAGE
            // Short frames: DrawUntilCompleteAsync draws at every animation frame until nothing waits, so the request
            // itself has nothing to schedule.
            _renderer.RequestFrame = static () => { };
#endif

            // Not counted: loading the face, and the first run of the code that is measured.
            await ShowAsync("Warming up.");
            await DrawUntilCompleteAsync("The quick brown fox jumps over the lazy dog. 0123456789\n\u9A6C\u9E1F\u9F99\u98CE");

            var samples = Counts.Select(_ => new List<Sample>(Rounds)).ToArray();
            var last = "";
            for (var round = 0; round < Rounds; round++)
            {
                for (var i = 0; i < Counts.Length; i++)
                {
                    await ShowAsync($"Round {round + 1} of {Rounds}, {Counts[i]} new characters.");
                    last = NewText(Counts[i]);
                    samples[i].Add(await DrawUntilCompleteAsync(last));
                }
            }

            // The finished page, drawn once more so that reading it is in no measured frame. It is read in the same task
            // as that last Present: the context does not keep its drawing buffer for a later one.
            await NextFrameAsync();
#if !RELEASED_PACKAGE
            _renderer.RequestFrame = null; // a capture of a single frame has every picture
#endif
            DrawFrame(last.Split('\n'));
            var picture = ((IJSInProcessRuntime)JS).Invoke<string>("textFrame.dataUrl", "text");

            var hidden = ((IJSInProcessRuntime)JS).Invoke<bool>("textFrame.wasHidden");
            _report = Report(metrics, samples, picture, hidden);
            _status = hidden ? "Done, but the tab was hidden during the run: reload and keep it in front." : "Done. Copy the lines below.";
            Console.WriteLine(_report);
        }
        catch (Exception ex)
        {
            _status = "The run failed.";
            _report = ex.ToString();
            Console.Error.WriteLine(ex);
        }
        StateHasChanged();
    }

    /// <summary>Puts a status on the page and lets the browser finish with it, so that it is not part of a measured
    /// frame.</summary>
    private async Task ShowAsync(string status)
    {
        _status = status;
        StateHasChanged();
        for (var i = 0; i < 10; i++)
        {
            await NextFrameAsync();
        }
    }

    private ValueTask<double> NextFrameAsync() => JS.InvokeAsync<double>("textFrame.nextFrame");

    private async Task<Sample> DrawUntilCompleteAsync(string text)
    {
        var lines = text.Split('\n');
        double longestGap = 0, longestNet = 0;
        var frames = 0;
        var first = await NextFrameAsync();
        var previous = first;
        bool complete;
        do
        {
            var started = Stopwatch.GetTimestamp();
            DrawFrame(lines);
            longestNet = Math.Max(longestNet, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            frames++;
            complete = IsTextComplete();

            var now = await NextFrameAsync();
            longestGap = Math.Max(longestGap, now - previous);
            previous = now;
        }
        while (!complete && frames < MaxFramesPerText);

        if (!complete)
        {
            throw new InvalidOperationException($"A text was not complete after {MaxFramesPerText} frames.");
        }

        return new Sample(longestGap, longestNet, frames, previous - first);
    }

    private void DrawFrame(string[] lines)
    {
        var renderer = _renderer!;
        renderer.Clear(Background);
        var lineHeight = (int)MathF.Ceiling(FontSize * 1.5f);
        for (var i = 0; i < lines.Length; i++)
        {
            var (width, _) = renderer.MeasureText(lines[i], FontId, FontSize);
            var top = Margin + i * lineHeight;
            var box = new RectInt(
                LowerRight: new PointInt(Margin + (int)MathF.Ceiling(width), top + lineHeight),
                UpperLeft: new PointInt(Margin, top));
            renderer.DrawText(lines[i], FontId, FontSize, Ink, box, TextAlign.Near);
        }
        renderer.Present();
    }

    /// <summary>
    /// Whether the last frame showed every character. In 3.2 a frame makes every picture it needs before it goes on, so
    /// it always did; this source leaves some for later frames and says so.
    /// </summary>
    private bool IsTextComplete()
    {
#if RELEASED_PACKAGE
        return true;
#else
        return !_renderer!.GlyphsWaiting;
#endif
    }

    private string NewText(int count)
    {
        var text = new StringBuilder();
        for (var i = 0; i < count; i++)
        {
            if (i > 0 && i % CharactersPerLine == 0)
            {
                text.Append('\n');
            }
            text.Append((char)_nextCodePoint);
            _nextCodePoint += CodePointStep;
        }
        return text.ToString();
    }

    private static string Report(CanvasMetrics metrics, List<Sample>[] samples, string picture, bool hidden)
    {
        var report = new StringBuilder();
        for (var i = 0; i < Counts.Length; i++)
        {
            var gaps = samples[i].Select(s => s.GapMs).Order().ToArray();
            var net = samples[i].Select(s => s.NetMs).Order().ToArray();
            var frames = samples[i].Select(s => s.Frames).Order().ToArray();
            var whole = samples[i].Select(s => s.CompleteMs).Order().ToArray();
            report.AppendLine(CultureInfo.InvariantCulture,
                $"{Counts[i]} new characters, {Rounds} rounds: longest frame median {gaps[Rounds / 2]:F0} ms, worst {gaps[^1]:F0} ms; "
                + $"in .NET (Clear to the end of Present) median {net[Rounds / 2]:F0} ms, worst {net[^1]:F0} ms; "
                + $"frames until complete median {frames[Rounds / 2]}, worst {frames[^1]}; "
                + $"time until complete median {whole[Rounds / 2]:F0} ms, worst {whole[^1]:F0} ms");
        }
#if RELEASED_PACKAGE
        const string ranOn = "the released package SharpAstro.WebGl";
#else
        const string ranOn = "this source of SharpAstro.WebGl";
#endif
        report.AppendLine(CultureInfo.InvariantCulture,
            $"Ran on {ranOn} {VersionOf(typeof(WebGlRenderer))}, SharpAstro.DIR {VersionOf(typeof(SdfFontAtlas))}, "
            + $"canvas {metrics.BackingWidth} x {metrics.BackingHeight}.");
        report.AppendLine(".NET ran interpreted (no AOT), so a site published with AOT is faster.");
        if (hidden)
        {
            report.AppendLine("NOT VALID: the tab was hidden during the run.");
        }
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(picture)));
        report.Append("SHA-256 of the finished canvas: ").Append(hash);
        return report.ToString();
    }

    private static string VersionOf(Type type)
        => type.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    public void Dispose() => _renderer?.Dispose();
}
