using GaiaCode.Services.WindowsDebug;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace GaiaCode.Views;

public sealed partial class WindowsDebugger
{
    private static IEnumerable<FrameworkElement> Elements(DependencyObject parent)
    {
        if (parent is FrameworkElement element)
            yield return element;

        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            foreach (var child in Elements(VisualTreeHelper.GetChild(parent, i)))
                yield return child;
        }
    }

    private async Task DecideAsync(bool run, bool approve)
    {
        var action = RequestLaunchAsync(run);
        await Task.Delay(500);
        var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(Surface.XamlRoot)
            .SelectMany(p => Elements(p.Child)).OfType<ContentDialog>().Single();

        if (popup.DefaultButton != ContentDialogButton.Close)
            throw new InvalidOperationException("Approval must default to Cancel.");

        if (!approve)
        {
            await Workbench.RenderProofAsync("native-approval", popup);
            popup.Hide();
        }
        else
        {
            var primary = Elements(popup).OfType<Button>().Single(b => b.Name == "PrimaryButton");
            var peer = new ButtonAutomationPeer(primary);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        }

        await action;
    }

    private async Task WaitForAsync(Func<bool> expected)
    {
        for (int i = 0; i < 140; i++)
        {
            if (expected())
                return;

            if (Message.Severity == InfoBarSeverity.Error)
                throw new InvalidOperationException("Debugger operation failed.");

            await Task.Delay(100);
        }

        throw new TimeoutException();
    }

    private static async Task VerifyBuildGuardsAsync(string probe, string adapter)
    {
        // Limit mutation to a temporary copy of this synthetic app's recorded inputs.
        string output = Path.GetDirectoryName(probe)!;
        string destination = Path.Combine(output, $"guard-{Guid.NewGuid():N}");
        Directory.CreateDirectory(destination);
        string[] inputs = ["WinUiProbe.exe", "WinUiProbe.dll", "WinUiProbe.pdb", "WinUiProbe.deps.json",
            "WinUiProbe.runtimeconfig.json", "App.xbf"];
        try
        {
            foreach (string name in inputs)
                File.Copy(Path.Combine(output, name), Path.Combine(destination, name));

            var build = WinUiBuild.Open(Path.Combine(destination, inputs[0]));
            var source = build.Sources.Single(file => file.Name == "App.xaml.cs");
            await using var candidate = new WinUiDebugSession(build, adapter);
            try
            {
                await candidate.ConnectAsync(true, source, []);
                throw new InvalidDataException("Attach requires an owned instance.");
            }
            catch (InvalidOperationException error) when (error.Message.Contains("started here"))
            {
                // No process is available to attach to in this session.
            }

            await File.AppendAllTextAsync(Path.Combine(destination, "App.xbf"), "changed");
            try
            {
                candidate.StartApp();
                throw new InvalidOperationException("A different build was accepted for launch.");
            }
            catch (InvalidDataException error) when (error.Message.Contains("build changed"))
            {
                // Approval cannot be reused after the build changes.
            }

            try
            {
                await candidate.ConnectAsync(false, source, []);
                throw new InvalidOperationException("A different build was accepted for debugging.");
            }
            catch (InvalidDataException error) when (error.Message.Contains("build changed"))
            {
                // Direct debug launch applies the same check.
            }
        }
        finally
        {
            foreach (string name in inputs)
                File.Delete(Path.Combine(destination, name));

            Directory.Delete(destination);
        }
    }

    internal async Task VerifyNativeDebugAsync()
    {
        // The app under test is fixed, has no pairing or network code, and closes itself after 30 seconds.
        string probe = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../../Tests/WinUiProbe/bin/Debug/net10.0-windows10.0.22621.0/win-x64/WinUiProbe.exe"));
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1140, 820));
        AppWindow.Show(false);
        Surface.RequestedTheme = ElementTheme.Light;
        await Workbench.RenderProofAsync("native-open", Surface);
        await OpenBuildAsync(probe);
        await OpenAdapterAsync(Environment.GetEnvironmentVariable("GAIA_NETCOREDBG_ZIP")!);
        UpdateControls();

        await VerifyBuildGuardsAsync(probe, archive!);
        var point = model.Rows.Single(r => r.Text.Contains("window!.Content"));
        await ToggleAsync(point);
        UpdateControls();
        await Workbench.RenderProofAsync("native-ready", Surface);
        await DecideAsync(false, false);
        if (session != null)
            throw new InvalidOperationException("Cancel must not start an app.");

        foreach (var attach in new[] { false, true })
        {
            if (attach)
            {
                Surface.RequestedTheme = ElementTheme.Dark;
                await DecideAsync(true, true);
                await WaitForAsync(() => session?.OwnsRunningApp == true && !session.IsConnected);
                await Task.Delay(1200);
            }

            await DecideAsync(false, true);
            await WaitForAsync(() => point.Current && Locals.Text.Contains("subtotal = 42"));
            await Workbench.RenderProofAsync(attach ? "native-attach" : "native-paused", Surface);
            await StepAsync("next");
            await WaitForAsync(() => model.Rows[point.Number].Current);
            await ToggleAsync(point);
            await StepAsync("continue");
            await StopAsync();
            if (session!.OwnsRunningApp != attach)
                throw new InvalidOperationException("Unexpected app lifetime.");

            if (!attach)
                await ToggleAsync(point);
        }
    }
}
