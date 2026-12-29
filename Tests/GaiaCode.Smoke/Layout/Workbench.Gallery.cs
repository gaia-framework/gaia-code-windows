#if GAIA_SMOKE
using Gaia.Sdk.Code;
using GaiaCode.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    // Two separate QA processes use the same Windows user and a disposable folder.
    // The writer is stopped by Test-DraftRestart.ps1 after the final atomic save.
    internal static async Task TestDraftProcessAsync(Guid run, bool write)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"GAIA-Editor-{run:N}");
        var store = new EditorDraftStore(directory, new UserProtection());
        var scope = EditorScope.Create("https://example.test/api/v1", new string('b', 64))!;
        var files = Enumerable.Range(1, 24)
            .Select(i => new CodeFile($"docs/{i}/README.md", $"# Example {i}", $"revision-{i}"))
            .ToArray();
        if (write)
        {
            foreach (var original in files)
            {
                var key = scope.File("disposable", "qa", original.Path)!;
                var edit = key.Capture(original, $"unsaved {original.Path}", null, DateTimeOffset.UtcNow);
                await store.StoreAsync(key, edit);
            }
            await File.WriteAllTextAsync(Path.Combine(directory, "ready"), "stored");
            await Task.Delay(TimeSpan.FromSeconds(45));
            throw new TimeoutException("The test did not stop the draft writer.");
        }

        foreach (var original in files.Reverse())
        {
            var key = scope.File("disposable", "qa", original.Path)!;
            var draft = await store.ReadAsync(key, DateTimeOffset.UtcNow);
            Ensure(draft != null && draft.Text == $"unsaved {original.Path}" && draft.Matches(original));
            Ensure(!draft!.Matches(original with { Revision = "different" }));
            await store.RemoveAsync(key);
            Ensure(await store.ReadAsync(key, DateTimeOffset.UtcNow) == null);
        }
        Ensure(!await store.HasDraftsAsync(scope));
    }

    private async Task VerifyLayoutAsync()
    {
        await Workbench.VerifyProtectedDraftAsync();
        var file = review.Files.First(f => f.Path == "docs/testing.md");
        Ensure(CanCommentOnFile(file));
        Ensure(FileJump.Visibility == Visibility.Visible);
        Patch.FoldAll(true);
        Patch.Reveal(file);
        Ensure(Patch.RowCount > review.Files.Length);
        await CaptureDialogAsync("windows-comment", () => CommentOnFile(file));

        Ensure(Divider.Visibility == Visibility.Visible);
        SplitDiff.IsChecked = true;
        UpdateDiff();
        Ensure(Patch.SplitCount > 0);
        await CaptureAsync("windows-split", ElementTheme.Dark);
        TrimDiff.IsChecked = true;
        UpdateDiff();
        Ensure(DiffNotice.Visibility == Visibility.Visible);
        SplitDiff.IsChecked = TrimDiff.IsChecked = false;
        UpdateDiff();
        ResizeSplit(-10000);
        await CaptureAsync("windows-resized", ElementTheme.Dark);
        Ensure(Math.Abs(Thread.ActualWidth - 390) < 2);
        ResetSplit();
        Workspace.IsPaneOpen = false;
        await CaptureAsync("windows-collapsed", ElementTheme.Light);
        Ensure(OpenSessions.Visibility == Visibility.Visible);
        expanded = true;
        LayoutPanes();
        await CaptureAsync("windows-full", ElementTheme.Dark);
        Ensure(PaneSessions.Visibility == Visibility.Visible && Thread.Visibility == Visibility.Collapsed);

        expanded = false;
        Workspace.IsPaneOpen = true;
        LayoutPanes();
        await CaptureAsync("windows-wide-light", ElementTheme.Light);
        Ensure(OpenSessions.Visibility == Visibility.Collapsed && Thread.Visibility == Visibility.Visible);
        Frame.RequestedTheme = ElementTheme.Dark;
    }

    private static void InvokeButton(Button button)
    {
        Ensure(button.IsEnabled);
        var peer = new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
    }

    private async Task CaptureDialogAsync(string name, Action open, Action<ContentDialog>? fill = null,
        Func<ContentDialog, Task>? inspect = null)
    {
        static ContentDialog? Find(DependencyObject? element)
        {
            if (element is ContentDialog dialog) return dialog;
            if (element == null) return null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
                if (Find(VisualTreeHelper.GetChild(element, i)) is { } child) return child;

            return null;
        }

        open();
        for (int i = 0; i < 60; i++)
        {
            await Task.Delay(100);
            var dialog = VisualTreeHelper.GetOpenPopupsForXamlRoot(Frame.XamlRoot)
                .Select(popup => Find(popup.Child)).FirstOrDefault(item => item != null);
            if (dialog == null) continue;
            if (fill == null)
            {
                try
                {
                    await RenderProofAsync(name, dialog);
                    if (inspect != null) await inspect(dialog);
                }
                finally
                {
                    dialog.Hide();
                }
            }
            else
            {
                fill(dialog);
                await Task.Delay(100);
                Ensure(dialog.IsPrimaryButtonEnabled);
                static Button? Primary(DependencyObject node)
                {
                    if (node is Button { Name: "PrimaryButton" } control) return control;
                    for (int n = 0; n < VisualTreeHelper.GetChildrenCount(node); n++)
                        if (Primary(VisualTreeHelper.GetChild(node, n)) is { } match) return match;
                    return null;
                }

                var primary = Primary(dialog) ?? throw new InvalidOperationException(name);
                InvokeButton(primary);
            }
            for (int j = 0; j < 40 && (busy || dialog.IsLoaded); j++)
                await Task.Delay(100);
            return;
        }
        throw new TimeoutException(name);
    }

    // Opt-in fixture: src/checkout.js computes total = subtotal - discount
    // with subtotal set to 30 on line one and a breakpoint on line three.
    private async Task CheckLiveBreakpointAsync()
    {
        await ConsoleOperationAsync("open");
        try
        {
            Ensure(shell?.Dap == true);
            DebuggerToggle.IsChecked = true;
            UpdateTerminal();
            var model = DebugPanel.Model;
            model.Runtime = "node";
            model.Script = "src/checkout.js";
            model.Lines = "3";
            async Task WaitForLineAsync(int line)
            {
                for (int i = 0; i < 60; i++)
                {
                    if (model.Paused)
                    {
                        if (model.Snapshot?.Line == line || model.Snapshot?.Frames.FirstOrDefault()?.Line == line)
                            return;
                        if (model.Snapshot?.Reason == "entry")
                            await ConsoleOperationAsync(DebugOperation, debug: model.Request("continue"));
                    }
                    await Task.Delay(250);
                    ShowShell(await connection!.ReadShellAsync(detail!.Id, shell!));
                }
                throw new TimeoutException();
            }

            var start = model.Request("start") ?? throw new InvalidOperationException();
            await ConsoleOperationAsync(DebugOperation, debug: start);
            await WaitForLineAsync(3);
            Ensure(model.Variables.Contains("subtotal = 30", StringComparison.Ordinal));
            await CaptureAsync("windows-dap", ElementTheme.Dark);
            await ConsoleOperationAsync(DebugOperation, debug: model.Request("next"));
            await WaitForLineAsync(4);
            Ensure(model.Variables.Contains("total = 25", StringComparison.Ordinal));
            await ConsoleOperationAsync(DebugOperation, debug: model.Request("stop"));
            Ensure(!model.Active);
        }
        finally
        {
            if (shell != null) await ConsoleOperationAsync("close");
        }
    }
}
#endif
