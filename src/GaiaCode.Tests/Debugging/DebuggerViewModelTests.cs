using Gaia.Sdk.Code;
using GaiaCode.Models;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Debugging;

public sealed class DebuggerViewModelTests
{
    [Fact]
    public void OptimizedDotNetStackRemainsUsableWhenNoVariablesAreAvailable()
    {
        var model = new DebuggerViewModel();
        var snapshot = new CodeDebugSnapshot("paused", "dotnet-release", "server/Server.csproj", "", [5],
            [new("Count", "lib/Data.cs", 5, 1), new("Main", "server/Program.cs", 3, 2)], []);
        model.Update(snapshot);
        Assert.Contains("Release", model.VariableSummary);
        Assert.Contains("Debug", model.VariableSummary);
        Assert.Contains("server/Program.cs", model.Frames);
        Assert.Contains("lib/Data.cs", model.Location);
        Assert.NotNull(model.Request("continue"));
        Assert.NotNull(model.Request("stop"));

        model.Update(snapshot with { Variables = [new("n", "3")] });
        Assert.Equal("n = 3", model.VariableSummary);
        model.Update(snapshot with { Runtime = "dotnet" });
        Assert.DoesNotContain("Release", model.VariableSummary);
    }

    [Theory]
    [InlineData("src/start.mjs", "node", true)]
    [InlineData("app.py", "python", true)]
    [InlineData("src/start.py", "node", false)]
    [InlineData("../app.js", "node", false)]
    [InlineData("/work/app.js", "node", false)]
    [InlineData("src/calendar view.js", "node", true)]
    [InlineData("script\nother.py", "python", false)]
    [InlineData(".git/preview.js", "node", false)]
    [InlineData(".env.local.py", "python", false)]
    public void OnlySupportedRelativeScriptPaths(string path, string runtime, bool expected)
    {
        var model = new DebuggerViewModel { Script = path, Runtime = runtime };
        Assert.Equal(expected, model.Request("start") != null);
    }

    private static readonly CodeDebugAdapter Browser =
        new("browser", "Chromium", [".tsx"], ["conditional", "watches", "browser"], ["run"]);

    [Theory]
    [InlineData(null, "src/util.ts")]
    [InlineData("  ", "src/util.ts")]
    [InlineData(" App.tsx ", "App.tsx")]
    public void AdvancedLaunchUsesTheFirstBreakpointUnlessAFileWasChosen(string? initial, string expected)
    {
        var model = new DebuggerViewModel();
        model.Bind(new CodeShell("lease", "r2", 1, "") { Dap = true, Adapters = [Browser] });
        model.InitialFile = initial!;

        model.Update(new("paused", "browser", "App.tsx", "", [4], [], [])
        {
            Points = [new("src/util.ts", 2), new("App.tsx", 4)]
        });

        Assert.Equal(expected, model.BreakpointPath);
    }

    [Fact]
    public void OnlyAdvertisedLaunchChoicesAreRestored()
    {
        var model = new DebuggerViewModel();
        var shell = new CodeShell("lease", "r2", 1, "") { Dap = true, Adapters = [Browser], DebugOnly = true };
        var saved = new DebugLaunch("browser", "App.tsx", "run", "4");

        model.Bind(shell, saved with { Mode = "test" });
        Assert.Null(model.Request("start"));
        model.Bind(shell, saved with { Path = "../App.tsx" });
        Assert.Null(model.Request("start"));
        model.Bind(shell, saved);
        Assert.Equal("run", model.Request("start")?.Mode);
        Assert.Null(model.Snapshot);
        Assert.Null(model.Request("capture"));

        model.Bind(shell with { Adapters = [] }, saved);
        Assert.Null(model.Request("start"));
    }

