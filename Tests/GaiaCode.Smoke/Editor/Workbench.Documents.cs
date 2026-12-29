#if GAIA_SMOKE
using Microsoft.UI.Xaml;
using Windows.ApplicationModel.DataTransfer;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string StatusPath = "docs/status.html";

    private const string GuidePath = "docs/guide.md";

    private async Task VerifyCopyAsync(string expected, Microsoft.UI.Xaml.Controls.Button? button = null)
    {
        var prior = copyPage;
        DataPackage? captured = null;
        ClipboardContentOptions? settings = null;
        copyPage = (data, options) =>
        {
            captured = data;
            settings = options;
            return true;
        };
        try
        {
            InvokeButton(button ?? CopyDocument);
            for (var i = 0; i < 20 && captured == null; i++) await Task.Delay(50);
            Ensure(captured != null && settings is { IsRoamable: false, IsAllowedInHistory: false });
            Ensure((await captured!.GetView().GetTextAsync()).ReplaceLineEndings("\n") ==
                expected.ReplaceLineEndings("\n"));
        }
        finally { copyPage = prior; }
    }

    private async Task VerifyDocumentPreviewAsync()
    {
        Ensure(pairedEndpoint == "http://127.0.0.1:24794/api/v1" &&
            detail is { TargetId: "example", Repository: "Windows smoke fixtures" });
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1570, 900));
        AppWindow.Show(false);
        Frame.RequestedTheme = ElementTheme.Dark;
        SetBusy(true);
        View.SelectedItem = FilesTab;
        DisplayPanel();
        await LoadFilesAsync();
        FilePanel.IsPaneOpen = false;
        SetBusy(false);
        await SwitchDocumentAsync(GuidePath);
        Ensure(opened?.Path == GuidePath && PreviewPage.Visibility == Visibility.Visible);
        await PreviewPage.CaptureAsync("preview-markdown");
        await VerifyCopyAsync(opened!.Content);

        ToggleDocument(this, new RoutedEventArgs());
        Ensure(SourcePanel.Visibility == Visibility.Visible && Source.Text.Contains("# Release readiness"));
        var original = opened.Content;
        Source.Text += "\rUnpublished edit";
        MeasureEdit();
        Ensure(dirty && CanSwitchFile);
        await SwitchDocumentAsync(opened.Path);
        Ensure(dirty && Source.Text.EndsWith("Unpublished edit"));
        await CaptureAsync("preview-source", ElementTheme.Dark);
        await VerifyCopyAsync(original + "\nUnpublished edit");
        await SetDocumentModeAsync(true);
        await PreviewPage.CaptureAsync("preview-unsaved");
        await PreviewPage.ClickGuideLinkAsync();
        for (int i = 0; i < 260 && (opened?.Path != StatusPath || busy); i++) await Task.Delay(100);
        Ensure(opened?.Path == StatusPath && !dirty && FileTabs.TabItems.Count == 2);
        Ensure(protectedTabs.Contains(GuidePath));
        await PreviewPage.CaptureAsync("preview-html");
        await VerifyCopyAsync(opened!.Content);

        AppWindow.ResizeClient(new(380, 500));
        Frame.RequestedTheme = ElementTheme.Light;
        await Task.Delay(450);
        await PreviewPage.CaptureAsync("preview-html-narrow");
        Ensure(CopyDocument.TransformToVisual(Editor).TransformPoint(default).X + CopyDocument.ActualWidth <= Editor.ActualWidth + 1);
        FileTabs.SelectedItem = documents[GuidePath];
        for (int i = 0; i < 100 && busy; i++) await Task.Delay(100);
        Ensure(opened?.Path == GuidePath && dirty && Source.Text.EndsWith("Unpublished edit"));
        Ensure(SourcePanel.Visibility == Visibility.Visible && !protectedTabs.Contains(GuidePath));
        await CaptureAsync("preview-tabs", ElementTheme.Light);
        await SetDocumentModeAsync(true);
        await PreviewPage.CaptureAsync("preview-markdown-narrow");
        await VerifyCopyAsync(original + "\nUnpublished edit");
        await SetDocumentModeAsync(false);
        Source.Text = original;
        MeasureEdit();
        Ensure(!dirty);
    }

    private async Task VerifyManyDocumentsAsync()
    {
        Ensure(pairedEndpoint == "http://127.0.0.1:24794/api/v1" &&
            detail is { TargetId: "example", Repository: "Windows smoke fixtures" });
        string[] files =
        [
            GuidePath, "docs/style.css", StatusPath, "lib/Data.cs", "lib/Data.csproj",
            "project/Program.cs", "run/node/demo.js", "run/python/demo.py", "server/Program.cs",
            "server/Server.csproj", "src/checkout.js", "docs/testing.md"
        ];
        var (originals, edits) = await EditDocumentsAsync(files);
        Ensure(FileTabs.TabItems.Count == files.Length && protectedTabs.Count == files.Length - 1);
        Ensure(AllDocuments.Visibility == Visibility.Visible && AllDocuments.IsEnabled);
        Ensure(await HasInactiveDraftsAsync());
        InvokeButton(AllDocuments);
        await Task.Delay(500);
        Ensure(DocumentPicker.IsOpen && DocumentResults.Items.Count == files.Length);
        FindDocument.Text = "PROGRAM.cs";
        await Task.Delay(300);
        Ensure(DocumentResults.Items.Count == 2);
        // Include a theme surface when capturing the transparent flyout content on its own.
        DocumentPickerPanel.Background = Frame.Background;
        await RenderProofAsync("preview-open-documents", DocumentPickerPanel, popup: true);
        FindDocument.Text = "server/program.cs";
        await Task.Delay(180);
        Ensure(DocumentResults.Items.Count == 1);
        await OpenMatchAsync((Models.OpenDocument)DocumentResults.Items[0]);
        Ensure(opened?.Path == "server/Program.cs" && dirty && EditedText() == edits[opened.Path]);

        const string saved = "docs/testing.md";
        await SwitchDocumentAsync(saved);
        Ensure(dirty && EditedText() == edits[saved]);
        await GuardedAsync(SaveFileAsync);
        try
        {
            Ensure(!dirty && opened?.Content == edits[saved] && documents.Count == files.Length);
            Ensure(protectedTabs.Count == files.Length - 1);
            await CaptureAsync("preview-many-compact", ElementTheme.Light);
        }
        finally
        {
            if (opened is { Path: saved } && opened.Content == edits[saved])
            {
                Source.Text = originals[saved];
                MeasureEdit();
                await GuardedAsync(SaveFileAsync);
            }
        }

        Ensure(!dirty && opened?.Content == originals[saved]);
        AppWindow.ResizeClient(new(1380, 840));
        Frame.RequestedTheme = ElementTheme.Dark;
        await Task.Delay(450);
        await SwitchDocumentAsync(GuidePath);
        Ensure(PreviewPage.Visibility == Visibility.Visible && dirty);
        await PreviewPage.CaptureAsync("preview-recovered-markdown");
        await SwitchDocumentAsync(StatusPath);
        Ensure(SourcePanel.Visibility == Visibility.Visible && dirty);
        await ToggleDocumentAsync();
        await PreviewPage.CaptureAsync("preview-draft-styles");

        await RestoreDocumentsAsync(files, edits, originals);

        Ensure(documents.Count == files.Length && protectedTabs.Count == 0);
        Ensure(!await HasInactiveDraftsAsync());
        await CaptureAsync("preview-many-wide", ElementTheme.Dark);

        if (Paths.Items.Contains("docs/setup.mdx"))
        {
            await SwitchDocumentAsync("docs/setup.mdx");
            Ensure(PreviewPage.Visibility == Visibility.Visible && documents.Count == files.Length + 1);
            await PreviewPage.CaptureAsync("preview-static-mdx");
        }
    }

    private async Task<(Dictionary<string, string> Originals, Dictionary<string, string> Edits)> EditDocumentsAsync(string[] files)
    {
        var originals = new Dictionary<string, string>();
        var edits = new Dictionary<string, string>();
        foreach (var path in files)
        {
            await SwitchDocumentAsync(path);
            Ensure(opened?.Path == path && !dirty);
            if (PreviewPage.Visibility == Visibility.Visible) await ToggleDocumentAsync();
            var original = opened!.Content;
            var suffix = path == "docs/style.css" ? "h1 { color:#ac3275 }" : $"Unsaved in {path}";
            originals.Add(path, original);
            Source.Text = original + "\n" + suffix + "\n";
            MeasureEdit();
            edits.Add(path, EditedText());
            Ensure(dirty && CanSwitchFile && !documents[path].IsClosable);
            if (path == GuidePath) await ToggleDocumentAsync();
        }
        return (originals, edits);
    }

    private async Task RestoreDocumentsAsync(string[] files, Dictionary<string, string> edits, Dictionary<string, string> originals)
    {
        foreach (var path in files.SkipLast(1).Reverse())
        {
            await SwitchDocumentAsync(path);
            Ensure(dirty && opened?.Path == path && EditedText() == edits[path]);
            if (PreviewPage.Visibility == Visibility.Visible) await ToggleDocumentAsync();
            Source.Text = originals[path];
            MeasureEdit();
            Ensure(!dirty && documents[path].IsClosable);
        }
    }

    private async Task VerifyDocumentRendererAsync()
    {
        var view = PreviewPage.RendererForTest;
        Ensure(view != null);
        AppWindow.ResizeClient(new(1550, 950));
        Frame.RequestedTheme = ElementTheme.Dark;
        await Task.Delay(450);
        await SwitchDocumentAsync("docs/workshop.md");
        await PreviewPage.CaptureAsync("render-workshop-dark");
        await PreviewPage.ClickGuideLinkAsync(66, 72);
        await PreviewPage.CaptureAsync("render-workshop-anchor");
        await ToggleDocumentAsync();
        await ToggleDocumentAsync();
        await PreviewPage.CaptureAsync("render-workshop-reset");
        await PreviewPage.ClickGuideLinkAsync(174, 72);
        for (int i = 0; i < 150 && (opened?.Path != "docs/report.html" || busy); i++)
            await Task.Delay(100);
        Ensure(opened?.Path == "docs/report.html" && PreviewPage.Visibility == Visibility.Visible);
        await PreviewPage.CaptureAsync("render-report-anchor");
        await SetDocumentModeAsync(true);
        await PreviewPage.CaptureAsync("render-report-top");
        await PreviewPage.ClickGuideLinkAsync(60, 88);
        await PreviewPage.CaptureAsync("render-report-inpage");
        await PreviewPage.ClickGuideLinkAsync(162, 67);
        for (int i = 0; i < 150 && (opened?.Path != "docs/workshop.md" || busy); i++)
            await Task.Delay(100);
        Ensure(opened?.Path == "docs/workshop.md" && PreviewPage.Visibility == Visibility.Visible);
        await PreviewPage.CaptureAsync("render-workshop-fragment");
        AppWindow.ResizeClient(new(355, 545));
        Frame.RequestedTheme = ElementTheme.Light;
        await Task.Delay(400);
        await PreviewPage.CaptureAsync("render-workshop-compact");
        AppWindow.ResizeClient(new(1280, 870));
        await Task.Delay(400);
        await PreviewPage.CaptureAsync("render-workshop-light");
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        await SwitchDocumentAsync("docs/large.md");
        var renderTime = elapsed.ElapsedMilliseconds;
        Ensure(opened is { Path: "docs/large.md", Content.Length: > 180000 });
        await PreviewPage.CaptureAsync("render-large");
        Ensure(PreviewPage.RendererForTest == view);
        await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, "render-profile.txt"),
            $"Prepared {opened!.Content.Length} source characters in {renderTime} ms including file load. " +
            "Reused one isolated WebView2 across file, theme and source switches.");
    }
}
#endif
