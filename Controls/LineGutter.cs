using GaiaCode.ViewModels;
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
        editor = source;
        source.Loaded += SourceLoaded;
        source.Unloaded += DetachScroll;
        source.TextChanged += (_, _) => Reindex();
        SizeChanged += (_, _) => Schedule();
    }

    private static ScrollViewer? FindScroller(DependencyObject node)
    {
        if (node is ScrollViewer scroller) return scroller;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (FindScroller(VisualTreeHelper.GetChild(node, i)) is { } found) return found;
        return null;
    }

    private void SourceLoaded(object sender, RoutedEventArgs args)
    {
        DetachScroll(sender, args);
        scroll = FindScroller(editor!);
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
        starts = SourceLines.Starts(editor!.Text);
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
    internal async Task TestScrollAsync()
    {
        if (scroll == null || scroll.ScrollableHeight < 180) return;
        if (!scroll.ChangeView(null, 180, null, true)) throw new InvalidDataException("Scroll unavailable");
        await Task.Delay(300);
        if (Children.Count == 0 || ((TextBlock)Children[0]).Text == "1") throw new InvalidDataException("Gutter did not move.");
        scroll.ChangeView(null, 0, null, true);
        await Task.Delay(300);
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
        Rect Measure(int start)
        {
            if (start < length) return editor.GetRectFromCharacterIndex(start, false);
            var last = editor.GetRectFromCharacterIndex(length - 1, false);
            return new Rect(last.Left, last.Bottom, last.Width, last.Height);
        }
        var inset = editor.Padding.Top + editor.BorderThickness.Top;
        var height = Math.Max(0, ActualHeight - inset - editor.BorderThickness.Bottom);
        Clip = new RectangleGeometry { Rect = new Rect(0, inset, ActualWidth, height) };
        int first = 0, end = starts.Length;
        while (first < end)
        {
            var mid = first + (end - first) / 2;
            var rect = Measure(starts[mid]);
            if (rect.Bottom < 0) first = mid + 1;
            else end = mid;
        }

        int visible = 0;
        for (int row = first; row < starts.Length && visible < ActualHeight / 5 + 2; row++)
        {
            var rect = Measure(starts[row]);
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
}
