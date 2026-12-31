using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

public sealed record HeaderRow(CodeDiffFile File, int Index, bool Expanded, string? Action)
{
    public Visibility CanComment { get; init; }

    public string Glyph => Expanded ? "\uE70D" : "\uE76C";

    public Visibility ActionVisibility => Action == null ? Visibility.Collapsed : Visibility.Visible;
}

public sealed record HunkRow(CodeDiffFile File, string Action, string Range, string Text)
{
    public string Label => $"{Action} hunk";
    public string Name => $"{Label} in {File.Label} · {Range}";
}

public sealed record SplitRow(ContentRow Left, ContentRow Right, double GutterWidth)
{
    public static readonly ContentRow Blank = new(new(null, null, " ", ""), 0);
}

public sealed record ContentRow(CodeDiffLine Line, double GutterWidth, bool Wrap = true, ChangedSpan[]? Highlights = null)
{
    public TextWrapping Wrapping => Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
    public ScrollMode Scrolling => Wrap ? ScrollMode.Disabled : ScrollMode.Enabled;
    public ScrollBarVisibility Scrollbar => Wrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
    public string? Number => DiffPresentation.LineNumber(Line);
    public string NumberLabel => Line.Marker switch
    {
        "-" => $"Removed line {Number}",
        "+" => $"Added line {Number}",
        " " when Line.Before != null && Line.After != null && Line.Before != Line.After =>
            $"Line {Number}, previously {Line.Before}",
        " " => $"Line {Number}",
        _ => ""
    };
    public Visibility Added => Line.Marker == "+" ? Visibility.Visible : Visibility.Collapsed;

    public Visibility Removed => Line.Marker == "-" ? Visibility.Visible : Visibility.Collapsed;

    public Visibility Header => Line.Marker == "" ? Visibility.Visible : Visibility.Collapsed;
}

public sealed partial class RowSelector : DataTemplateSelector
{
    public DataTemplate? Split { get; set; }
    public DataTemplate? File { get; set; }
    public DataTemplate? Source { get; set; }
    public DataTemplate? Hunk { get; set; }

    protected override DataTemplate SelectTemplateCore(object item) => item switch
    {
        SplitRow => Split,
        HeaderRow => File,
        HunkRow => Hunk,
        _ => Source
    } ?? throw new InvalidOperationException("The diff row template is missing.");

    protected override DataTemplate SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}

public sealed partial class ChangesView : UserControl
{
    private readonly HashSet<int> folded = [];
    private readonly System.Collections.ObjectModel.ObservableCollection<object> lines = [];
    private CodeDiffFile[] files = [];
    private string? action;
    private bool stageHunks;
    private bool inline;
    private Func<CodeDiffFile, bool>? canAnnotate;
    public event Action<CodeDiffFile>? CommentRequested;
    public event Action<bool>? FoldChanged;
    public event Action<CodeDiffFile, string, string?>? StageRequested;

    public ChangesView()
    {
        InitializeComponent();
        Rows.ItemsSource = lines;
    }

    private DiffOptions options = new();

    public int RowCount => lines.Count;
    public int SplitCount => lines.OfType<SplitRow>().Count();

    public void Configure(DiffOptions value)
    {
        if (value == options) return;
        options = value;
        Fill();
    }

    private void Highlight(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (sender is TextBlock text) SetHighlights(text, args.NewValue);
    }

    private void RefreshHighlight(FrameworkElement sender, object _)
    {
        // TextHighlighter retains its original foreground when the containing window changes theme.
        if (sender is TextBlock text && text.TextHighlighters.Count != 0)
            DispatcherQueue.TryEnqueue(() => SetHighlights(text, text.DataContext));
    }

    private void SetHighlights(TextBlock text, object? value)
    {
        text.TextHighlighters.Clear();
        if (value is not ContentRow { Highlights.Length: > 0 } row) return;

        var highlight = new TextHighlighter
        {
            Foreground = text.Foreground,
            Background = (Brush)Resources[row.Line.Marker == "-" ? "RemovedWord" : "AddedWord"]
        };
        foreach (var span in row.Highlights)
            highlight.Ranges.Add(new TextRange { StartIndex = span.Start, Length = span.Length });
        text.TextHighlighters.Add(highlight);
    }

