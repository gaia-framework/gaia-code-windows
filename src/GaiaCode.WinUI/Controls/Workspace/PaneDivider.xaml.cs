using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace GaiaCode.Controls;

/// <summary>Resizable pane boundary with drag, keyboard and reset gestures.</summary>
public sealed partial class PaneDivider : UserControl
{
    public event Action<double>? Adjust;
    public event Action? Reset;

    public PaneDivider()
    {
        InitializeComponent();
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        Grip.DragDelta += (_, args) => Adjust?.Invoke(args.HorizontalChange);
        Grip.DoubleTapped += (_, _) => Reset?.Invoke();
        Grip.KeyDown += MoveWithKeyboard;
        Grip.SizeChanged += (_, args) =>
        {
            // Keep keyboard focus visible near the grip without framing the entire workbench.
            var inset = Math.Max(0, (args.NewSize.Height - 60) / 2);
            Grip.FocusVisualMargin = new Thickness(-1, -inset, -1, -inset);
        };
    }

    private void MoveWithKeyboard(object sender, KeyRoutedEventArgs args)
    {
        switch (args.Key)
        {
            case VirtualKey.Left:
                Adjust?.Invoke(-24);
                break;
            case VirtualKey.Right:
                Adjust?.Invoke(24);
                break;
            case VirtualKey.Home:
                Reset?.Invoke();
                break;
            default:
                return;
        }
        args.Handled = true;
    }
}
