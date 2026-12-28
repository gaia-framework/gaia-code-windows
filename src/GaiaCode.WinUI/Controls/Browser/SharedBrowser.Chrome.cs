using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using System.Reflection;

namespace GaiaCode.Controls;

public sealed partial class SharedBrowser
{
    private void InitializeChromeSetup()
    {
        var id = typeof(SharedBrowser).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(item => item.Key == "GaiaCodeChromeExtensionId")?.Value;
        if (SharedBrowserViewModel.ChromeListing(id) is not { } listing) return;

        ChromeInstallSteps.Text = "Sharing sends sites, tab titles, screenshots, controls and page text, including off-screen text, " +
            "to GAIA Code. Your model may receive this data and it may be saved with the run. " +
            "Review the permissions and confirm in desktop Chrome.";
        ExtensionsAddress.Visibility = Visibility.Collapsed;
        ChromeStore.NavigateUri = listing;
        ChromeStore.Visibility = Visibility.Visible;
        CopyExtensions.TextToCopy = listing.AbsoluteUri;
        AutomationProperties.SetName(CopyExtensions, "Copy Chrome Web Store link");
    }

    private void ShowChromeHelp(Expander sender, ExpanderExpandingEventArgs args)
    {
        SetChromeStatus("");
        UpdateSetupHeading(true);
    }

    private void HideChromeHelp(Expander sender, ExpanderCollapsedEventArgs args) => UpdateSetupHeading(false);

    private void UpdateSetupHeading(bool showingHelp)
    {
        SetupHeading.Visibility = Show(!showingHelp && Targets.SelectedItem != null);
        Hint.Visibility = Show(Targets.SelectedItem != null ||
            !showingHelp && Model is { Targets.Length: 0, Busy: false, NeedsRefresh: false });
    }

    private void RevealChromeSetup(object sender, SizeChangedEventArgs args)
    {
        if (!ChromeHelp.IsExpanded || args.NewSize.Height <= args.PreviousSize.Height) return;

        // BringIntoView during Expanding sees the old scroll extent. Wait until
        // layout has measured the disclosure and keep its heading on screen.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!ChromeHelp.IsExpanded || !ChromeHelp.IsLoaded) return;

            var top = ChromeHelp.TransformToVisual(Setup).TransformPoint(default).Y;
            var hidden = top + ChromeHelp.ActualHeight - Setup.ViewportHeight;
            if (hidden <= 0) return;

            var shift = Math.Min(top, hidden);
            if (shift > 0) Setup.ChangeView(null, Setup.VerticalOffset + shift, null, true);
        });
    }

    private void SetChromeStatus(string text)
    {
        ChromeStatus.Text = text;
        ChromeStatus.Visibility = Show(text.Length > 0);
    }

    private async void FindSharedTabs(object sender, RoutedEventArgs args)
    {
        var current = Model;
        if (current == null || current.Busy) return;

        SetChromeStatus("");
        if (!await current.RefreshAsync() || current != Model || current.Session != null || !ChromeHelp.IsExpanded)
            return;

        var desktops = current.Targets.Where(item => item.Kind == "chrome").ToArray();
        if (desktops.Length == 0)
        {
            SetChromeStatus("No Chrome tabs found. Check that sharing is on and your desktop is connected.");
            return;
        }

        // Preselect only an unambiguous destination. Discovery never starts a share.
        if (desktops.Length == 1) Targets.SelectedItem = desktops[0];
        ChromeHelp.IsExpanded = false;
        Targets.StartBringIntoView();
        Targets.Focus(FocusState.Programmatic);
    }

    private void ListSharedTabs(CodeBrowserSession? session)
    {
        if (session is not { Kind: "chrome", Tabs.Length: > 1 })
        {
            HandoffTabs.Text = "";
            HandoffTabs.Visibility = Visibility.Collapsed;
            return;
        }

        HandoffTabs.Text = string.Join("\n", session.Tabs.Select(tab =>
            "• " + tab.Title.ReplaceLineEndings(" ")));
        HandoffTabs.Visibility = Visibility.Visible;
    }
}
