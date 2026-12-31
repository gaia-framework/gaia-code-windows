using Gaia.Sdk.Code;
using GaiaCode.Models;
using Gaia.Sdk.Core;
using GaiaCode.Services;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Net;
using Windows.ApplicationModel.DataTransfer;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private Func<DataPackage, ClipboardContentOptions, bool> copyPage = Clipboard.SetContentWithOptions;
    private readonly Dictionary<string, TabViewItem> documents = new(StringComparer.Ordinal);
    private readonly HashSet<string> sourceMode = new(StringComparer.Ordinal);
    private readonly HashSet<string> protectedTabs = new(StringComparer.Ordinal);
    private bool selectingDocument;

    private bool CanSwitchFile => !dirty || (CurrentDraft != null && mergeDraft == null && !stale);

    private void ClearDocuments()
    {
        PreviewPage.Clear();
        DocumentPicker.Hide();
        DocumentResults.ItemsSource = null;
        FindDocument.Text = "";
        CopyDocumentPath.TextToCopy = null;
        PreviewPage.Visibility = FileTabs.Visibility = AllDocuments.Visibility = Visibility.Collapsed;
        SourcePanel.Visibility = Visibility.Visible;
        documents.Clear();
        protectedTabs.Clear();
        sourceMode.Clear();
        FileTabs.TabItems.Clear();
    }

    private void SelectDocument(string path)
    {
        selectingDocument = true;
        try
        {
            if (!documents.TryGetValue(path, out var tab))
            {
                tab = new TabViewItem
                {
                    Tag = path,
                    Header = Path.GetFileName(path),
                    IconSource = new FontIconSource { Glyph = "\uE8A5" }
                };
                ToolTipService.SetToolTip(tab, path);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tab, path);
                documents.Add(path, tab);
                FileTabs.TabItems.Add(tab);
            }
            FileTabs.SelectedItem = tab;
            FileTabs.Visibility = Visibility.Visible;
            AllDocuments.Visibility = Show(documents.Count > 1);
        }
        finally { selectingDocument = false; }
    }

    private void UpdateDocumentControls(bool available)
    {
        FileTabs.IsEnabled = AllDocuments.IsEnabled = available && CanSwitchFile;
        CopyDocumentPath.TextToCopy = opened?.Path;
        CopyDocumentPath.IsEnabled = available;

        TogglePreview.Visibility = Show(opened != null && DocumentPreview.Supports(opened.Path));
        CopyDocument.Visibility = Show(opened != null);
        RunFile.Visibility = Show(SupportsShell && LiveAppViewModel.IsHtml(opened?.Path));
        RunFile.IsEnabled = available && !dirty && !stale && !sending;
        TogglePreview.IsEnabled = available;
        ShowFileChanges.Visibility = Show(opened != null && review.Files.Any(file => file.Path == opened.Path));
        ShowFileChanges.IsEnabled = available && !dirty;
        if (opened != null && documents.TryGetValue(opened.Path, out var tab))
        {
            tab.Header = Path.GetFileName(opened.Path) + (dirty ? " •" : "");
            tab.IsClosable = !dirty;
        }
    }

    private void OpenDocumentPicker(object _, object __)
    {
        DocumentPickerPanel.Width = Math.Clamp(Frame.ActualWidth - 84, 180, 360);
        DocumentResults.MaxHeight = Math.Clamp(Frame.ActualHeight - 210, 92, 420);
        FindDocument.Text = "";
        ShowMatchingDocuments();
    }

    private void SearchDocuments(object sender, TextChangedEventArgs args)
    {
        if (DocumentPicker.IsOpen) ShowMatchingDocuments();
    }

    private void ShowMatchingDocuments()
    {
        var entries = documents.Keys.Select(path =>
            new OpenDocument(path, path == opened?.Path ? dirty : protectedTabs.Contains(path)));
        var matches = OpenDocument.Search(entries, FindDocument.Text);
        DocumentCount.Text = matches.Length switch
        {
            0 => "No matching files",
            _ when matches.Length != documents.Count => $"{matches.Length} of {documents.Count} open files",
            1 => "1 open file",
            _ => $"{matches.Length} open files"
        };
        DocumentResults.ItemsSource = matches;
        DocumentResults.SelectedItem = matches.FirstOrDefault(item => item.Path == opened?.Path);
    }

    private async void OpenDocumentResult(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is OpenDocument entry) await OpenMatchAsync(entry);
    }

    private async void OpenSingleMatch(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs args)
    {
        if (args.Key != Windows.System.VirtualKey.Enter || DocumentResults.Items.Count != 1 ||
            DocumentResults.Items[0] is not OpenDocument entry) return;

        args.Handled = true;
        await OpenMatchAsync(entry);
    }

    private async Task OpenMatchAsync(OpenDocument entry)
    {
        DocumentPicker.Hide();
        if (busy || !CanSwitchFile || requiresRefresh || !Interactive || !documents.ContainsKey(entry.Path)) return;

        if (opened?.Path != entry.Path) await SwitchDocumentAsync(entry.Path);
    }

    private async void ChooseDocument(object sender, SelectionChangedEventArgs args)
    {
        if (selectingDocument || busy || FileTabs.SelectedItem is not TabViewItem { Tag: string path } ||
            opened?.Path == path || !CanSwitchFile) return;
        await SwitchDocumentAsync(path);
    }

    private void FollowDocumentLink(DocumentLink link)
    {
        if (!busy && CanSwitchFile && !requiresRefresh && Interactive)
            Observe(SwitchDocumentAsync(link.Path, link.Fragment), "Couldn’t open the linked file.");
    }

    private async Task SwitchDocumentAsync(string path, string? fragment = null)
    {
        // A relative link can resolve to this document. Reloading it here would discard
        // the edit before its protected copy finishes writing.
        if (opened?.Path == path) return;

        await GuardedAsync(async () =>
        {
            if (!await RestoreFileAsync(path, fragment)) await LoadFilesAsync();
        });
        if (opened == null) return;
        SelectDocument(opened.Path);
        settingPaths = true;
        try { Paths.SelectedItem = Paths.Items.Contains(opened.Path) ? opened.Path : null; }
        finally { settingPaths = false; }
    }

    private async void CloseDocument(TabView sender, TabViewTabCloseRequestedEventArgs args) =>
        await CloseDocumentAsync(args.Tab);

    private async Task CloseDocumentAsync(TabViewItem tab)
    {
        var sender = FileTabs;
        if (busy || tab.Tag is not string path || !tab.IsClosable) return;
        if (path == opened?.Path && !await LeaveActiveDocumentAsync(tab)) return;
        documents.Remove(path);
        sourceMode.Remove(path);
        sender.TabItems.Remove(tab);
        if (DocumentPreview.Supports(path) && !documents.Keys.Any(DocumentPreview.Supports))
            PreviewPage.Clear();
        FileTabs.Visibility = Show(documents.Count > 0);
        AllDocuments.Visibility = Show(documents.Count > 1);
    }

    private async Task<bool> LeaveActiveDocumentAsync(TabViewItem tab)
    {
        if (FileTabs.TabItems.Count > 1)
        {
            var index = FileTabs.TabItems.IndexOf(tab);
            if (index < 0) return false;
            var adjacent = index + 1 < FileTabs.TabItems.Count ? index + 1 : index - 1;
            if (FileTabs.TabItems[adjacent] is not TabViewItem { Tag: string other }) return false;
            await SwitchDocumentAsync(other);
            return opened?.Path == other;
        }

        opened = null;
        Source.Text = FileStatus.Text = "";
        Paths.SelectedItem = null;
        Paths.PlaceholderText = "Select a workspace file";
        ToolTipService.SetToolTip(Paths, null);
        await SetDocumentModeAsync(false);
        UpdateControls();
        return true;
    }

    private async void ToggleDocument(object sender, RoutedEventArgs args)
        => await ToggleDocumentAsync();

    private void PreviewThemeChanged(FrameworkElement _, object __)
    {
        // Markdown adopts the app theme. Authored HTML retains its own styles.
        if (!closed && !busy && opened != null && PreviewPage.Visibility == Visibility.Visible &&
            !DocumentPreview.IsHtml(opened.Path))
            Observe(SetDocumentModeAsync(true), "Couldn’t update the document preview.");
    }

    private async Task ToggleDocumentAsync()
    {
        if (opened == null || busy) return;
        bool preview = PreviewPage.Visibility != Visibility.Visible;
        if (preview) sourceMode.Remove(opened.Path);
        else sourceMode.Add(opened.Path);
        await SetDocumentModeAsync(preview);
        if (!preview) Source.Focus(FocusState.Programmatic);
    }

    private async Task SetDocumentModeAsync(bool preview, string? fragment = null)
    {
        var current = preview && opened is { } file && DocumentPreview.Supports(file.Path) ? file : null;
        SourcePanel.Visibility = Show(current == null);
        PreviewPage.Visibility = Show(current != null);
        TogglePreview.Content = current == null ? "Preview" : "View source";
        if (current == null || detail is not { } session || connection is not { } peer)
        {
            PreviewPage.Reset();
            if (opened != null) UpdateEditorStatus();
            return;
        }

        var runnable = SupportsShell && LiveAppViewModel.IsHtml(current.Path);
        FileStatus.Text = (dirty, runnable) switch
        {
            (true, _) => "Preview of unsaved changes",
            (_, true) => "Static preview · Choose Run app for JavaScript.",
            _ => "Static preview · Scripts and network off"
        };
        await PreviewPage.ShowAsync(current.Path, EditedText(),
            (path, token) => ReadDocumentStyleAsync(session, peer, current, path, token), fragment);
    }

    private async Task<string?> ReadDocumentStyleAsync(CodeSession session, CodeConnection peer, CodeFile current,
        string path, CancellationToken token)
    {
        bool Relevant() => session == detail && peer == connection && !closed && current == opened &&
            peer.ExpiresAt > DateTimeOffset.UtcNow;
        if (!Relevant() || !Interactive || stale || requiresRefresh) return null;
        try
        {
            var css = await peer.ReadAsync(session.Id, path, token);
            if (!Relevant()) return null;
            if (protectedTabs.Contains(path) && AccountScope?.File(session.Id, session.TargetId, path) is { } key)
            {
                var draft = await drafts.ReadAsync(key, DateTimeOffset.UtcNow);
                if (!Relevant()) return null;
                if (draft?.Matches(css) is true) return draft.Text;
            }
            return css.Content;
        }
        catch (GaiaApiException e) when (e.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity)
        {
            return null;
        }
    }

    private void ReviewDocument(object sender, RoutedEventArgs args)
    {
        if (dirty || busy || opened == null) return;
        var file = review.Files.FirstOrDefault(file => file.Path == opened.Path);
        if (file == null) return;
        OpenPane(sender, args);
        Patch.Reveal(file);
    }

    private void CopyFile(object sender, RoutedEventArgs args)
    {
        if (opened == null) return;
        var data = new DataPackage();
        data.SetText(EditedText());
        try
        {
            var options = new ClipboardContentOptions { IsRoamable = false, IsAllowedInHistory = false };
            FileStatus.Text = copyPage(data, options)
                ? "Copied file contents" : "Clipboard unavailable. Try again.";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            FileStatus.Text = "Clipboard unavailable. Try again.";
        }
    }
}
