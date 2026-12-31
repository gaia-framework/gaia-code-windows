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

    private string? SessionAccess => ChoosingRepository ? Checkout.Value.AccessMode : detail?.AccessMode;

    private bool CanChoosePermissions => access is { CanCreate: true } && WorkspaceMedia && SessionAccess != "read" &&
        (detail == null || detail.CanContinue);

    private string? RequestedDelegation => detail == null && ChoosingRepository && SessionAccess != "read" &&
        DelegationPicker.SelectedItem is DelegationMode mode
        && access?.SupportsDelegation(mode.Id) is true ? mode.Id : null;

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

    private bool HasSavedPermissions => access?.SessionPermissions is true &&
        detail?.Permissions is { Debug: true } or { AutoApprove: true };

    private CodeTarget? PermissionTarget
    {
        get
        {
            var id = ChoosingRepository ? (Target.SelectedItem as CodeTarget)?.Id : detail?.TargetId;
            return access?.Targets?.FirstOrDefault(target => target.Id == id);
        }
    }

    private static string[] EligibleNames(CodeTarget? target) => (target?.AutoApproveTools ?? [])
        .Where(name => !string.IsNullOrWhiteSpace(name) && !name.Any(char.IsControl))
        .Distinct(StringComparer.Ordinal).ToArray();

    private CodePermissions? RequestedPermissions()
    {
        if (!CanChoosePermissions || access?.SessionPermissions is not true) return null;
        var target = PermissionTarget;
        var requested = new CodePermissions(
            target?.AgentDebug is true && SessionDebug.IsChecked is true,
            EligibleNames(target).Length > 0 && AutoApprove.IsChecked is true);

        return requested != CodePermissions.Ask || HasSavedPermissions ? requested : null;
    }

    private void UpdatePermissions()
    {
        var target = PermissionTarget;
        if (ChoosingRepository) Checkout.Select(target);
        var paired = access?.SessionPermissions is true;
        var names = paired ? EligibleNames(target) : [];
        var eligible = string.Join(", ", names);
        var debug = target?.AgentDebug is true;
        var owner = (detail?.Id, detail?.Version, target?.Id, target?.Local, detail?.Permissions, debug, paired, eligible);

        if (permissionOwner != owner)
        {
            permissionOwner = owner;
            ResetPermissionChoices(paired, debug, names.Length > 0);
        }

        var adjustable = CanChoosePermissions;
        ApprovalModes.Visibility = Show(adjustable && names.Length > 0);
        AutoDetails.Visibility = Show(names.Length > 0 && (adjustable || detail?.Permissions?.AutoApprove is true));
        AutoScope.Text = names.Contains("code_workspace", StringComparer.Ordinal)
            ? "Auto allows file edits and checks in this task’s checkout without asking again."
            : "Auto lets the listed tools run without asking again in this session.";
        EligibleTools.Text = $"Eligible tools: {eligible}";
        DebugScopes.Visibility = AgentDebug.Visibility = Show(adjustable && debug);
        SessionDebug.Visibility = Show(paired);
        Revoke.Visibility = Show(HasSavedPermissions);
        var offered = UpdateDelegationChoices();
        var advanced = offered || HasSavedPermissions || adjustable && (debug || names.Length > 0);
        AdvancedOptions.Visibility = Show(advanced);
        DisplayAccessLevels(target);
        Permissions.Visibility = Show(advanced || AccessLevels.Visibility == Visibility.Visible);
        DescribePermission();
    }

    private bool settingAccess;

    private void DisplayAccessLevels(CodeTarget? target)
    {
        settingAccess = true;
        try
        {
            var mode = SessionAccess;
            var choices = target?.AccessModes ?? [];
            var editable = ChoosingRepository && access is { CanCreate: true };
            var shown = false;
            foreach (var radio in new[] { ReadMode, WorkspaceMode, FullMode })
            {
                var value = (string)radio.Tag;
                var offered = editable ? choices.Contains(value) && (value != "full" || target is { Local: true }) : value == mode;
                radio.Visibility = Show(offered);
                radio.IsEnabled = editable;
                radio.IsChecked = offered && mode == value;
                shown |= offered;
            }
            AccessLevels.Visibility = Show(shown);
            if (shown) OptionsHeading.Text = "Permissions";
            ModeExplanation.Text = mode switch
            {
                "read" => "Explore approved files without editing or running commands.",
                "full" => CheckoutSettings.FullWarning,
                _ => "Work in approved repositories and run configured checks."
            };
            GitHubSettings.NavigateUri = CheckoutSettings.GitHubSettings(pairedEndpoint);
            GitHubSettings.Visibility = Show(GitHubSettings.NavigateUri != null);
        }
        finally { settingAccess = false; }
    }

    private void AccessLevelChanged(object sender, RoutedEventArgs args)
    {
        if (settingAccess || !ChoosingRepository || sender is not RadioButton { Tag: string mode } ||
            !(PermissionTarget?.AccessModes ?? []).Contains(mode)) return;
        Checkout.SetAccess(mode);
        DebugOff.IsChecked = AskRequired.IsChecked = true;
        UpdatePermissions();
        RefreshBranchOptions();
    }

    private void ManageApprovedFolders(object sender, RoutedEventArgs args)
    {
        PermissionFlyout.Hide();
        ManageRepository(sender, args);
    }

    private void ResetPermissionChoices(bool paired, bool debug, bool hasTools)
    {
        PermissionFlyout.Hide();
        if (detail == null && DelegationPicker.Items.Count > 0) DelegationPicker.SelectedIndex = 0;
        if (paired && hasTools && detail?.Permissions?.AutoApprove is true)
            AutoApprove.IsChecked = true;
        else AskRequired.IsChecked = true;

        if (paired && debug && detail?.Permissions?.Debug is true)
            SessionDebug.IsChecked = true;
        else DebugOff.IsChecked = true;
    }

    private bool UpdateDelegationChoices()
    {
        var modes = DelegationMode.Choices(access, detail);
        var offered = WorkspaceMedia && modes.Length > 0 && SessionAccess != "read";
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
        return offered;
    }

    private void PermissionChanged(object sender, RoutedEventArgs args) => DescribePermission();

    private void FitPermissions(object _, object __)
    {
        AdvancedOptions.IsExpanded = AccessLevels.Visibility == Visibility.Collapsed || HasSavedPermissions;
        PermissionSheet.Width = Math.Clamp(Frame.ActualWidth - 42, 200, 330);
        PermissionViewport.MaxHeight = Math.Clamp(Frame.ActualHeight - 92, 120, 660);
        DebugChoices.Orientation = Orientation.Vertical;
        DebugChoices.Spacing = DebugChoices.Orientation == Orientation.Horizontal ? 10 : 4;
    }

    private void DescribePermission()
    {
        if (PermissionDot == null || DelegationPicker == null || WorkspacePicker == null || EditScope == null) return;
        var delegation = DelegationPicker.SelectedItem as DelegationMode;
        var workspace = DescribeDelegation(delegation);

        var saved = detail?.Permissions;
        var active = CanChoosePermissions ? RequestedPermissions() : saved;
        var once = CanChoosePermissions && AgentDebug.IsChecked is true;
        var mode = active?.AutoApprove is true ? "Auto" : "Ask";
        var debugging = (once, active?.Debug) switch
        {
            (true, _) => "This turn",
            (_, true) => "Session",
            _ => "Off"
        };
        var granted = once || active is { AutoApprove: true } or { Debug: true };
        PermissionText.Text = (active?.AutoApprove is true, debugging != "Off") switch
        {
            (true, true) => "Auto + debug",
            (true, false) => "Auto",
            (false, true) => "Debugging on",
            _ => "Permissions"
        };
        if (delegation != null && !granted)
            PermissionText.Text = delegation.Id == null ? "Task options" : delegation.Name;

        if (SessionAccess != null) PermissionText.Text = CheckoutSettings.Describe(SessionAccess);
        PermissionDot.Visibility = Show(SessionAccess == "full" || granted || HasSavedPermissions || delegation?.Id != null);
        DescribePermissionScope(delegation, workspace, mode, debugging, saved);
    }

    private AgentWorkspaceChoice DescribeDelegation(DelegationMode? delegation)
    {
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
        EditScope.Text = (detail == null ? "" : $"{workspace.Name} · ") + workspace.Explain(PermissionTarget?.Local is true);
        return workspace;
    }

    private void DescribePermissionScope(DelegationMode? delegation, AgentWorkspaceChoice workspace, string mode,
        string debugging, CodePermissions? saved)
    {
        var permissionsOffered = ApprovalModes.Visibility == Visibility.Visible ||
            DebugScopes.Visibility == Visibility.Visible || HasSavedPermissions;
        var label = permissionsOffered ? $"Permissions · {mode} · Debugging: {debugging}" : "Task options";
        if (delegation != null)
            label += $" · Delegation: {delegation.Name}";
        if (delegation?.Id != null) label += $" · {workspace.Name}";
        if (SessionAccess != null) label = CheckoutSettings.Describe(SessionAccess) + " · " + label;
        ToolTipService.SetToolTip(Permissions, label);
        AutomationProperties.SetName(Permissions, label);

        PermissionsHint.Text = PermissionHint(permissionsOffered, saved);
    }

    private string PermissionHint(bool permissionsOffered, CodePermissions? saved)
    {
        var hint = (CanChoosePermissions, access?.SessionPermissions) switch
        {
            (false, _) => "Queued messages use saved permissions. Revoking permissions does not resolve a pending request.",
            (_, true) => "Changes apply when you send. Queued messages use saved session permissions.",
            _ => "This turns off after you send."
        };
        if (SessionAccess == "read")
            hint = detail == null ? "Choose access before you start. Follow-ups keep the same access." : "This session is read only.";
        else if (!permissionsOffered)
            hint = detail == null
                ? "Choose how agents work before starting this task. Follow-ups keep the same settings."
                : "This task keeps the settings chosen when it started.";
        else if (HasSavedPermissions)
        {
            var current = saved?.AutoApprove is true ? "Auto" : "Ask";
            var scope = saved?.Debug is true ? "on" : "off";
            hint = $"Saved: {current} · Debugging {scope}. {hint}";
        }
        return hint;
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
