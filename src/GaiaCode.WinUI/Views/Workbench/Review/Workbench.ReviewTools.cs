using GaiaCode.Models;
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private CodeMergePreview? mergeDraft;
    private bool OffersRange => access is { Ranges: true, ReviewScopes: true, CanReview: true } &&
        CanUseTerminal && detail?.Review != null && detail.GetSavedRevisions().Length >= 2;

    private void RangeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (RangeBar.Visibility != Visibility.Visible) return;
        var from = RangeFrom.SelectedItem as SavedRevision;
        var to = RangeTo.SelectedItem as SavedRevision;
        ToolTipService.SetToolTip(RangeFrom, from?.Value);
        ToolTipService.SetToolTip(RangeTo, to?.Value);
        CompareRange.IsEnabled = from != null && to != null && from.Value != to.Value;
        ApplyReview(null, "range", CompareRange.IsEnabled ? "Compare these revisions to see the changes." :
            "Choose two different saved revisions.");
    }

    private async void CompareSaved(object sender, RoutedEventArgs args) => await GuardedAsync(ReadRangeAsync);

    private async Task ReadRangeAsync()
    {
        if (!OffersRange || access == null || connection == null || detail == null || RangeFrom.SelectedItem is not SavedRevision from ||
            RangeTo.SelectedItem is not SavedRevision to || from.Value == to.Value) return;
        ApplyReview(null, "range", "Comparing revisions…");
        var diff = await connection.Sessions.RangeAsync(access, detail, from.Value, to.Value);
        if (!closed) ApplyReview(diff, "range");
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        IsTextSelectionEnabled = true
    };

    private static TextBlock CodeBlock(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontFamily = new FontFamily("Consolas"),
        IsTextSelectionEnabled = true
    };

    private ContentDialog MergeDialog(CodeMergePreview preview, Action<string> choose)
    {
        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(Label($"{preview.Path}\nSource · {preview.MergeRevision}"));
        var conflictLabel = preview.Conflicts == 1 ? "conflict" : "conflicts";
        body.Children.Add(Label(preview.Conflicts == 0 ? "No merge conflicts detected. Review the result before saving." :
            $"{preview.Conflicts} {conflictLabel}. Resolve all markers in the editor before saving."));
        var highlights = preview.Conflicts > 0 ? MergeResolution.Conflicts(preview.Merged) : null;
        var options = new List<string> { "Auto merge · Full file", "Current file", "Incoming file", "Common base" };
        if (highlights != null)
            options.Insert(0, "Auto merge · Conflicts only");
        var picker = new ComboBox
        {
            Header = "Preview",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = options
        };
        var code = CodeBlock("");
        var content = new[] { preview.Merged, preview.Ours, preview.Theirs, preview.Base };
        body.Children.Add(picker);
        var scroll = new ScrollViewer { Content = code, MaxHeight = 230, MinHeight = 75 };
        body.Children.Add(scroll);
        body.Children.Add(Label("Use in editor opens the full file. Choose Save merge when you’re ready."));
        var dialog = ReadDialog("Merge preview", body);
        dialog.PrimaryButtonText = "Use in editor";
        dialog.CloseButtonText = "Cancel";
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex < 0) return;
            var index = picker.SelectedIndex - (highlights == null ? 0 : 1);
            var selected = content[Math.Max(index, 0)];
            code.Text = index switch
            {
                < 0 when highlights != null => highlights,
                _ when selected.Length == 0 => "(Empty file)",
                _ => selected
            };
            scroll.ChangeView(null, 0, null, true);
            dialog.IsPrimaryButtonEnabled = index < 3;
            choose(selected);
        };
        picker.SelectedIndex = 0;
        return dialog;
    }

    private async void PreviewMerge(object sender, RoutedEventArgs args) => await GuardedAsync(async () =>
    {
        if (!CanUseTerminal || dirty || stale || connection == null || opened == null || detail?.Review == null ||
            access?.MergePreview is not true || requiresRefresh)
            return;

        var preview = await connection.Sessions.PreviewMergeAsync(access, detail, opened);
        if (closed)
            return;

        var choice = preview.Merged;
        var dialog = MergeDialog(preview, value => choice = value);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || closed)
            return;

        if (connection.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            await ExpireAsync();
            return;
        }

        UseMergeDraft(preview, choice);
    });

    private void UseMergeDraft(CodeMergePreview preview, string choice)
    {
        _ = SetDocumentModeAsync(false);
        mergeDraft = preview;
        Source.Text = choice;
        MeasureEdit();
        Source.Focus(FocusState.Programmatic);
        if (choice == preview.Merged && preview.Conflicts > 0)
        {
            var start = Source.Text.IndexOf("<<<<<<< Current", StringComparison.Ordinal);
            if (start >= 0) Source.Select(start, 0);
        }
    }
}
