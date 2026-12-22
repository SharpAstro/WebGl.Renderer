using Microsoft.JSInterop;
using Shouldly;
using Xunit;

namespace WebGl.Renderer.Tests;

/// <summary>
/// The arithmetic and the calls of <see cref="BrowserSpeedCheck"/> over a fake JS runtime. What the module does in a
/// browser (the sort, the notice, Edge only) is covered where there is a browser: chess's Chess.Web.E2E.Tests.
/// </summary>
public class BrowserSpeedCheckTests
{
    [Theory]
    // 1000 sorts of 0.4 ms is 400 ms of work.
    [InlineData(400, 0.4, 1.0, false)]
    [InlineData(1196, 0.4, 2.99, false)]
    [InlineData(1200, 0.4, 3.0, true)]
    [InlineData(4800, 0.4, 12.0, true)]
    // The same work on a computer half as fast is expected to take twice as long.
    [InlineData(1200, 0.8, 1.5, false)]
    // A sort shorter than the clock's step reads as one step, not as nothing.
    [InlineData(100, 0.0, 1.0, false)]
    [InlineData(100, 0.05, 1.0, false)]
    public async Task WorkIsJudgedAgainstThisComputersOwnSpeed(double workMs, double sortMs, double times, bool slow)
    {
        var js = new FakeJs { SortMs = sortMs };
        await using var check = new BrowserSpeedCheck(js, "test.key");

        var reading = await check.JudgeAsync(TimeSpan.FromMilliseconds(workMs), expectedReferenceSorts: 1000);

        reading.Times.ShouldBe(times, 1e-9);
        reading.IsSlow.ShouldBe(slow);
        reading.ReferenceSortMs.ShouldBe(sortMs);
        reading.Work.ShouldBe(TimeSpan.FromMilliseconds(workMs));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task AnExpectationOfNothingIsRefused(double expected)
    {
        await using var check = new BrowserSpeedCheck(new FakeJs(), "test.key");
        await Should.ThrowAsync<ArgumentOutOfRangeException>(
            async () => await check.JudgeAsync(TimeSpan.FromSeconds(1), expected));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASlowReadingIsHandedToThePageWhichDecidesWhetherToShowIt(bool shown)
    {
        var js = new FakeJs { Shown = shown };
        await using var check = new BrowserSpeedCheck(js, "test.key");

        (await check.ShowNoticeAsync("The work took 5 s", new BrowserSpeedReading(TimeSpan.FromSeconds(5), 0.4, 12.5)))
            .ShouldBe(shown);

        js.NoticeArgs.ShouldBe(["The work took 5 s", 12.5, "test.key"]);
    }

    [Fact]
    public async Task AReadingThatIsNotSlowShowsNothingAndAsksNothing()
    {
        var js = new FakeJs { Shown = true };
        await using var check = new BrowserSpeedCheck(js, "test.key");

        (await check.ShowNoticeAsync("The work took 1 s", new BrowserSpeedReading(TimeSpan.FromSeconds(1), 0.4, 2.9)))
            .ShouldBeFalse();

        js.Imports.ShouldBeEmpty();
        js.NoticeArgs.ShouldBeNull();
    }

    [Fact]
    public async Task TheModuleIsImportedOnceFromThisPackagesAssets()
    {
        var js = new FakeJs { SortMs = 0.4 };
        var check = new BrowserSpeedCheck(js, "test.key");

        var reading = await check.JudgeAsync(TimeSpan.FromSeconds(10), 1000);
        await check.ShowNoticeAsync("The work took 10 s", reading);
        await check.DisposeAsync();

        js.Imports.ShouldBe(["./" + StaticAssets.Versioned("slow-browser-notice.js")]);
        js.Disposed.ShouldBe(1);
    }

    [Fact]
    public void TheModuleShipsWithThePackageAndExportsWhatIsCalled()
    {
        var module = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "slow-browser-notice.js"));
        module.ShouldContain("export function referenceSortMs()");
        module.ShouldContain("export function showSlowNotice(what, times, storageKey)");
    }

    private sealed class FakeJs : IJSRuntime, IJSObjectReference
    {
        public double SortMs { get; init; } = 0.4;
        public bool Shown { get; init; }
        public List<string> Imports { get; } = [];
        public object?[]? NoticeArgs { get; private set; }
        public int Disposed { get; private set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            switch (identifier)
            {
                case "import":
                    Imports.Add((string)args![0]!);
                    return ValueTask.FromResult((TValue)(object)this);
                case "referenceSortMs":
                    return ValueTask.FromResult((TValue)(object)SortMs);
                case "showSlowNotice":
                    NoticeArgs = args;
                    return ValueTask.FromResult((TValue)(object)Shown);
                default:
                    throw new InvalidOperationException(identifier);
            }
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            => InvokeAsync<TValue>(identifier, args);

        public ValueTask DisposeAsync()
        {
            Disposed++;
            return ValueTask.CompletedTask;
        }
    }
}
