using Gaia.Sdk.Code;
using GaiaCode.Services.WindowsDebug;
using GaiaCode.Models;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Debugging;

public sealed class WindowsDebugTests
{
    [Theory]
    [InlineData("browser", "index.html", "src/App.tsx")]
    [InlineData("dotnet", "App.csproj", "Views/MainWindow.xaml.cs")]
    public void LaunchAndPauseCanUseDifferentSources(string runtime, string entry, string file)
    {
        var adapter = new CodeDebugAdapter(runtime, runtime, [Path.GetExtension(entry)], [], ["run"]);
        var model = new DebuggerViewModel();
        var shell = new CodeShell("lease", "revision", 1, "") { Dap = true, Adapters = [adapter] };
        model.Bind(shell, new DebugLaunch(runtime, entry, "run", "4", file));
        Assert.Equal(entry, model.Request("start")!.Path);
        Assert.Equal(file, model.Request("start")!.BreakpointPath);

        model.InitialFile = "../unapproved.cs";
        Assert.Null(model.Request("start"));
        model.InitialFile = file;
        model.Update(new("paused", runtime, entry, "", [], [new("Render", file, 4, 1)], [])
        {
            FrameId = 1,
            Points = [new(file, 4)]
        });

        Assert.Contains(file, model.Location);
        Assert.Contains("Line 4", model.Location);
        var update = model.Request("breakpoints");
        Assert.Equal(file, update!.Path);
        Assert.Equal([4], update.Lines!);
    }

    [Theory]
    [InlineData(@"\\unapproved.invalid\project\bin\Debug\App.exe")]
    [InlineData(@"..\App.exe")]
    [InlineData(@"C:\folder\App.exe:stream")]
    public void RejectsNonLocalAndAlternateFilePathsWithoutOpeningThem(string path)
    {
        Assert.Throws<InvalidDataException>(() => WinUiBuild.Open(path));
    }

    [Fact]
    public void CrossFileBreakpointsTrackTheSelectedFileAcrossPollingAndRestart()
    {
        var model = new DebuggerViewModel();
        var adapter = new CodeDebugAdapter("browser", "Browser", [".html"], ["conditional"], ["run"]);
        var shell = new CodeShell("lease", "revision", 1, "") { Dap = true, Adapters = [adapter] };
        var first = new CodeDebugSnapshot("running", "browser", "index.html", "", [], [], [])
        {
            Points = [new("src/App.tsx", 4)]
        };
        model.Bind(shell, new DebugLaunch("browser", "index.html", "run", "4", "src/App.tsx"));
        model.Update(first);
        model.LoadBreakpoints("src/Other.tsx");
        model.Lines = "12";

        model.Update(first with { Points = [new("src/App.tsx", 5)] });
        Assert.Equal("12", model.Lines);
        model.Update(first with { Points = [new("src/Other.tsx", 14, "n == 1")] });
        Assert.Equal("14", model.Lines);
        Assert.Equal("n == 1", model.Conditions);
        model.Update(first with { State = "ended", Points = [] });
        var next = model.Request("start");
        Assert.Equal("src/Other.tsx", next!.BreakpointPath);
        Assert.Equal([14], next.Lines!);
    }

    [Fact]
    public void ModifiedAdapterArchiveIsRejected()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "Wrong archive");
            Assert.Throws<InvalidDataException>(() => NetCoreAdapter.Verify(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