    private void AddContent(CodeDiffFile file, double gutterWidth)
    {
        var insertions = new List<ContentRow>();
        bool split = options.Split && file.Gutters == CodeGutters.Both;
        foreach (var pair in DiffPresentation.Align(file.Lines, options))
        {
            if (ReferenceEquals(pair.Old, pair.New) && pair.Old is { } line)
            {
                FlushInsertions(insertions);
                if (AddSharedLine(file, line, split, gutterWidth)) continue;
            }
            AddChange(pair, split, insertions, gutterWidth);
        }
        FlushInsertions(insertions);
    }

    private void FlushInsertions(List<ContentRow> insertions)
    {
        foreach (var added in insertions) lines.Add(added);
        insertions.Clear();
    }

    private bool AddSharedLine(CodeDiffFile file, CodeDiffLine line, bool split, double gutterWidth)
    {
        if (stageHunks && !options.Filtered && action != null && line.HunkRange is { } range)
        {
            lines.Add(new HunkRow(file, action, range, line.Text));
            return true;
        }

        // A context line in split mode occupies both columns.
        if (split && line.Marker == " ") return false;
        lines.Add(new ContentRow(line, gutterWidth, options.Wrap));
        return true;
    }

    private void AddChange(ChangeLine pair, bool split, List<ContentRow> insertions, double gutterWidth)
    {
        var spans = options.Words ? DiffPresentation.Highlights(pair) : default;
        var left = pair.Old == null ? null : new ContentRow(pair.Old, gutterWidth, options.Wrap, spans.Old);
        var right = pair.New == null ? null : new ContentRow(pair.New, gutterWidth, options.Wrap, spans.New);
        if (split)
            lines.Add(new SplitRow(left ?? SplitRow.Blank, right ?? SplitRow.Blank, gutterWidth));
        else
        {
            if (left != null) lines.Add(left);
            if (right != null) insertions.Add(right);
        }
    }

    public void LoadFiles(CodeDiffFile[] changes, string? fileAction, string? reason = null, bool hunks = false,
        Func<CodeDiffFile, bool>? allowComment = null, bool inline = false)
    {
        folded.Clear();
        files = changes;
        action = fileAction;
        stageHunks = hunks;
        this.inline = inline;
        canAnnotate = allowComment;
        Fill();
        Empty.Text = files.Length > 0 ? "" : reason ?? "No changes in this view.";
    }

    public void FoldAll(bool value)
    {
        folded.Clear();
        if (value) folded.UnionWith(Enumerable.Range(0, files.Length));
        Fill();
    }

    private double MeasureGutter()
    {
        // Measure once per patch, including the user's text scale. Every virtualized
        // row then starts its marker and source text at the same horizontal position.
        var digits = DiffPresentation.GutterDigits(files, options.Split);
        var sample = new TextBlock { Style = (Style)Resources["Gutter"], Text = new string('0', digits) };
        sample.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Max(36, Math.Ceiling(sample.DesiredSize.Width) + 4);
    }

    private void Fill()
    {
        lines.Clear();
        if (files.Length == 0) return;
        var gutterWidth = MeasureGutter();
        if (inline && files.Length == 1)
        {
            AddContent(files[0], gutterWidth);
            return;
        }

        for (var i = 0; i < files.Length; i++)
        {
            var file = files[i];
            var isOpen = !folded.Contains(i);
            lines.Add(new HeaderRow(file, i, isOpen, file.Path.Length > 0 && !options.Filtered ? action : null)
            {
                CanComment = canAnnotate?.Invoke(file) == true ? Visibility.Visible : Visibility.Collapsed
            });
            if (isOpen) AddContent(file, gutterWidth);
        }
    }

    private void ToggleFile(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: HeaderRow row }) return;
        if (!folded.Add(row.Index)) folded.Remove(row.Index);
        Fill();
        FoldChanged?.Invoke(folded.Count == files.Length);
        Rows.ScrollIntoView(lines.OfType<HeaderRow>().First(item => item.Index == row.Index));
    }

    public void Reveal(CodeDiffFile file)
    {
        int index = Array.IndexOf(files, file);
        if (index < 0) return;
        if (folded.Remove(index)) Fill();
        FoldChanged?.Invoke(false);
        Rows.ScrollIntoView(lines.OfType<HeaderRow>().First(row => row.Index == index), ScrollIntoViewAlignment.Leading);
    }

    private void Annotate(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: HeaderRow row })
            CommentRequested?.Invoke(row.File);
    }

    private void ApplyAction(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: HeaderRow { Action: { } name } row })
            StageRequested?.Invoke(row.File, name, null);
        else if (sender is Button { DataContext: HunkRow hunk })
            StageRequested?.Invoke(hunk.File, hunk.Action, hunk.Range);
    }
}
