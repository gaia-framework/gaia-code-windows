using GaiaCode.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace GaiaCode.Controls;

/// <summary>Mirror visible lines of a single unwrapped native TextBox using its measured layout.</summary>
public sealed partial class LineGutter : Canvas
{
    private TextBox? editor;
    private ScrollViewer? scroll;
    private int[] starts = [0];
    private bool queued;

    public void Bind(TextBox source)
    {
        Unbind();
        editor = source;
        source.Loaded += SourceLoaded;
        source.Unloaded += DetachScroll;
        source.TextChanged += ContentChanged;
        SizeChanged += GutterResized;
    }

    public void Unbind()
    {
        if (editor == null) return;
        editor.Loaded -= SourceLoaded;
        editor.Unloaded -= DetachScroll;
        editor.TextChanged -= ContentChanged;
        SizeChanged -= GutterResized;
        if (scroll != null) scroll.ViewChanged -= Scrolled;
        scroll = null;
        editor = null;
        starts = [0];
        Children.Clear();
    }

    private void ContentChanged(object sender, TextChangedEventArgs args) => Reindex();

    private void GutterResized(object sender, SizeChangedEventArgs args) => Schedule();

    private static ScrollViewer? FindScroller(DependencyObject node)
    {
        if (node is ScrollViewer scroller) return scroller;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (FindScroller(VisualTreeHelper.GetChild(node, i)) is { } found) return found;
        return null;
    }

    private void SourceLoaded(object sender, RoutedEventArgs args)
    {
        if (editor == null || !ReferenceEquals(sender, editor)) return;
        DetachScroll(sender, args);
        scroll = FindScroller(editor);
        if (scroll != null) scroll.ViewChanged += Scrolled;
        Reindex();
    }

    private void DetachScroll(object sender, RoutedEventArgs args)
    {
        if (scroll != null) scroll.ViewChanged -= Scrolled;
        scroll = null;
    }

    private void Scrolled(object? sender, ScrollViewerViewChangedEventArgs args) => Schedule();

    private void Reindex()
    {
        if (editor == null) return;
        starts = SourceLines.Starts(editor.Text);
        Schedule();
    }

    private void Schedule()
    {
        if (queued) return;
        queued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            queued = false;
            RenderNumbers();
        });
    }

#if GAIA_SMOKE
    internal async Task TestScrollAsync(Func<Task> capture)
    {
        if (scroll == null || scroll.ScrollableHeight < 180) return;
        var viewer = scroll;

        async Task VerifyAsync(double target, bool atTop)
        {
            if (!viewer.ChangeView(null, target, null, true))
                throw new InvalidDataException("Scroll unavailable");

            // Wait for the real ScrollViewer and the deferred gutter render.
            for (var i = 0; i < 40; i++)
            {
                await Task.Delay(50);
                if (Math.Abs(viewer.VerticalOffset - target) <= 1 && Children.Count > 0 &&
                    (((TextBlock)Children[0]).Text == "1") == atTop) return;
            }

            var first = Children.Count == 0 ? "-" : ((TextBlock)Children[0]).Text;
            throw new InvalidDataException($"Expected offset {target}, got {viewer.VerticalOffset}, first label {first}.");
        }

        await VerifyAsync(180, false);
        await capture();
        await VerifyAsync(0, true);
    }
#endif

    private void RenderNumbers()
    {
        if (editor == null || !editor.IsLoaded || ActualHeight <= 0 || ActualWidth <= 8) return;
        // WinUI requires an existing character. Empty editors and trailing newlines
        // have a logical row but no character at its start.
        var length = editor.Text.Length;
        if (length == 0 || starts[^1] > length)
        {
            Children.Clear();
            return;
        }
        // Character rectangles can use document coordinates. Anchor them to
        // the first character so the viewport offset is applied exactly once.
        var origin = editor.GetRectFromCharacterIndex(0, false).Top + (scroll?.VerticalOffset ?? 0);
        var layout = new LineLayout(editor, length, origin);
        var inset = editor.Padding.Top + editor.BorderThickness.Top;
        var height = Math.Max(0, ActualHeight - inset - editor.BorderThickness.Bottom);
        Clip = new RectangleGeometry { Rect = new Rect(0, inset, ActualWidth, height) };
        int first = FirstVisibleLine(layout);

        int visible = 0;
        for (int row = first; row < starts.Length && visible < ActualHeight / 5 + 2; row++)
        {
            var rect = layout.Measure(starts[row]);
            if (rect.Top >= height) break;
            if (rect.Height <= 0) continue;
            if (Children.Count == visible)
            {
                Children.Add(new TextBlock
                {
                    FontFamily = editor.FontFamily,
                    FontSize = editor.FontSize,
                    TextAlignment = TextAlignment.Right,
                    Opacity = 0.68
                });
            }

            var label = (TextBlock)Children[visible++];
            label.Text = (row + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            label.Width = ActualWidth - 8;
            SetTop(label, rect.Top + inset);
        }
        while (Children.Count > visible) Children.RemoveAt(Children.Count - 1);
    }

    private int FirstVisibleLine(LineLayout layout)
    {
        int first = 0, end = starts.Length;
        while (first < end)
        {
            var mid = first + (end - first) / 2;
            var rect = layout.Measure(starts[mid]);
            if (rect.Bottom <= 0) first = mid + 1;
            else end = mid;
        }
        return first;
    }

    private readonly record struct LineLayout(TextBox Editor, int Length, double Origin)
    {
        public Rect Measure(int start)
        {
            var rect = Editor.GetRectFromCharacterIndex(Math.Min(start, Length - 1), false);
            var top = start == Length ? rect.Bottom : rect.Top;
            return new Rect(rect.Left, top - Origin, rect.Width, rect.Height);
        }
    }
}
