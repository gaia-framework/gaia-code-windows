using Gaia.Sdk.Code;
using Microsoft.UI.Xaml;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private CodeSession? browserOwner;
    private CodeBrowserActivity? activeBrowser;

    private void SyncBrowser()
    {
        if (BrowserView == null || closed) return;

        bool selected = BrowserAvailable && View.SelectedItem == BrowserTab;
        BrowserView.Visibility = Show(selected);
        if (selected && PanelVisible && AppWindow.IsVisible && connection != null && detail != null)
            BrowserView.Connect(connection, detail);
        else
            BrowserView.Disconnect();
    }

    private CodeBrowserActivity? BrowserSnapshot() =>
        ReferenceEquals(detail, browserOwner) ? activeBrowser : detail?.BrowserActivity;

    private void RenderBrowserActivity(CodeBrowserActivity? snapshot)
    {
        browserOwner = detail;
        activeBrowser = BrowserAvailable ? snapshot : null;
        BrowserCard.Visibility = Show(activeBrowser != null);
        if (activeBrowser == null)
        {
            BrowserTitle.Text = BrowserDetails.Text = "";
            return;
        }

        var owner = activeBrowser.Controller == "agent" ? "Agent in control" : "You’re in control";
        var actions = activeBrowser.Count switch
        {
            0 => "",
            1 => " · 1 action",
            40 => " · 40+ actions",
            _ => $" · {activeBrowser.Count:N0} actions"
        };
        BrowserTitle.Text = $"Browser · {activeBrowser.Target}";
        BrowserDetails.Text = $"{owner}{actions}\n{activeBrowser.Title}";
    }

    private void OpenBrowser(object sender, RoutedEventArgs args)
    {
        if (busy || dirty || !BrowserAvailable) return;

        View.SelectedItem = BrowserTab;
        ReopenTools(sender, args);
    }
}
