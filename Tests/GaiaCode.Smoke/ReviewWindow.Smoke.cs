#if GAIA_SMOKE
using Microsoft.UI.Xaml;

namespace GaiaCode.Views;

public sealed partial class ReviewWindow
{
    internal async Task VerifyReviewAsync()
    {
        await using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "calendar.json"));
        await ViewModel.OpenAsync(input);
        Require(Heading.Text == "Fix the timezone test");
        Require(Workspace.Visibility == Visibility.Visible && Section.Items.Count == 3);
        Require(ContentText.Text.Contains("America/New_York", StringComparison.Ordinal));
        Section.SelectedIndex = 1;
        Require(ContentText.Text.Contains("passed", StringComparison.Ordinal));
        Section.SelectedIndex = 2;
        Require(ContentText.Text.Contains("CHECK=passed", StringComparison.Ordinal));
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
