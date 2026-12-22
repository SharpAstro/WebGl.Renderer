using Microsoft.JSInterop;

namespace WebGl.Renderer;

/// <summary>What <see cref="BrowserSpeedCheck.JudgeAsync"/> found.</summary>
/// <param name="Work">How long the judged work took.</param>
/// <param name="ReferenceSortMs">This computer's own speed: one sort of 4096 numbers, in milliseconds.</param>
/// <param name="Times">How many times longer the work took than this computer should take.</param>
public readonly record struct BrowserSpeedReading(TimeSpan Work, double ReferenceSortMs, double Times)
{
    /// <summary>Whether the browser is taken to run WebAssembly without its compiler
    /// (<see cref="BrowserSpeedCheck.SlowTimes"/> or more).</summary>
    public bool IsSlow => Times >= BrowserSpeedCheck.SlowTimes;
}

/// <summary>
/// Judges whether the browser runs this app at the speed the computer allows, and tells the visitor when it does not.
///
/// <para>Edge runs WebAssembly without its compiler while its "Enhance your security on the web" setting applies to a
/// site. .NET is then ten to twenty times slower, no page can switch the compiler back on, and no browser says whether it
/// is on. So the host times work it does anyway and gives it to <see cref="JudgeAsync"/>, which sets it against a sort of
/// 4096 numbers: a builtin of the browser's, as fast with the compiler off as on. That sort is under a millisecond on a
/// desktop, and nothing else runs to find out.</para>
///
/// <para>Only a build compiled ahead of time (<c>RunAOTCompilation</c>) should judge. An interpreted one is slow in every
/// browser, which says nothing about this one.</para>
///
/// <para>A browser with no WebAssembly at all cannot start .NET, so the page has to say that itself: load
/// <c>_content/SharpAstro.WebGl/slow-browser-notice.js</c> from index.html with <c>&lt;script type="module"&gt;</c>.</para>
/// </summary>
/// <param name="js">The app's JS runtime.</param>
/// <param name="storageKey">The localStorage key a dismissal is kept under. Name the app in it: apps on one host share
/// its storage.</param>
public sealed class BrowserSpeedCheck(IJSRuntime js, string storageKey) : IAsyncDisposable
{
    /// <summary>From how many times the expected duration work counts as slow. Compiled and interpreted WebAssembly are
    /// ten or more apart, so three leaves room on both sides for work whose cost varies.</summary>
    public const double SlowTimes = 3;

    // performance.now's step in a page that is not cross-origin isolated: a sort shorter than that can read as nothing.
    internal const double TimerStepMs = 0.1;

    private IJSObjectReference? _module;

    /// <summary>
    /// Sets <paramref name="work"/> against what this computer should take for it.
    /// </summary>
    /// <param name="work">How long it took. Leave any download out: a slow link is not a slow browser.</param>
    /// <param name="expectedReferenceSorts">How long it takes in a browser that compiles, in reference sorts. Measure it
    /// once on the published build: the work's duration over <see cref="BrowserSpeedReading.ReferenceSortMs"/>.</param>
    public async ValueTask<BrowserSpeedReading> JudgeAsync(TimeSpan work, double expectedReferenceSorts)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(expectedReferenceSorts);
        var module = await ModuleAsync();
        var sortMs = await module.InvokeAsync<double>("referenceSortMs");
        return new BrowserSpeedReading(work, sortMs,
            work.TotalMilliseconds / (expectedReferenceSorts * Math.Max(sortMs, TimerStepMs)));
    }

    /// <summary>
    /// Shows the notice for a slow <paramref name="reading"/>: what was slow, by how much, and which Edge setting to
    /// change. Only Edge is told, since the setting is Edge's, and not a visitor who has dismissed the notice.
    /// </summary>
    /// <param name="what">What was slow, as the start of a sentence: "The engine took 2.1 s over its move".</param>
    /// <param name="reading">What <see cref="JudgeAsync"/> returned.</param>
    /// <returns>Whether the notice is shown.</returns>
    public async ValueTask<bool> ShowNoticeAsync(string what, BrowserSpeedReading reading)
    {
        if (!reading.IsSlow)
        {
            return false;
        }
        var module = await ModuleAsync();
        return await module.InvokeAsync<bool>("showSlowNotice", what, reading.Times, storageKey);
    }

    private async ValueTask<IJSObjectReference> ModuleAsync()
        => _module ??= await js.InvokeAsync<IJSObjectReference>(
            "import", "./" + StaticAssets.Versioned("slow-browser-notice.js"));

    /// <summary>Lets go of the JS module. A notice already shown stays.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_module is { } module)
        {
            _module = null;
            try
            {
                await module.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
                // The page is already gone, and the module with it.
            }
        }
    }
}
