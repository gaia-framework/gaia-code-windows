using GaiaCode.Models;
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Browser;

public sealed class LiveAppViewModelTests
{
    private static readonly CodeDebugAdapter Chromium = new("browser", "Browser", [".html", ".jsx"],
        ["browser", "browserInput"], ["run"]);

    private static readonly CodeShell Shell = new("session", "revision", 1, "")
    {
        Dap = true,
        Adapters = [Chromium]
    };

    private static readonly CodeDebugSnapshot Active = new("running", "browser", "index.html", "", [], [], []);

    [Fact]
    public void EntrySuggestionsPrioritizeIndexAndAcceptOnlySafeRelativeHtmlPaths()
    {
        string[] entries = ["src/demo.html", "docs/index.html", "index.html", "src/demo.html",
            "https://host/index.html", "../other.html", ".git/index.html", "App.jsx", "index.html.txt"];
        Assert.Equal(["index.html", "docs/index.html", "src/demo.html"], LiveAppViewModel.Entries(entries));
        var app = new LiveAppViewModel(Shell);
        Assert.Equal(new CodeDebugRequest("start", "browser", "index.html", []) { Mode = "run" }, app.Start("index.html"));
        Assert.Null(app.Start("App.jsx"));
        Assert.Null(new LiveAppViewModel(Shell with { Dap = false }).Start("index.html"));
    }

    [Fact]
    public void StartingNeverReplacesADebuggerAndOldGuestsKeepClickOnlyMode()
    {
        foreach (var snapshot in new[] { Active, Active with { Runtime = "node" }, Active with { State = "paused" } })
            Assert.Null(new LiveAppViewModel(Shell with { Debug = snapshot }).Start("index.html"));

        Assert.False(new LiveAppViewModel(Shell with { Debug = Active with { State = "paused" } }).Input);
        Assert.False(new LiveAppViewModel(Shell with { Debug = Active with { BrowserInput = false } }).Input);
        var legacy = new LiveAppViewModel(Shell with { Debug = Active, Adapters = [Chromium with { Features = ["browser"] }] });
        Assert.True(legacy.Running);
        Assert.False(legacy.Input);
    }

    [Fact]
    public void NewBrowserUsesPaneDimensionsForLaunchResizeAndClick()
    {
        var adapter = Chromium with { Features = ["browser", "browserInput", "browserViewport"] };
        var host = Shell with { Adapters = [adapter] };
        var initial = BrowserViewport.Fit(380, 900, 1);
        Assert.True(new LiveAppViewModel(host).Start("index.html", initial) is { Width: 380, Height: 900 });
        Assert.True(new LiveAppViewModel(Shell).Start("index.html", initial) is { Width: null, Height: null });

        var frame = Active with { ViewportWidth = 380, ViewportHeight = 900 };
        var app = new LiveAppViewModel(host with { Debug = frame });
        Assert.Null(app.Resize(initial));
        var zoom = BrowserViewport.Fit(380, 900, 1.25);
        Assert.True(app.Resize(zoom) is { Operation: "resize", Width: 304, Height: 720 });
        Assert.True(LiveAppViewModel.Click(190, 675, 380, 900, 190, 450, app.Viewport) is { X: 190, Y: 675 });
        var oldGuest = new LiveAppViewModel(host with { Debug = Active });
        Assert.False(oldGuest.Responsive);
        Assert.Null(oldGuest.Resize(zoom));
        Assert.Equal(BrowserViewport.Legacy, oldGuest.Viewport);
    }

    [Fact]
    public void LargeAndSmallDisplaysStayWithinTheBrowserPixelBudget()
    {
        Assert.Null(BrowserViewport.Fit(0, 800, 1));
        Assert.Null(BrowserViewport.Fit(380, 900, double.NaN));
        Assert.Equal(new BrowserViewport(160, 160), BrowserViewport.Fit(100, 70, 1));
        Assert.Equal(new BrowserViewport(4096, 2048), BrowserViewport.Fit(8192, 4096, 1));
        var large = BrowserViewport.Fit(4096, 3072, .67)!.Value;
        Assert.True(CodeDebugRequest.ValidViewport(large.Width, large.Height));
        Assert.InRange((double)large.Width / large.Height, 1.332, 1.335);
    }

    [Fact]
    public void UniformScalingIgnoresLetterboxingAndClampsScrollToTheBrowserRange()
    {
        var app = new LiveAppViewModel(Shell with { Debug = Active });
        Assert.Null(LiveAppViewModel.Click(0, 20, 640, 500, 1280, 720));
        var target = LiveAppViewModel.Click(320, 250, 640, 500, 1280, 720);
        Assert.Equal(new CodeDebugRequest("click") { X = 640, Y = 360 }, target);
        Assert.Equal(new CodeDebugRequest("browserInput")
        {
            Operation = "scroll",
            X = 640,
            Y = 360,
            DeltaX = 0,
            DeltaY = 1200
        }, app.Scroll(target, -2400, false));
        Assert.Equal(240, app.Scroll(target, 240, true)?.DeltaX);
        Assert.Null(app.Scroll(null, -120, false));
        Assert.Null(app.Scroll(target, 0, false));
    }
}
