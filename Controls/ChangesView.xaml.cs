using Gaia.Sdk.Code;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

public sealed record HeaderRow(CodeDiffFile File, int Index, bool Expanded, string? Action)
{
    public string Glyph => Expanded ? "\uE70D" : "\uE76C";

    public Visibility ActionVisibility => Action == null ? Visibility.Collapsed : Visibility.Visible;
}

public sealed record HunkRow(CodeDiffFile File, string Action, string Range, string Text)
{
    public string Label => $"{Action} hunk";
    public string Name => $"{Label} in {File.Label} · {Range}";
}

public sealed record ContentRow(CodeDiffLine Line, CodeGutters Gutters)
{
    public Visibility Before => Gutters == CodeGutters.After ? Visibility.Collapsed : Visibility.Visible;
    public Visibility After => Gutters == CodeGutters.Before ? Visibility.Collapsed : Visibility.Visible;
    public Visibility Added => Line.Marker == "+" ? Visibility.Visible : Visibility.Collapsed;

    public Visibility Removed => Line.Marker == "-" ? Visibility.Visible : Visibility.Collapsed;

    public Visibility Header => Line.Marker == "" ? Visibility.Visible : Visibility.Collapsed;
}

public sealed partial class RowSelector : DataTemplateSelector
{
    public DataTemplate File { get; set; } = null!;
    public DataTemplate Source { get; set; } = null!;
    public DataTemplate Hunk { get; set; } = null!;
    protected override DataTemplate SelectTemplateCore(object item) => item switch
    {
        HeaderRow => File,
        HunkRow => Hunk,
        _ => Source
    };
    protected override DataTemplate SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}

public sealed partial class ChangesView : UserControl
{
    private readonly HashSet<int> folded = [];
    private readonly System.Collections.ObjectModel.ObservableCollection<object> lines = [];
    private CodeDiffFile[] files = [];
    private string? action;
    private bool stageHunks;
    public event Action<CodeDiffFile, string, string?>? StageRequested;

    public ChangesView()
    {
        InitializeComponent();
        Rows.ItemsSource = lines;
    }

    public int RowCount => lines.Count;

    public void LoadFiles(CodeDiffFile[] changes, string? fileAction, string? reason = null, bool hunks = false)
    {
        folded.Clear();
        files = changes;
        action = fileAction;
        stageHunks = hunks;
        Fill();
        Empty.Text = files.Length > 0 ? "" : reason ?? "No changes in this view.";
    }

    public void FoldAll(bool value)
    {
        folded.Clear();
        if (value) folded.UnionWith(Enumerable.Range(0, files.Length));
        Fill();
    }

    private void Fill()
    {
        lines.Clear();
        for (var i = 0; i < files.Length; i++)
        {
            var file = files[i];
            var isOpen = !folded.Contains(i);
            lines.Add(new HeaderRow(file, i, isOpen, file.Path.Length > 0 ? action : null));
            if (isOpen)
                foreach (var line in file.Lines)
                    lines.Add(stageHunks && action != null && line.HunkRange is { } range
                        ? new HunkRow(file, action, range, line.Text)
                        : new ContentRow(line, file.Gutters));
        }
    }

    private void ToggleFile(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: HeaderRow row }) return;
        if (!folded.Add(row.Index)) folded.Remove(row.Index);
        Fill();
        Rows.ScrollIntoView(lines.OfType<HeaderRow>().First(item => item.Index == row.Index));
    }

    private void ApplyAction(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: HeaderRow { Action: { } name } row })
            StageRequested?.Invoke(row.File, name, null);
        else if (sender is Button { DataContext: HunkRow hunk })
            StageRequested?.Invoke(hunk.File, hunk.Action, hunk.Range);
    }
}
