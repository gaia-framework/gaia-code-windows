using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System.Net;
using System.Text.Json;
using Windows.System;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private CheckoutSettings Checkout => ViewModel.Checkout;
    private bool updatingCheckout;
    private readonly WorkbenchOperation branchRequest = new();
    private string branchNotice = "";

    private TaskBranchSettings BranchSelection(CodeTarget? target)
    {
        var start = Checkout.Value.BaseBranch;
        var baseTarget = start != null && target != null ? target with { Branch = start } : target;
        return TaskBranchSettings.For(baseTarget, access is { CustomBranches: true }, TaskBranch.Text);
    }

    private void RefreshBranchOptions()
    {
        if (BranchCaption == null) return;
        var target = ChoosingRepository ? Target.SelectedItem as CodeTarget : null;
        if (ChoosingRepository) Checkout.Select(target);
        var choice = BranchSelection(target);
        var options = Checkout.Value;
        var canName = access is { CustomBranches: true } || choice.Name != null;
        var visible = ChoosingRepository && (canName || target?.RelatedTargetIds?.Length > 0 ||
            target?.BaseBranches?.Length > 1 || options.BaseBranch != null || options.AdditionalTargetIds != null);
        BranchOptions.Visibility = BranchSummary.Visibility = Show(visible);
        var issue = choice.Issue ?? (target == null ? null : Checkout.Issue(target, access));
        BranchCaption.Text = (options.BaseBranch == null ? "" : $"From {options.BaseBranch} → ") +
            choice.Caption + (options.AdditionalTargetIds == null ? "" : " · " + RepositoryScopeText()) +
            (issue == null ? "" : " · Needs attention");
        BranchBase.Text = options.BaseBranch ?? target?.Branch ?? "Choose a repository first.";
        ToolTipService.SetToolTip(BranchSelector, BranchBase.Text);
        AutomationProperties.SetName(BranchSelector, $"Starting branch, {BranchBase.Text}");
        BranchIssue.Text = issue ?? "";
        BranchIssue.Visibility = Show(issue != null);
        TaskBranch.Visibility = AutomaticBranch.Visibility = Show(canName);
        BranchHint.Visibility = Show(canName && issue == null);
        AutomaticBranch.IsEnabled = choice.Name != null;
        BranchDone.IsEnabled = issue == null;
        if (!visible && BranchFlyout.IsOpen) BranchFlyout.Hide();
    }

    private void BranchChanged(object sender, TextChangedEventArgs args) => RefreshBranchOptions();

    private async Task LoadStartingBranchesAsync()
    {
        FocusWorkspaceOptions();
        if (Target.SelectedItem is not CodeTarget target || connection is not { } peer) return;
        using var request = branchRequest.Start(TimeSpan.FromSeconds(12));
        BranchLoading.IsActive = true;
        BranchLoading.Visibility = Visibility.Visible;
        var (result, legacy) = await ReadBranchesAsync(peer, target.Id, request.Token);
        if (!request.Finish() || closed) return;
        BranchLoading.IsActive = false;
        BranchLoading.Visibility = Visibility.Collapsed;
        if (connection != peer || !ChoosingRepository || Target.SelectedItem is not CodeTarget current ||
            current.Id != target.Id || current.Branch != target.Branch) return;
        var live = Checkout.UpdateBranches(current, result);
        branchNotice = (live, result, legacy) switch
        {
            (true, { Truncated: true }, _) => "Only the first available branches are listed.",
            (false, _, false) => "Couldn’t refresh branches. Showing configured choices.",
            _ => ""
        };
        RefreshStartingBranches(current);
        RefreshBranchOptions();
    }

    private void FocusWorkspaceOptions()
    {
        if (this.BranchSelector.IsEnabled) BranchSelector.Focus(FocusState.Programmatic);
        else if (BranchDone.IsEnabled) BranchDone.Focus(FocusState.Programmatic);
        else if (TaskBranch.Visibility == Visibility.Visible) TaskBranch.Focus(FocusState.Programmatic);
    }

    private static async Task<(CodeBranches? Branches, bool Legacy)> ReadBranchesAsync(
        CodeConnection peer, string target, CancellationToken token)
    {
        try
        {
            return (await peer.Sessions.BranchesAsync(target, token), false);
        }
        catch (GaiaApiException error) when (error.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)
        {
            return (null, true);
        }
        catch (Exception error) when (error is HttpRequestException or GaiaApiException or JsonException or
            OperationCanceledException or InvalidOperationException)
        {
            // Retain configured choices when this read fails. Never change the user's selected branch.
            return (null, false);
        }
    }

    private void CloseBranchPicker()
    {
        BranchChoices.Hide();
        branchRequest.Reset();
        BranchLoading.IsActive = false;
        BranchLoading.Visibility = Visibility.Collapsed;
    }

    private void PrepareBranchChoices()
    {
        BranchList.Width = Math.Max(180, BranchSelector.ActualWidth - 2);
        // Use whole WinUI rows at the default text scale and keep room for the search field.
        StartingBranch.MaxHeight = Math.Clamp(Math.Floor(Frame.ActualHeight / 115), 2, 5) * 40;
        BranchSearch.Text = "";
        if (Target.SelectedItem is CodeTarget target) RefreshStartingBranches(target);
    }

    private void FocusBranchChoices()
    {
        if (this.BranchSearch.Visibility == Visibility.Visible) BranchSearch.Focus(FocusState.Programmatic);
        else StartingBranch.Focus(FocusState.Programmatic);
    }

    private void SearchStartingBranches(object sender, TextChangedEventArgs args)
    {
        if (!updatingCheckout && Target.SelectedItem is CodeTarget target)
            RefreshStartingBranches(target);
    }

    private void RefreshStartingBranches(CodeTarget target)
    {
        var prior = updatingCheckout;
        updatingCheckout = true;
        try
        {
            var branches = Checkout.StartingBranches(target);
            var search = branches.Length > 4;
            BranchSearch.Visibility = Show(search);
            var query = search ? BranchSearch.Text.Trim() : "";
            var matches = query.Length == 0 ? branches :
                branches.Where(branch => branch.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
            StartingBranch.ItemsSource = matches;
            var selected = Checkout.Value.BaseBranch ?? target.Branch;
            StartingBranch.SelectedItem = selected;
            BranchSelector.IsEnabled = branches.Length > 1 || Checkout.Value.BaseBranch != null;
            StartingBranch.Visibility = Show(matches.Length > 0);
            if (StartingBranch.SelectedIndex >= 0) StartingBranch.ScrollIntoView(selected);
            BranchMatches.Visibility = Show(search);
            BranchMatches.Text = matches.Length switch
            {
                0 => "No matching branches",
                1 => "1 branch",
                _ => $"{matches.Length} branches"
            };
            BranchNotice.Text = branchNotice;
            BranchNotice.Visibility = Show(BranchNotice.Text.Length > 0);
        }
        finally { updatingCheckout = prior; }
    }

    private void BranchSearchKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (StartingBranch.Items.Count == 0 || args.Key is not (VirtualKey.Enter or VirtualKey.Down)) return;
        args.Handled = true;
        if (args.Key == VirtualKey.Enter && StartingBranch.Items.Count == 1)
            SelectStartingBranch((string)StartingBranch.Items[0]);
        else StartingBranch.Focus(FocusState.Keyboard);
    }

    private string RepositoryScopeText() => Checkout.Value.AdditionalTargetIds switch
    {
        null => "All eligible repositories",
        { Count: 0 } => "Only this repository",
        { Count: 1 } => "1 additional repository",
        var ids => $"{ids.Count} additional repositories"
    };

    private void PrepareWorkspaceSettings()
    {
        if (Target.SelectedItem is not CodeTarget target) return;
        BranchSheet.Width = Math.Clamp(Frame.ActualWidth - 46, 230, 390);
        BranchScroll.MaxHeight = Math.Clamp(Frame.ActualHeight - 92, 170, 560);
        updatingCheckout = true;
        try
        {
            branchNotice = "";
            BranchSearch.Text = "";
            RefreshStartingBranches(target);
            var choices = CheckoutSettings.Eligible(target, access);
            var included = Checkout.Value.AdditionalTargetIds;
            MoreRepositories.Visibility = Show(choices.Length > 0 || included != null);
            RepositoryChoices.ItemsSource = choices;
            RepositoryChoices.SelectedItems.Clear();
            AllEligible.IsChecked = included == null;
            RepositoryChoices.IsEnabled = included != null;
            foreach (var item in choices.Where(item => (included ?? []).Contains(item.Id)))
                RepositoryChoices.SelectedItems.Add(item);
            RepositoryScope.Text = RepositoryScopeText();
        }
        finally { updatingCheckout = false; }
    }

    private void ChooseStartingBranch(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is string start) SelectStartingBranch(start);
    }

    private void SelectStartingBranch(string start)
    {
        if (updatingCheckout || !ChoosingRepository || Target.SelectedItem is not CodeTarget target || !BranchChoices.IsOpen) return;
        if (!Checkout.StartingBranches(target).Contains(start)) return;
        Checkout.SetBase(start == target.Branch ? null : start);
        RefreshBranchOptions();
        BranchChoices.Hide();
    }

    private void UseEligibleRepositories(object sender, RoutedEventArgs args) => ChangeRepositoryScope();

    private void SelectAdditionalRepositories(object sender, SelectionChangedEventArgs args) => ChangeRepositoryScope();

    private void ChangeRepositoryScope()
    {
        if (updatingCheckout || !BranchFlyout.IsOpen || !ChoosingRepository) return;
        var pick = !AllEligible.IsChecked.GetValueOrDefault();
        RepositoryChoices.IsEnabled = pick;
        Checkout.SetRepositories(pick ? RepositoryChoices.SelectedItems.OfType<CodeTarget>()
            .Select(item => item.Id).Order(StringComparer.Ordinal).ToArray() : null);
        RepositoryScope.Text = RepositoryScopeText();
        RefreshBranchOptions();
    }

    private void ResetTaskBranch(object sender, RoutedEventArgs args)
    {
        this.TaskBranch.Text = "";
        BranchFlyout.Hide();
    }

    private void CloseBranchOptions(object sender, RoutedEventArgs args) => this.BranchFlyout.Hide();

    private void BranchKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter) return;
        args.Handled = true;
        if (this.BranchDone.IsEnabled) BranchFlyout.Hide();
    }
}
