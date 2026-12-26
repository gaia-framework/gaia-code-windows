#if GAIA_SMOKE
using Microsoft.UI.Xaml;

namespace GaiaCode.Views;

public sealed partial class ReviewWindow
{
    internal async Task VerifyReviewAsync()
    {
        var capture = Environment.GetEnvironmentVariable("GAIA_SMOKE_GALLERY") == "1";
        if (capture)
        {
            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1050, 700));
            AppWindow.Show(false);
            await Workbench.RenderProofAsync("offline-open", (FrameworkElement)Content);
        }
        await using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "calendar.json"));
        await ViewModel.OpenAsync(input);
        Require(Heading.Text == "Fix the timezone test");
        Require(Workspace.Visibility == Visibility.Visible && Section.Items.Count == 3);
        Require(ContentText.Text.Contains("America/New_York", StringComparison.Ordinal));
        if (capture) await Workbench.RenderProofAsync("offline-changes", (FrameworkElement)Content);
        WrapLines.IsChecked = true;
        Require(ContentText.TextWrapping == TextWrapping.Wrap);
        if (capture)
        {
            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 420, 560));
            await Workbench.RenderProofAsync("offline-wrapped", (FrameworkElement)Content);
            Require(Viewer.ScrollableWidth == 0);
            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1050, 700));
        }
        WrapLines.IsChecked = false;
        Require(ContentText.TextWrapping == TextWrapping.NoWrap);
        Section.SelectedIndex = 1;
        Require(ContentText.Text.Contains("passed", StringComparison.Ordinal));
        if (capture) await Workbench.RenderProofAsync("offline-summary", (FrameworkElement)Content);
        Section.SelectedIndex = 2;
        Require(ContentText.Text.Contains("CHECK=passed", StringComparison.Ordinal));
        if (capture) await Workbench.RenderProofAsync("offline-evidence", (FrameworkElement)Content);
        ViewModel.CloseCommand.Execute(null);
        Require(Workspace.Visibility == Visibility.Collapsed && ContentText.Text.Length == 0);
        Require(Section.Items.Count == 0);
    }

    private static void Require(bool expected)
    {
        if (!expected) throw new InvalidOperationException("Snapshot control state mismatch.");
    }
}
#endif
