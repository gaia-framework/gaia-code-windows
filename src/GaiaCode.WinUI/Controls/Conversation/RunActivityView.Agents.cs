using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

public sealed partial class RunActivityView
{
    private ContentDialog? agentDialog;
    internal ReadAgentPage? FetchAgent { get; set; }

    private void RefreshAgents(AgentGroup? group)
    {
        AgentButton.Visibility = Show(group != null);
        if (group == null)
        {
            agentDialog?.Hide();
            return;
        }

        AgentHeading.Text = group.Heading;
        AutomationProperties.SetName(AgentButton, $"View agent activity · {group.Heading}");
        if (agentDialog?.Content is AgentSheet sheet)
            sheet.Update(group);
    }

    private async void ShowAgents(object sender, RoutedEventArgs args)
    {
        if (agentDialog != null || run?.Agents is not { } group || XamlRoot is not { } root) return;

        var sheet = new AgentSheet { ActivityId = run.Id, Fetch = FetchAgent };
        void Resize(XamlRoot host, XamlRootChangedEventArgs? _)
        {
            sheet.Width = Math.Clamp(host.Size.Width - 90, 188, 455);
            sheet.MaxHeight = Math.Clamp(host.Size.Height - 212, 122, 530);
        }

        Resize(root, null);
        sheet.Update(group);
        agentDialog = new ContentDialog
        {
            Title = "Agent activity",
            XamlRoot = root,
            RequestedTheme = ActualTheme,
            Content = sheet,
            CloseButtonText = "Close"
        };
        try
        {
            root.Changed += Resize;
            await agentDialog.ShowAsync();
        }
        catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // A competing modal dialog or a closed window can invalidate the host.
        }
        finally
        {
            sheet.ClosePage();
            root.Changed -= Resize;
            agentDialog = null;
        }
    }
}
