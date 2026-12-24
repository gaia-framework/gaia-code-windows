using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Net;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private ReviewModel review => ViewModel.Review;
    private bool paneOpen = true;
    private bool expanded;
    private bool folded;
    private bool rangeOffered;
    private bool sidePending;
    private long sideRequest;

    private void AdjustLayout(object sender, SizeChangedEventArgs args) => LayoutPanes();

    private void LayoutPanes()
    {
        if (CanvasGrid == null || Body == null || Thread == null) return;
        bool visible = detail != null && paneOpen && (!detail.InProgress || CanvasGrid.ActualWidth >= 950);
        bool twoColumns = visible && !expanded && CanvasGrid.ActualWidth >= 950;
        Thread.Visibility = Show(!visible || twoColumns);
        Body.Visibility = Show(visible);
        CanvasGrid.ColumnDefinitions[0].Width = visible && !twoColumns ? new GridLength(0) : new GridLength(4, GridUnitType.Star);
        CanvasGrid.ColumnDefinitions[1].Width = visible ? new GridLength(6, GridUnitType.Star) : new GridLength(0);
        Expand.Visibility = Show(CanvasGrid.ActualWidth >= 950);
        ExpandGlyph.Glyph = expanded ? "\uE73F" : "\uE740";
        ToolTipService.SetToolTip(Expand, expanded ? "Restore split view" : "Expand workspace panel");
        FilePanel.OpenPaneLength = Math.Clamp(Body.ActualWidth - 24, 180, 300);
        FilePanel.DisplayMode = Body.ActualWidth >= 820 ? SplitViewDisplayMode.Inline : SplitViewDisplayMode.Overlay;
    }

    private void OpenPane(object sender, RoutedEventArgs args)
    {
        if (dirty || busy) return;
        View.SelectedItem = View.Items[0];
        paneOpen = true;
        LayoutPanes();
        UpdateTerminal();
    }

    private void OpenCheckOutput(object sender, RoutedEventArgs args)
    {
        if (busy || dirty || detail == null) return;
        paneOpen = true;
        View.SelectedItem = ChecksTab;
        DisplayPanel();
        LayoutPanes();
        Checks.ChangeView(null, 0, null, true);
        Checks.Focus(FocusState.Programmatic);
    }

    private void UpdateReviewChecks()
    {
        if (CheckCard == null || RunFromChecks == null) return;
        var status = ViewModel.Conversation.Checks;
        bool ready = detail?.State == "review";
        bool canRun = access?.Allows(detail, "rerun") == true;
        bool missing = status.Outcome == CheckOutcome.Missing;
        CheckCard.Visibility = Show(ready);
        CheckFailure.Visibility = Show(status.Outcome == CheckOutcome.Failed);
        CheckSuccess.Visibility = Show(status.Outcome == CheckOutcome.Passed && !stale);
        CheckUnfinished.Visibility = Show(status.Outcome == CheckOutcome.Incomplete);
        CheckMissing.Visibility = Show(missing || stale && status.Outcome == CheckOutcome.Passed);
        CheckHeading.Text = OutputHeading.Text = stale ? $"Last review · {status.Heading}" : status.Heading;
        CheckAdvice.Text = OutputAdvice.Text = ready ? status.Guidance(canRun, stale)
            : detail?.InProgress == true ? "Wait for the current task to finish. Any results below are from the previous review."
            : "Open a task ready for review to run checks.";
        ViewOutput.Visibility = Show(!missing);
        ViewOutput.Content = status.HasOutput ? "View check output" : "View check details";
        ViewOutput.IsEnabled = !busy && !dirty;
        RunFromChecks.Visibility = Show(canRun);
        RunFromChecks.IsEnabled = !dirty && !busy && !requiresRefresh;
        RunFromChecks.Content = missing ? "Run checks" : "Rerun checks";
        Rerun.Content = RunFromChecks.Content;
    }

    private void ExpandPane(object sender, RoutedEventArgs args)
    {
        expanded = !expanded;
        LayoutPanes();
    }

    private void ClosePane(object sender, RoutedEventArgs args)
    {
        paneOpen = false;
        expanded = false;
        LayoutPanes();
        UpdateTerminal();
    }

    private void ToggleTree(object sender, RoutedEventArgs args) => FilePanel.IsPaneOpen = !FilePanel.IsPaneOpen;

    private static TreeViewNode Node(FolderItem item)
        => new() { Content = item, HasUnrealizedChildren = item.Children.Length != 0 };

    private void ExpandFolder(TreeView sender, TreeViewExpandingEventArgs args)
    {
        if (!args.Node.HasUnrealizedChildren || args.Node.Content is not FolderItem item) return;
        foreach (var child in item.Children) args.Node.Children.Add(Node(child));
        args.Node.HasUnrealizedChildren = false;
    }

    private void TreeInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (busy || dirty || listing != null || args.InvokedItem is not TreeViewNode node ||
            node.Content is not FolderItem { Path: { } path }) return;
        if (FilePanel.DisplayMode == SplitViewDisplayMode.Overlay)
            FilePanel.IsPaneOpen = false;
        Paths.SelectedItem = path;
    }

    private void ResetReview(CodeSession? live)
    {
        RangeBar.Visibility = Visibility.Collapsed;
        RangeFrom.ItemsSource = RangeTo.ItemsSource = null;
        rangeOffered = OffersRange;
        Scope.ItemsSource = rangeOffered ? ReviewModel.Scopes.Append(new ReviewScope("range", "Revision range")).ToArray() : ReviewModel.Scopes;
        Scope.Visibility = Show(access?.ReviewScopes == true && live is { State: "review" });
        Scope.SelectedIndex = 0;
        ApplyReview(live?.Review, "branch");
        ShowReview.Content = live?.Review == null ? "Open workspace" : $"Review changes   ·   {review.Totals}";
    }

    private bool CanStage => !stale && Interactive && access?.ReviewScopes == true &&
        access.Targets?.Any(target => target.Id == detail?.TargetId && target.Interactive) == true;

    private void ApplyReview(CodeReview? value, string key, string? reason = null)
    {
        review.Replace(value, key);
        string? action = !CanStage ? null : key switch
        {
            "staged" => "Unstage",
            "unstaged" => "Stage",
            _ => null
        };
        Patch.LoadFiles(review.Files, action, reason, access?.CanStageHunks(detail) == true);
        Changes.Text = review.Totals;
        folded = false;
        Fold.Visibility = Show(review.Files.Length > 0);
        Fold.Content = "Collapse all";
    }

    private void FoldFiles(object sender, RoutedEventArgs args)
    {
        folded = !folded;
        Patch.FoldAll(folded);
        Fold.Content = folded ? "Expand all" : "Collapse all";
    }

    private async void ScopeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (busy || rendering || detail == null || Scope.SelectedItem is not ReviewScope item) return;
        await GuardedAsync(() => ReadScopeAsync(item.Key));
    }

    private async Task ReadScopeAsync(string key)
    {
        if (connection == null || detail?.State != "review" || access?.ReviewScopes != true) return;
        RangeBar.Visibility = Show(key == "range" && OffersRange);
        if (key == "range")
        {
            if (!OffersRange) return;
            var revisions = SavedRevision.For(detail);
            RangeFrom.ItemsSource = RangeTo.ItemsSource = revisions;
            RangeFrom.SelectedIndex = 0;
            RangeTo.SelectedIndex = revisions.Length - 1;
            await ReadRangeAsync();
            return;
        }
        ApplyReview(null, key, "Loading changes…");
        try
        {
            var result = await connection.DiffAsync(detail.Id, key);
            ApplyReview(result, key);
        }
        catch (GaiaApiException error) when (key == "last" && error.StatusCode == HttpStatusCode.NotFound)
        {
            ApplyReview(null, key, "A last-turn diff isn’t available for this session.");
        }
    }

    private async void StageRequested(CodeDiffFile file, string label, string? range)
    {
        if (!Interactive || dirty || requiresRefresh || detail?.Review == null || connection == null ||
            review.Evidence is not { } comparison || !review.Files.Any(item => ReferenceEquals(item, file))) return;
        if (range != null && access?.CanStageHunks(detail) != true) return;
        var action = label == "Stage" ? "stage" : "unstage";
        if (!CanStage ||
            (action == "stage" ? review.Scope != "unstaged" : review.Scope != "staged")) return;

        var key = review.Scope;
        await GuardedAsync(async () =>
        {
            var result = range == null
                ? await connection.Sessions.ActAsync(Guid.NewGuid(), detail, action, path: file.Path)
                : await connection.Sessions.ChangeHunkAsync(Guid.NewGuid(), access!, detail, comparison, key, file.Path, range);
            Accept(result);
            Scope.SelectedItem = ReviewModel.Scopes.Single(scope => scope.Key == key);
            await ReadScopeAsync(key);
        });
    }

    private async Task LoadSideAsync()
    {
        if (connection == null || detail == null || access?.SideChat != true || sidePending) return;
        RenderQuestions(await connection.SideDiscussionAsync(detail.Id));
    }

    private void RenderQuestions(CodeDiscussion discussion)
    {
        SideTranscript.Text = string.Join("\n\n", (discussion.Messages ?? []).OfType<CodeQuestion>()
            .Select(pair => $"You\n{pair.Question}\n\nGAIA\n{pair.Answer}"));
    }

    private async void AskQuestion(object sender, RoutedEventArgs args)
    {
        if (sidePending || connection == null || detail == null || access?.SideChat != true ||
            string.IsNullOrWhiteSpace(Question.Text)) return;

        var session = detail.Id;
        var turn = ++sideRequest;
        sidePending = true;
        Question.IsEnabled = false;
        var previous = SideTranscript.Text;
        SideTranscript.Text += "\n\nWaiting for an answer…";
        try
        {
            var result = await connection.AskAsync(session, Guid.NewGuid(), Question.Text.Trim());
            if (turn != sideRequest || closed) return;
            Question.Text = "";
            RenderQuestions(result);
        }
        catch (Exception ex) when (IsTransportError(ex))
        {
            if (turn != sideRequest || closed) return;
            SideTranscript.Text = previous;
            Warn("Couldn’t confirm an answer. Check the discussion before sending again.");
        }
        finally
        {
            if (turn == sideRequest && !closed)
            {
                sidePending = false;
                Question.IsEnabled = true;
            }
        }
    }
}
