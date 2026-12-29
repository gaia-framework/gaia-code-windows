#if GAIA_SMOKE
using System.Globalization;
using Gaia.Sdk.Code;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string PythonRuntime = "python";
    private const string TypeScriptRuntime = "typescript";
    private const string BrowserRuntime = "browser";
    private const string DotNetRuntime = "dotnet";
    private const string DotNetReleaseRuntime = "dotnet-release";
    private const string NestedFrameScript = "scenario.py";
    private const string ContinueAction = "continue";
    private const string PausedState = "paused";

    private sealed record DebugCase(string Runtime, string File, int Line, string? FirstFile = null);

    // Generated from the Framework debug matrix in a disposable repository, never a user checkout.
    private static readonly DebugCase[] DebugFixtures =
    [
        new("node", "run/node/demo.js", 2),
        new(PythonRuntime, "run/python/demo.py", 2),
        new(TypeScriptRuntime, "run/typescript/demo.ts", 2),
        new(BrowserRuntime, "run/browser/App.tsx", 4),
        new(DotNetRuntime, "run/dotnet/Program.cs", 2),
        new(DotNetReleaseRuntime, "run/dotnet-release/Program.cs", 2),
        new("go", "run/go/demo.go", 4),
        new("cpp", "run/cpp/demo.cpp", 4),
        new("rust", "run/rust/demo.rs", 3),
        new("java", "run/java/Demo.java", 4),
        new(DotNetRuntime, "server/Server.csproj", 5, "lib/Data.cs"),
        new(DotNetReleaseRuntime, "server/Server.csproj", 5, "lib/Data.cs"),
        new(BrowserRuntime, "frontend/index.html", 4, "frontend/src/App.tsx"),
        new("node", "test/node/example.test.js", 4),
        new(PythonRuntime, "test/python/example_test.py", 5),
        new(TypeScriptRuntime, "test/typescript/example.test.ts", 4),
        new(DotNetRuntime, "test/dotnet/Example.cs", 5),
        new("go", "test/go/sample_test.go", 5),
        new("rust", "test/rust/example.rs", 4),
        new("cpp", "extra/cpp/demo.c", 4),
        new(TypeScriptRuntime, "extra/typescript/demo.tsx", 2),
        new(TypeScriptRuntime, "extra/typescript/demo.cts", 2),
        new(TypeScriptRuntime, "extra/typescript/demo.mts", 2),
        new("node", "function.js", 5),
        new(PythonRuntime, "function.py", 5),
        new("node", "loop.js", 1),
        new(PythonRuntime, "loop.py", 1),
        new(PythonRuntime, NestedFrameScript, 3, "maths.py"),
        new("node", "extra/node/demo.mjs", 2),
        new("node", "extra/node/demo.cjs", 2),
        new("cpp", "extra/cpp/demo.cc", 4),
        new("cpp", "extra/cpp/demo.cxx", 4),
        new(BrowserRuntime, "extra/browser/App.jsx", 4),
        new(BrowserRuntime, "extra/browser/demo.js", 3),
        new(BrowserRuntime, "extra/browser/demo.ts", 3),
        new(DotNetReleaseRuntime, "test/dotnet-release/Example.cs", 5),
        new(DotNetReleaseRuntime, "project/Probe.csproj", 2, "project/Program.cs"),
        new(DotNetRuntime, "compiled/Probe.dll", 2, "compiled/Program.cs")
    ];

    private async Task VerifyDebuggerMatrixAsync(string selection)
    {
        Ensure(pairedEndpoint == "http://127.0.0.1:24794/api/v1" &&
            detail is { TargetId: "example", Repository: "Windows smoke fixtures" } && SupportsShell);
        Ensure(detail?.Review?.Files?.Length == 0 && Commit.Visibility == Visibility.Collapsed);
        var cases = DebugFixtures.Where(item => selection == "1" ||
            selection.Split(',').Any(part => part == item.Runtime || part == item.File)).ToArray();
        Ensure(cases.Length > 0);
        View.SelectedItem = TerminalTab;
        DisplayPanel();
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1340, 910));
        AppWindow.Show(false);
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_SIDEBAR") == "1")
            await VerifySidebarAsync();
        var path = Path.Combine(AppContext.BaseDirectory, "debug-matrix.txt");
        await File.WriteAllTextAsync(path, "");
        int passed = 0;
        foreach (var item in cases)
        {
            try
            {
                await VerifyRuntimeAsync(item);
                await File.AppendAllTextAsync(path, $"PASS {item.Runtime} {item.File} line {item.Line}\n");
                passed++;
            }
            catch (Exception error)
            {
                var state = DebugPanel.Model.Snapshot;
                await File.AppendAllTextAsync(path, $"FAIL {item.File} {error.GetType().Name} {state?.State} {state?.Reason} " +
                    $"{state?.Line} · {state?.Frames.FirstOrDefault()?.Path}\n{error.StackTrace}\n");
            }
            finally
            {
                if (shell != null) await ConsoleOperationAsync("close");
            }
            Ensure(shell == null && !uncertain);
        }
        Ensure(passed == cases.Length);
    }

    private async Task VerifyRuntimeAsync(DebugCase item)
    {
        await ConsoleOperationAsync("open");
        Ensure(shell?.Dap == true);
        DebuggerToggle.IsChecked = true;
        UpdateTerminal();
        var model = DebugPanel.Model;
        model.Runtime = item.Runtime;
        model.Mode = item.File.StartsWith("test/", StringComparison.Ordinal) ? "test" : "run";
        model.Script = item.File;
        model.InitialFile = item.FirstFile ?? "";
        model.Conditions = "";
        model.Lines = item.Line.ToString(CultureInfo.InvariantCulture);

        await SendMatrixActionAsync("start");
        await WaitForMatrixPauseAsync(item);
        Ensure(model.Snapshot?.Threads is { Length: > 0 });
        if (item.File == "server/Server.csproj")
        {
            await VerifyServerAsync(item);
            return;
        }
        if (item.File is "function.js" or "function.py")
        {
            await VerifySteppingAsync();
            return;
        }
        if (item.File is "loop.js" or "loop.py")
        {
            await SendMatrixActionAsync(ContinueAction);
            await Task.Delay(500);
            await SendMatrixActionAsync("pause");
            await WaitForDebuggerAsync(state => state.State == PausedState);
            await SendMatrixActionAsync("stop");
            Ensure(!model.Active);
            return;
        }
        if (item.Runtime != DotNetReleaseRuntime)
        {
            model.Expression = "n";
            await SendMatrixActionAsync("watch");
            Ensure(model.Snapshot?.Watches?.Any(v => v is { Name: "n", Value: "3" }) == true);
        }
        if (item.Runtime == PythonRuntime && model.Mode == "run")
        {
            model.Conditions = "n == 3";
            await SendMatrixActionAsync("breakpoints");
            await SendMatrixActionAsync("restart");
            await WaitForMatrixPauseAsync(item);
            Ensure(model.Snapshot?.Points?.Any(p => p.Condition == "n == 3") == true);
        }
        await CaptureAsync("matrix-" + item.File.Replace('/', '-'), ElementTheme.Dark);
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_RESPONSIVE") == "1")
            await VerifyResponsivePanesAsync();
        if (item.File == NestedFrameScript)
            await VerifyNestedFrameAsync();

        if (item.Runtime == BrowserRuntime)
            await VerifyMatrixBrowserAsync(item);
        await SendMatrixActionAsync("stop");
        Ensure(!model.Active);
    }

    private async Task SendMatrixActionAsync(string action)
    {
        var model = DebugPanel.Model;
        var request = model.Request(action) ?? throw new InvalidDataException("Unavailable debugger action.");
        await ConsoleOperationAsync(DebugOperation, debug: request);
        Ensure(!uncertain && !requiresRefresh && shell != null);
    }

    private async Task WaitForMatrixPauseAsync(DebugCase item)
    {
        var model = DebugPanel.Model;
        for (int i = 0; i < 340; i++)
        {
            if (model.Paused)
            {
                var frame = model.Snapshot!.Frames.FirstOrDefault();
                await File.AppendAllTextAsync(Path.Combine(AppContext.BaseDirectory, "debug-frames.txt"),
                    $"{item.File} paused in {frame?.Path}:{frame?.Line} ({model.Snapshot.Reason})\n");
                if (frame?.Path == (item.FirstFile ?? item.File) && frame.Line == item.Line) return;
                await SendMatrixActionAsync(ContinueAction);
            }
            if (model.Snapshot?.State is "ended" or "error") break;
            await Task.Delay(250);
            ShowShell(await connection!.ReadShellAsync(detail!.Id, shell!));
        }
        throw new TimeoutException("Did not pause in the requested frame.");
    }

    private async Task VerifyMatrixBrowserAsync(DebugCase item)
    {
        var model = DebugPanel.Model;
        await SendMatrixActionAsync(ContinueAction);
        for (int attempt = 0; attempt < 8; attempt++)
        {
            await Task.Delay(250);
            await SendMatrixActionAsync("capture");
            if (model.Snapshot is { Page: "3", Screenshot.Length: > 0 }) break;
        }
        Ensure(model.Snapshot is { Page: "3", Screenshot.Length: > 0 });
        CodeDebugRequest? click = null;
        for (int attempt = 0; attempt < 40 && click == null; attempt++)
        {
            await Task.Delay(100);
            click = DebugPanel.PreviewClick(7, 6);
        }
        Ensure(click is { X: > 8 and < 27, Y: > 8 and < 27 });
        await ConsoleOperationAsync(DebugOperation, debug: click);
        Ensure(model.Snapshot?.Page == "Fixed");
        await CaptureAsync("matrix-click-" + item.File.Replace('/', '-'), ElementTheme.Light);
    }

    private async Task VerifyServerAsync(DebugCase item)
    {
        var model = DebugPanel.Model;
        bool release = item.Runtime == DotNetReleaseRuntime;
        var state = model.Snapshot!;
        Ensure(state.Frames.Any(frame => frame.Path == "server/Program.cs"));
        var variables = (TextBlock)DebugPanel.FindName("Variables");
        var stack = (Expander)DebugPanel.FindName("StackCard");
        var picker = (ComboBox)DebugPanel.FindName("FramePicker");
        Ensure(picker.Items.Count >= 2 && stack.Visibility == Visibility.Visible);
        if (release && state.Variables.Length == 0)
        {
            Ensure(variables.Text.Contains("Release") && variables.Text.Contains("Debug"));
            if (state.Output.Contains("Locals unavailable"))
            {
                await ConsoleOperationAsync(DebugOperation, debug: new("watch") { Expression = "n" });
                Ensure(model.Snapshot?.Watches?.Any(w => w is { Name: "n", Value: "Locals unavailable" }) == true);
            }
        }
        else
        {
            Ensure(variables.Text.Contains("n = 3"));
            await ConsoleOperationAsync(DebugOperation, debug: new("watch") { Expression = "n" });
            Ensure(model.Snapshot?.Watches?.Any(w => w is { Name: "n", Value: "3" }) == true);
        }

        stack.IsExpanded = true;
        picker.SelectedIndex = 1;
        await WaitForDebuggerAsync(s => s.FrameId == state.Frames[1].Id);
        Ensure(model.Location.Contains("server/Program.cs"));
        picker.SelectedIndex = 0;
        await WaitForDebuggerAsync(s => s.FrameId == state.Frames[0].Id);
        Ensure(model.Snapshot!.Output.Split("GAIA Code: Locals unavailable").Length <= 2);
        var scale = Frame.XamlRoot.RasterizationScale;
        AppWindow.ResizeClient(new((int)(1600 * scale), (int)(1080 * scale)));
        await CaptureAsync($"server-{item.Runtime}", release ? ElementTheme.Dark : ElementTheme.Light);
        Ensure(model.Paused && model.Location.Contains("lib/Data.cs") && model.Location.Contains("Line 5"));
        var resumeButton = (Button)DebugPanel.FindName("Resume");
        Ensure(resumeButton.IsEnabled && resumeButton.Visibility == Visibility.Visible);
        InvokeButton(resumeButton);
        var running = await WaitForDebuggerAsync(s => s.State == "running" && s.Output.Contains("Now listening on:"));
        Ensure(running.Output.Replace("\r", "").Split('\n').Any(line => line.Trim() == "3"));
        await CaptureAsync($"server-{item.Runtime}-running", ElementTheme.Dark);
        await ConsoleOperationAsync(DebugOperation, debug: model.Request("stop"));
        Ensure(!model.Active);
        await File.AppendAllTextAsync(Path.Combine(AppContext.BaseDirectory, "debug-frames.txt"),
            $"{item.Runtime}: {state.Frames.Length} frames, {state.Variables.Length} locals, " +
            $"adapter declined: {state.Output.Contains("Locals unavailable")}, watch, switched frames, " +
            "no duplicate warning, output 3, listening, stopped\n");
    }

    private async Task<CodeDebugSnapshot> WaitForDebuggerAsync(Func<CodeDebugSnapshot, bool> arrived)
    {
        for (int i = 0; i < 80; i++)
        {
            if (DebugPanel.Model.Snapshot is { } state)
            {
                if (arrived(state)) return state;
                if (!state.Active) break;
            }
            await Task.Delay(200);
            ShowShell(await connection!.ReadShellAsync(detail!.Id, shell!));
        }
        throw new TimeoutException("The debugger did not report the expected transition.");
    }

    private async Task VerifySteppingAsync()
    {
        var model = DebugPanel.Model;
        var depth = model.Snapshot!.Frames.Length;
        await ConsoleOperationAsync(DebugOperation, debug: model.Request("stepIn"));
        var inner = await WaitForDebuggerAsync(s => s.State == PausedState && s.Frames.Length > depth);
        Ensure(inner.Frames[0].Name.Contains("plusThree") && inner.Line == 3);
        Ensure(inner.Variables.Any(v => v is { Name: "value", Value: "30" }));
        await ConsoleOperationAsync(DebugOperation, debug: model.Request("stepOut"));
        var outer = await WaitForDebuggerAsync(s => s.State == PausedState && s.Frames.Length == depth);
        Ensure(outer.Line is 5 or 6);
        if (outer.Line == 5)
        {
            await ConsoleOperationAsync(DebugOperation, debug: model.Request("next"));
            await WaitForDebuggerAsync(s => s.State == PausedState && s.Line == 6);
        }
        await ConsoleOperationAsync(DebugOperation, debug: model.Request(ContinueAction));
        var result = await WaitForDebuggerAsync(s => s.State == "ended");
        Ensure(result.Output.Contains("33") && result.Frames.Length == 0);
    }

    private async Task VerifyNestedFrameAsync()
    {
        var state = DebugPanel.Model.Snapshot!;
        var payload = state.Variables.Single(v => v.Name == "payload");
        await ConsoleOperationAsync(DebugOperation, debug: new("expand") { Reference = payload.Reference });
        await WaitForDebuggerAsync(s => s.Expanded?.Any(v => v.Name.Contains("count") && v.Value == "3") == true);
        var caller = state.Frames.Single(f => f.Path == NestedFrameScript);
        await ConsoleOperationAsync(DebugOperation, debug: new("frame") { FrameId = caller.Id });
        await WaitForDebuggerAsync(s => s.Variables.Any(v => v is { Name: "outer", Value: "10" }));
        Ensure(DebugPanel.Model.Location.StartsWith(NestedFrameScript, StringComparison.Ordinal));
        await ConsoleOperationAsync(DebugOperation, debug: new("thread") { ThreadId = state.ThreadId });
        await ConsoleOperationAsync(DebugOperation, debug: new("exceptions") { Enabled = true });
        await ConsoleOperationAsync(DebugOperation, debug: new(ContinueAction));
        await WaitForDebuggerAsync(s => s.State == PausedState && s.Exception != null && s.BreakOnExceptions == true);
        await CaptureAsync("matrix-exception", ElementTheme.Light);
    }
}
#endif
