using CommunityToolkit.Mvvm.ComponentModel;
using GaiaCode.Services.WindowsDebug;

namespace GaiaCode.ViewModels;

public sealed partial class SourceRow(int number, string text) : ObservableObject
{
    public int Number { get; } = number;
    public string Text { get; } = text;

    [ObservableProperty]
    public partial bool Breakpoint { get; set; }

    [ObservableProperty]
    public partial bool Current { get; set; }
}

/// <summary>All source locations originate in the selected build's PDB, never a remote task.</summary>
public sealed class WindowsDebugViewModel
{
    private readonly Dictionary<WinUiSource, SortedSet<int>> points = new();
    private SourceRow? highlight;

    public WinUiBuild? Build { get; private set; }
    public WinUiSource? Source { get; private set; }
    public SourceRow[] Rows { get; private set; } = [];
    public WinUiStop? Paused { get; private set; }

    public int[] Lines { get; private set; } = [];

    public int[] CurrentPoints() => Source == null ? [] : points[Source].ToArray();

    public void Open(WinUiBuild build)
    {
        Build = build;
        Source = null;
        Rows = [];
        points.Clear();
        Lines = [];
        ClearPause();
    }

    public void Select(WinUiSource file)
    {
        if (Build?.Sources.Contains(file) != true)
            throw new InvalidOperationException("Choose a source belonging to this build.");

        var lines = file.ReadLines();
        if (!points.TryGetValue(file, out var markers))
            points[file] = markers = new();

        Source = file;
        Lines = CurrentPoints();
        Rows = lines.Select((text, i) => new SourceRow(i + 1, text) { Breakpoint = markers.Contains(i + 1) }).ToArray();
        highlight = null;
    }

    public void Toggle(SourceRow row)
    {
        if (Source == null || row.Number < 1 || row.Number > Rows.Length || Rows[row.Number - 1] != row)
            throw new InvalidOperationException("The displayed file changed.");

        var markers = points[Source];
        if (!markers.Remove(row.Number))
        {
            if (markers.Count >= 64)
                throw new InvalidOperationException("Select at most 64 breakpoints per file.");

            markers.Add(row.Number);
        }

        Lines = CurrentPoints();
        row.Breakpoint = markers.Contains(row.Number);
    }

    public IEnumerable<KeyValuePair<WinUiSource, int[]>> OtherPoints() => points
        .Where(entry => entry.Key != Source && entry.Value.Count > 0)
        .Select(entry => KeyValuePair.Create(entry.Key, entry.Value.ToArray()));

    public void StopAt(WinUiStop stop)
    {
        ClearPause();
        Paused = stop;
    }

    public SourceRow? Highlight(WinUiFrame frame)
    {
        ClearHighlight();
        if (Paused == null || !Paused.Frames.Contains(frame) || frame.Source == null)
            return null;

        if (Source != frame.Source)
            Select(frame.Source);

        if (frame.Line < 1 || frame.Line > Rows.Length)
            return null;

        highlight = Rows[frame.Line - 1];
        highlight.Current = true;
        return highlight;
    }

    public void ClearPause()
    {
        ClearHighlight();
        Paused = null;
    }

    private void ClearHighlight()
    {
        if (highlight != null)
            highlight.Current = false;

        highlight = null;
    }
}
