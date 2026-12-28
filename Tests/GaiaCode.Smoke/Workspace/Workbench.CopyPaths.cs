#if GAIA_SMOKE
using Gaia.Sdk.Code;
using GaiaCode.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private sealed partial class ToolsFixture
    {
        public void UseAnswer(string message)
        {
            Update = task with { Message = message, History = [new(task.Title, message, task.Model)] };
        }
    }

    internal async Task VerifyCopyPathsAsync()
    {
        const string first = "const gap = 8;\r\n  layout(gap);";
        const string second = "npm test";
        const string reply = $"Use this layout.\r\n\r\n```js\r\n{first}\r\n```\r\n\r\n" +
            $"Then run the tests.\n\n~~~sh\n{second}\n~~~\n";

        using var fixture = new ToolsFixture();
        fixture.UseAnswer(reply);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1380, 820));
        AppWindow.Show(false);
        await GuardedAsync(() => ConnectAsync(fixture.Start(), "fixture"));
        timer.Stop();

        try
        {
            Ensure(CopyDocumentPath.Visibility == Visibility.Collapsed);
            requestedPane = paneOpen = true;
            LayoutPanes();
            const string original = "src/main.js";
            const string renamed = "client/週次 report + #1%/main.js";
            var file = review.Files.Single(item => item.Path == original);
            var moved = new CodeDiffFile(renamed, $"old/main.js → {renamed}", "R", 0, 0, []);
            var unknown = new CodeDiffFile("", "Patch without a path", "", 0, 0, []);
            Patch.LoadFiles([file, moved, unknown], null, allowComment: _ => true);
            await CaptureAsync("paths-diff", ElementTheme.Dark);

            var snippets = Descendants<CopyTextButton>(Summary).ToArray();
            Ensure(snippets.Length == 2 && SummaryActions.Answer == reply);
            await VerifyCopyButtonAsync(snippets[0], first, code: true);
            Ensure(AutomationProperties.GetItemStatus(snippets[1]) == "");
            await CaptureAsync("snippet-copied", ElementTheme.Dark);
            await VerifyCopyButtonAsync(snippets[1], second, code: true);
            Ensure(Summary.Text == reply && SummaryActions.Answer == reply);

            CopyTextButton Header(string path) => Descendants<CopyTextButton>(Patch)
                .Single(button => button.DataContext is HeaderRow row && row.File.Path == path);

            Ensure(Header("").Visibility == Visibility.Collapsed);
            await VerifyCopyButtonAsync(Header(renamed), renamed);
            Ensure(AutomationProperties.GetItemStatus(Header(original)) == "");
            await CaptureAsync("paths-rename-copied", ElementTheme.Dark);

            Patch.FoldAll(true);
            var scale = Frame.XamlRoot.RasterizationScale;
            AppWindow.ResizeClient(new((int)(370 * scale), (int)(625 * scale)));
            await CaptureAsync("paths-folded", ElementTheme.Light);
            Ensure(Patch.RowCount == 3);
            await VerifyCopyButtonAsync(Header(original), original);
            Ensure(Patch.RowCount == 3);

            await GuardedAsync(async () =>
            {
                View.SelectedItem = FilesTab;
                DisplayPanel();
                await ReadFileAsync(original);
            });

            FilePanel.IsPaneOpen = false;
            Ensure(opened?.Path == original);
            await VerifyCopyButtonAsync(CopyDocumentPath, original);
            await SwitchDocumentAsync(renamed);
            Ensure(opened?.Path == renamed && FileTabs.TabItems.Count == 2);
            Ensure(AutomationProperties.GetItemStatus(CopyDocumentPath) == "");
            await VerifyCopyButtonAsync(CopyDocumentPath, renamed);
            await CaptureAsync("paths-tabs", ElementTheme.Light);
            await CloseDocumentAsync(documents[renamed]);
            Ensure(opened?.Path == original && FileTabs.TabItems.Count == 1);
            Ensure(AutomationProperties.GetItemStatus(CopyDocumentPath) == "");

            var saved = opened!.Content;
            Source.Text = saved + "\n// Local edit";
            MeasureEdit();
            await CaptureAsync("paths-editor", ElementTheme.Light);
            Ensure(dirty && Save.IsEnabled);
            await VerifyCopyButtonAsync(CopyDocumentPath, original, failFirst: true);
            await CaptureAsync("paths-editor-copied", ElementTheme.Light);
            Ensure(dirty && Save.IsEnabled && fixture.Saves == 0);
            await VerifyCopyAsync(EditedText());
            await AwaitVoiceAsync(() => AutomationProperties.GetItemStatus(CopyDocumentPath) == "",
                "Copy feedback clears");
            Ensure(AutomationProperties.GetName(CopyDocumentPath) == "Copy path");

            Source.Text = saved;
            MeasureEdit();
            await CloseDocumentAsync(documents[original]);
            Ensure(opened == null && CopyDocumentPath.Visibility == Visibility.Collapsed);

            requestedPane = paneOpen = false;
            LayoutPanes();
            await CaptureAsync("snippet-light", ElementTheme.Light);
            await VerifyCopyButtonAsync(snippets[1], second, code: true);

            const string incomplete = "~~~py\nprint('partial')";
            Summary.Text = incomplete;
            await CaptureAsync("snippet-incomplete", ElementTheme.Light);
            Ensure(!Descendants<CopyTextButton>(Summary).Any());
            Ensure(Descendants<TextBlock>(Summary).Any(line => line.Text == incomplete));
        }
        finally
        {
            await DisconnectAsync();
        }
    }

    private async Task VerifyCopyButtonAsync(CopyTextButton button, string expected, bool failFirst = false,
        bool code = false)
    {
        Ensure(button.IsLoaded && button.Visibility == Visibility.Visible);
        FrameworkElement panel = code ? Summary : Body;
        var point = button.TransformToVisual(panel).TransformPoint(default);
        Ensure(point.X >= 0 && point.X + button.ActualWidth <= panel.ActualWidth + 1);
        Ensure(AutomationProperties.GetName(button) == (code ? "Copy code" : "Copy path"));
        Ensure(AutomationProperties.GetHelpText(button) == (code ? "Copy only this code block" : expected));

        // Intercept the clipboard operation so this test cannot disturb the user's clipboard.
        var previous = button.Copy;
        DataPackage? captured = null;
        ClipboardContentOptions? settings = null;
        button.Copy = (data, options) =>
        {
            captured = data;
            settings = options;
            return !failFirst;
        };

        try
        {
            if (failFirst)
            {
                InvokeButton(button);
                await AwaitVoiceAsync(() => captured != null, "Clipboard rejection");
                Ensure(AutomationProperties.GetItemStatus(button).Contains("unavailable"));
                Ensure(button.IsEnabled);
                captured = null;
                failFirst = false;
            }

            InvokeButton(button);
            await AwaitVoiceAsync(() => captured != null, code ? "Snippet" : "Repository path");
            Ensure(settings is { IsRoamable: false, IsAllowedInHistory: false });
            Ensure(await captured!.GetView().GetTextAsync() == expected);
            Ensure(AutomationProperties.GetItemStatus(button) == (code ? "Code copied" : "Path copied"));
            Ensure(button.Content is FontIcon { Glyph: "\uE73E" });
        }
        finally
        {
            button.Copy = previous;
        }
    }
}
#endif
