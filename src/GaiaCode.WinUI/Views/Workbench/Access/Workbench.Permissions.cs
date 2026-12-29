using System.Net;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private (string? Session, long? Version, string? Target, bool? Local, CodePermissions? Permissions,
        bool Debug, bool Paired, string Eligible)? permissionOwner;

    private bool CanChoosePermissions => access?.CanCreate == true && (detail == null || detail.CanContinue);

    private string? RequestedDelegation => detail == null && DelegationPicker.SelectedItem is DelegationMode mode
        && access?.SupportsDelegation(mode.Id) == true ? mode.Id : null;

    private bool configuringWorkspace;
    private static readonly AgentWorkspaceChoice[] AdviceOnly = [AgentWorkspaceChoice.From(null)];

    private string? RequestedAgentWorkspace => WorkspacePicker.SelectedItem is AgentWorkspaceChoice choice &&
        AgentWorkspaceChoice.Choices(access, PermissionTarget, RequestedDelegation).Contains(choice) ? choice.Id : null;

    private void DelegationChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!configuringWorkspace) DescribePermission();
    }

    private void ShowWorkspaces()
    {
        var mode = RequestedDelegation;
        var choices = AgentWorkspaceChoice.Choices(access, PermissionTarget, mode);
        WorkspacePicker.Visibility = Show(choices.Length > 0);
        // Keep an existing advice-only choice even if the server temporarily disables editing.
        if (mode != null && choices.Length == 0) choices = AdviceOnly;
        if (ReferenceEquals(choices, WorkspacePicker.ItemsSource)) return;

        var previous = WorkspacePicker.SelectedItem as AgentWorkspaceChoice;
        configuringWorkspace = true;
        try
        {
            WorkspacePicker.ItemsSource = choices;
            // Never upgrade a read-only or isolated draft to shared editing during refresh.
            WorkspacePicker.SelectedItem = previous == null ? choices.FirstOrDefault()
                : choices.FirstOrDefault(choice => choice == previous) ?? choices.FirstOrDefault(choice => choice.Id == null);
        }
        finally
        {
            configuringWorkspace = false;
        }
    }

    private bool HasSavedPermissions => access?.SessionPermissions == true &&
        detail?.Permissions is { Debug: true } or { AutoApprove: true };

    private CodeTarget? PermissionTarget
    {
        get
        {
            var id = detail == null ? (Target.SelectedItem as CodeTarget)?.Id : detail.TargetId;
            return access?.Targets?.FirstOrDefault(target => target.Id == id);
        }
    }

    private static string[] EligibleNames(CodeTarget? target) => (target?.AutoApproveTools ?? [])
        .Where(name => !string.IsNullOrWhiteSpace(name) && !name.Any(char.IsControl))
        .Distinct(StringComparer.Ordinal).ToArray();

    private CodePermissions? RequestedPermissions()
    {
        if (!CanChoosePermissions || access?.SessionPermissions != true) return null;
        var target = PermissionTarget;
        var requested = new CodePermissions(
            target?.AgentDebug == true && SessionDebug.IsChecked == true,
            EligibleNames(target).Length > 0 && AutoApprove.IsChecked == true);

        return requested != CodePermissions.Ask || HasSavedPermissions ? requested : null;
    }

    private void UpdatePermissions()
    {
        var target = PermissionTarget;
        var paired = access?.SessionPermissions == true;
        var names = paired ? EligibleNames(target) : [];
        var eligible = string.Join(", ", names);
        var debug = target?.AgentDebug == true;
        var owner = (detail?.Id, detail?.Version, target?.Id, target?.Local, detail?.Permissions, debug, paired, eligible);

        if (permissionOwner != owner)
        {
            permissionOwner = owner;
            PermissionFlyout.Hide();
            if (detail == null && DelegationPicker.Items.Count > 0) DelegationPicker.SelectedIndex = 0;
            if (paired && names.Length > 0 && detail?.Permissions?.AutoApprove == true)
                AutoApprove.IsChecked = true;
            else AskRequired.IsChecked = true;

            if (paired && debug && detail?.Permissions?.Debug == true)
                SessionDebug.IsChecked = true;
            else DebugOff.IsChecked = true;
        }

        var adjustable = CanChoosePermissions;
        ApprovalModes.Visibility = Show(adjustable && names.Length > 0);
        AutoDetails.Visibility = Show(names.Length > 0 && (adjustable || detail?.Permissions?.AutoApprove == true));
        AutoScope.Text = names.Contains("code_workspace", StringComparer.Ordinal)
            ? "Auto allows file edits and checks in this task’s checkout without asking again."
            : "Auto lets the listed tools run without asking again in this session.";
        EligibleTools.Text = $"Eligible tools: {eligible}";
        DebugScopes.Visibility = AgentDebug.Visibility = Show(adjustable && debug);
        SessionDebug.Visibility = Show(paired);
        Revoke.Visibility = Show(HasSavedPermissions);
        var modes = DelegationMode.Choices(access, detail);
        var offered = modes.Length > 0;
        var before = DelegationPicker.ItemsSource as DelegationMode[];
        if (before == null || !before.SequenceEqual(modes))
        {
            DelegationPicker.ItemsSource = modes;
            DelegationPicker.SelectedIndex = offered ? 0 : -1;
        }

        var editable = detail == null && offered;
        AgentOptions.Visibility = Show(offered);
        DelegationPicker.Visibility = Show(editable);
        OptionsHeading.Text = offered ? "Task options" : "Permissions";
        Permissions.Visibility = Show(offered || HasSavedPermissions || adjustable && (debug || names.Length > 0));
        DescribePermission();
    }

    private void PermissionChanged(object sender, RoutedEventArgs args) => DescribePermission();

    private void FitPermissions(object sender, object args)
    {
        PermissionSheet.Width = Math.Clamp(Frame.ActualWidth - 42, 200, 330);
        PermissionViewport.MaxHeight = Math.Clamp(Frame.ActualHeight - 92, 120, 660);
        DebugChoices.Orientation = PermissionSheet.Width < 305 ? Orientation.Vertical : Orientation.Horizontal;
        DebugChoices.Spacing = DebugChoices.Orientation == Orientation.Horizontal ? 10 : 4;
    }

    private void DescribePermission()
    {
        if (PermissionDot == null || DelegationPicker == null || WorkspacePicker == null || EditScope == null) return;
        var delegation = DelegationPicker.SelectedItem as DelegationMode;
        DelegationDetails.Text = delegation switch
        {
            null => "",
            _ when detail == null => delegation.Description,
            _ => $"{delegation.Name} · {delegation.Description}"
        };
        ShowWorkspaces();
        var workspace = detail == null ? AgentWorkspaceChoice.From(RequestedAgentWorkspace)
            : AgentWorkspaceChoice.Saved(detail);
        EditScope.Visibility = Show(delegation?.Id != null);
        EditScope.Text = (detail == null ? "" : $"{workspace.Name} · ") + workspace.Explain(PermissionTarget?.Local == true);

        var saved = detail?.Permissions;
        var active = CanChoosePermissions ? RequestedPermissions() : saved;
        var once = CanChoosePermissions && AgentDebug.IsChecked == true;
        var mode = active?.AutoApprove == true ? "Auto" : "Ask";
        var debugging = (once, active?.Debug) switch
        {
            (true, _) => "This turn",
            (_, true) => "Session",
            _ => "Off"
        };
        var granted = once || active is { AutoApprove: true } or { Debug: true };
        PermissionText.Text = (active?.AutoApprove == true, debugging != "Off") switch
        {
            (true, true) => "Auto + debug",
            (true, false) => "Auto",
            (false, true) => "Debugging on",
            _ => "Permissions"
        };
        if (delegation != null && !granted)
            PermissionText.Text = delegation.Id == null ? "Task options" : delegation.Name;

        PermissionDot.Visibility = Show(granted || HasSavedPermissions || delegation?.Id != null);
        var permissionsOffered = ApprovalModes.Visibility == Visibility.Visible ||
            DebugScopes.Visibility == Visibility.Visible || HasSavedPermissions;
        var label = permissionsOffered ? $"Permissions · {mode} · Debugging: {debugging}" : "Task options";
        if (delegation != null)
            label += $" · Delegation: {delegation.Name}";
        if (delegation?.Id != null) label += $" · {workspace.Name}";
        ToolTipService.SetToolTip(Permissions, label);
        AutomationProperties.SetName(Permissions, label);

        var hint = (CanChoosePermissions, access?.SessionPermissions) switch
        {
            (false, _) => "Queued messages use saved permissions. Revoking permissions does not resolve a pending request.",
            (_, true) => "Changes apply when you send. Queued messages use saved session permissions.",
            _ => "This turns off after you send."
        };
        if (!permissionsOffered)
            hint = detail == null
                ? "Choose how agents work before starting this task. Follow-ups keep the same settings."
                : "This task keeps the settings chosen when it started.";
        else if (HasSavedPermissions)
        {
            var current = saved?.AutoApprove == true ? "Auto" : "Ask";
            var scope = saved?.Debug == true ? "on" : "off";
            hint = $"Saved: {current} · Debugging {scope}. {hint}";
        }
        PermissionsHint.Text = hint;
    }

    private async void RevokeSessionPermissions(object sender, RoutedEventArgs args)
    {
        if (!HasSavedPermissions || connection is not { } peer || detail is not { } session) return;
        PermissionFlyout.Hide();
        await GuardedAsync(async () =>
        {
            if (connection != peer || !ReferenceEquals(detail, session)) return;
            try
            {
                var next = await peer.Sessions.RevokePermissionsAsync(session);
                if (!closed && peer == connection && detail?.Id == session.Id) Accept(next);
            }
            catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Conflict)
            {
                var fresh = await peer.Sessions.GetAsync(session.Id);
                if (closed || peer != connection || detail?.Id != session.Id) return;
                Accept(fresh);
                Warn("The session changed. Check the latest permissions before trying again.");
            }
        }, submitting: true);
    }
}