    [Fact]
    public void AcceptsConditionsOnlyInMatchingLineOrderAndValidatesWatchPaths()
    {
        var model = new DebuggerViewModel();
        var shell = new CodeShell("lease", "r2", 1, "") { Dap = true, Adapters = [Browser] };

        model.Bind(shell, new("browser", "App.tsx", "run", "4, 10"));
        model.Conditions = "n == 3";
        Assert.Null(model.Request("start"));
        model.Conditions = "n == 3; log()";
        Assert.Null(model.Request("start"));
        model.Conditions = "n == 3; ";
        Assert.Equal(["n == 3", ""], model.Request("start")!.Conditions!);

        model.Update(new("paused", "browser", "App.tsx", "", [4], [new("App", "App.tsx", 4, 11)], [])
        {
            Points = [new("src/util.ts", 2, "size > 0"), new("App.tsx", 4)],
            FrameId = 11
        });
        model.LoadBreakpoints("src/util.ts");
        Assert.Equal("size > 0", Assert.Single(model.Request("breakpoints")!.Conditions!));
        Assert.NotNull(model.Request("capture"));
        Assert.NotNull(model.Request("restart"));
        model.Expression = "doSomething()";
        Assert.Null(model.Request("watch"));
        model.Expression = " state.value ";
        Assert.Equal("state.value", model.Request("watch")!.Expression);
    }

    [Fact]
    public void BrowserClicksRequireLivePreviewAndIgnoreMargins()
    {
        var model = new DebuggerViewModel();
        var shell = new CodeShell("lease", "r2", 1, "") { Dap = true, Adapters = [Browser] };
        model.Bind(shell);
        var state = new CodeDebugSnapshot("running", "browser", "demo.js", "", [], [], []);
        model.Update(state);
        Assert.Null(model.PreviewClick(320, 240, 640, 480, 1280, 720));

        model.Update(state with { Screenshot = "synthetic" });
        Assert.Null(model.PreviewClick(320, 59, 640, 480, 1280, 720));
        Assert.Null(model.PreviewClick(320, 420, 640, 480, 1280, 720));
        Assert.Null(model.PreviewClick(79, 180, 800, 360, 1280, 720));
        Assert.Null(model.PreviewClick(720, 180, 800, 360, 1280, 720));
        Assert.Null(model.PreviewClick(0, 0, 0, 360, 1280, 720));
        Assert.True(model.PreviewClick(9.5, 68.5, 640, 480, 1280, 720) is { Action: "click", X: 19, Y: 17 });
        Assert.True(model.PreviewClick(400, 180, 800, 360, 640, 360) is { X: 640, Y: 360 });

        model.Update(state with { State = "paused", Screenshot = "synthetic" });
        Assert.Null(model.PreviewClick(320, 240, 640, 480, 1280, 720));
    }

    [Fact]
    public void BreakpointsRequireBoundedUniqueLineNumbers()
    {
        Assert.Equal([3, 12, 1_000_000], DebuggerViewModel.ParseLines("3, 12, 1000000")!);
        Assert.Empty(DebuggerViewModel.ParseLines("")!);

        foreach (var value in new[] { "0", "-1", "1\n2", "1,,2", "1,1", "1000001", "2;echo" })
            Assert.Null(DebuggerViewModel.ParseLines(value));
    }

    [Fact]
    public void DebuggerActionsFollowSnapshotsAndPreservePendingLineEdits()
    {
        var model = new DebuggerViewModel { Script = "debug.py", Runtime = "python", Lines = "3,8" };
        var start = model.Request("start")!;
        Assert.Equal("debug.py", start.Path);
        Assert.Equal("python", start.Runtime);
        Assert.Equal([3, 8], start.Lines!);
        Assert.Null(model.Request("pause"));

        var running = new CodeDebugSnapshot("running", "python", "debug.py", "debug> ", [3, 8], [], []);
        model.Update(running);
        Assert.Null(model.Request("stepIn"));
        Assert.NotNull(model.Request("pause"));
        Assert.Empty(model.Variables);
        Assert.DoesNotContain("Line", model.Location);

        model.Lines = "1, 3";
        model.Update(running with
        {
            State = "paused",
            Frames = [new("build", "debug.py", 3)],
            Variables = [new("count", "2")],
            Reason = "breakpoint"
        });
        Assert.Equal([1, 3], model.Request("breakpoints")!.Lines!);
        Assert.NotNull(model.Request("stepOut"));
        Assert.Null(model.Request("pause"));
        Assert.Contains("Line 3", model.Location);
        Assert.Contains("count = 2", model.Variables);
        model.Update(running with { State = "ended" });
        Assert.Empty(model.Frames);
        Assert.Empty(model.Variables);
        Assert.NotNull(model.Request("start"));
        Assert.Null(model.Request("stop"));
    }
}
