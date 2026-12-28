using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace GaiaCode.Controls;

/// <summary>Wrap suggested replies and composer settings within the available conversation width.</summary>
public sealed partial class ChoicePanel : Panel
{
    private const double Gap = 6;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
            child.Measure(availableSize);

        return Layout(availableSize.Width, arrange: false);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Width, arrange: true);
        return finalSize;
    }

    private Size Layout(double width, bool arrange)
    {
        double x = 0;
        double y = 0;
        double rowHeight = 0;
        double used = 0;
        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > width)
            {
                x = 0;
                y += rowHeight + Gap;
                rowHeight = 0;
            }

            if (arrange) child.Arrange(new Rect(x, y, Math.Min(width, size.Width), size.Height));
            rowHeight = Math.Max(rowHeight, size.Height);
            used = Math.Max(used, x + size.Width);
            x += size.Width + Gap;
        }
        return new Size(used, y + rowHeight);
    }
}
