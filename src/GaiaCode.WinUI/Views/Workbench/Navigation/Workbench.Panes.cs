using GaiaCode.Models;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Net;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private TabViewItem ChecksTab => View.Items[1];
    private TabViewItem FilesTab => View.Items[2];
    private TabViewItem AppTab => View.Items[3];
    private TabViewItem TerminalTab => View.Items[4];
    private TabViewItem SideTab => View.Items[5];
    private TabViewItem BrowserTab => View.Items[6];

    private ReviewViewModel review => ViewModel.Review;
    private bool paneOpen = true;
    private bool expanded;
    private bool requestedPane;
    private bool folded;
    private bool rangeOffered;
    private bool sidePending;
    private long sideRequest;

    private const double DefaultSplit = 0.47;
    private double split = DefaultSplit;

    private void ResetSplit()
    {
        split = DefaultSplit;
        LayoutPanes();
    }

    private void ResizeSplit(double change)
    {
        double width = CanvasGrid.ActualWidth;
        if (width < 950 || expanded || !paneOpen) return;
        split = Math.Clamp(Thread.ActualWidth + change, 390, width - 470) / width;
        LayoutPanes();
    }

    private void AdjustLayout(object sender, SizeChangedEventArgs args) => LayoutPanes();

    private bool WaitingForReview => detail is { Review: null } && !Interactive && !SupportsShell &&
        !ViewModel.Related.Visible;
    private bool BrowserAvailable => access?.OffersBrowser(detail) is true;
    private bool WorkspaceAvailable => detail != null && (!WaitingForReview || access?.SideChat is true || BrowserAvailable);

    private void UpdateComposerLimit()
    {
        if (ComposerViewport == null || QuestionCard == null) return;

        // The repository chooser and composer share the entire new-task page.
        // Reserving room for a missing conversation hides Send behind an unnecessary scroll.
        if (detail == null)
        {
            ComposerViewport.MaxHeight = double.PositiveInfinity;
            return;
        }

        var height = CanvasGrid.ActualHeight;
        // Reviewing several answers takes more room than editing one. Preserve the
        // conversation above it and let oversized content scroll in one viewport.
        var question = QuestionCard.Visibility == Visibility.Visible;
        var fraction = question && ReviewingAnswers ? 0.77 : 0.68;
        var max = Math.Min(height - (question ? 128 : 200), height * fraction);
        ComposerViewport.MaxHeight = question || ApprovalCard.Visibility == Visibility.Visible ||
            Queued.Visibility == Visibility.Visible || ViewModel.Attachments.HasItems
            ? Math.Max(160, max)
            : double.PositiveInfinity;
    }

    private void LayoutPanes()
    {
        if (CanvasGrid == null || Body == null || Thread == null) return;
        UpdateComposerLayout();
        UpdateComposerLimit();

        bool visible = ShouldShowWorkspace();
        bool twoColumns = visible && !expanded && CanvasGrid.ActualWidth >= 950;
        OpenSessions.Visibility = Show(!Workspace.IsPaneOpen);
        PaneSessions.Visibility = Show(!Workspace.IsPaneOpen && !twoColumns);
        Thread.Visibility = Show(!visible || twoColumns);
        if (CallStrip != null)
            Grid.SetColumn(CallStrip, visible && !twoColumns ? 1 : 0);
        Body.Visibility = Show(visible);
        ResumeTools.Visibility = Show(WorkspaceAvailable && !visible);
        if (Divider != null) Divider.Visibility = Show(twoColumns);
        var threadWidth = new GridLength(visible ? 0 : 1, GridUnitType.Star);
        CanvasGrid.ColumnDefinitions[0].Width = twoColumns
            ? new GridLength(Math.Clamp(CanvasGrid.ActualWidth * split, 390, CanvasGrid.ActualWidth - 470))
            : threadWidth;
        CanvasGrid.ColumnDefinitions[1].Width = new GridLength(visible ? 1 : 0, GridUnitType.Star);
        Expand.Visibility = Show(CanvasGrid.ActualWidth >= 950);
        LayoutWorkspaceTabs(visible);
        SyncBrowser();
    }

    private bool ShouldShowWorkspace()
    {
        if (!WorkspaceAvailable || !paneOpen) return false;

        // A stopped run may have no review at all. Keep the conversation in view.
        if (WaitingForReview)
            return View.SelectedItem == SideTab || View.SelectedItem == BrowserTab;

        return requestedPane || expanded || CanvasGrid.ActualWidth >= 950 ||
            View.SelectedItem != View.Items[0] || review.Scope != "branch";
    }

    private void LayoutWorkspaceTabs(bool visible)
    {
        // Keep every tab reachable when the navigation and close buttons would crowd it out.
        bool compact = visible && Body.ActualWidth is > 0 and < 510;
        CompactPaneTitle.Visibility = Show(compact);
        Grid.SetRow(View, compact ? 1 : 0);
        Grid.SetColumn(View, compact ? 0 : 1);
        Grid.SetColumnSpan(View, compact ? 4 : 1);
        ExpandGlyph.Glyph = expanded ? "\uE73F" : "\uE740";
        ToolTipService.SetToolTip(Expand, expanded ? "Restore split view" : "Expand workspace panel");
        FilePanel.OpenPaneLength = Math.Clamp(Body.ActualWidth - 24, 180, 300);
        FilePanel.DisplayMode = Body.ActualWidth >= 820 ? SplitViewDisplayMode.Inline : SplitViewDisplayMode.Overlay;

    }

    private void ReopenTools(object sender, RoutedEventArgs args)
    {
        if (WaitingForReview && View.SelectedItem != BrowserTab)
            View.SelectedItem = access?.SideChat is true ? SideTab : BrowserTab;

        requestedPane = true;
        paneOpen = true;
        LayoutPanes();
        DisplayPanel();
    }

    private void OpenPane(object sender, RoutedEventArgs args)
    {
        if (dirty || busy) return;
        var activeTab = access?.SideChat is true ? SideTab : BrowserTab;
        View.SelectedItem = WaitingForReview ? activeTab : View.Items[0];
        ReopenTools(sender, args);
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
        ViewModel.SetPrimaryWorktreeStale(stale);
        UpdateRepositoryList();
        var status = ViewModel.Conversation.Checks;
        bool ready = detail is { State: "review", ChatOnly: false };
        bool canRun = access?.Allows(detail, "rerun") is true;
        bool missing = status.Outcome == CheckOutcome.Missing;
        CheckCard.Visibility = Show(ready && !ViewModel.Related.Visible);
        CheckFailure.Visibility = Show(status.Outcome == CheckOutcome.Failed);
        CheckSuccess.Visibility = Show(status.Outcome == CheckOutcome.Passed && !stale);
        CheckUnfinished.Visibility = Show(status.Outcome == CheckOutcome.Incomplete);
        CheckMissing.Visibility = Show(missing || stale && status.Outcome == CheckOutcome.Passed);
        CheckHeading.Text = OutputHeading.Text = stale ? $"Last review · {status.Heading}" : status.Heading;
        CheckAdvice.Text = OutputAdvice.Text = (ready, detail?.InProgress) switch
        {
            (true, _) => status.Guidance(canRun, stale),
            (_, true) => "Wait for the current task to finish. Any results below are from the previous review.",
            _ => "Open a completed task to run checks."
        };
        CheckAdvice.Visibility = Show(stale || status.PartialReview || status.Outcome != CheckOutcome.Passed);
        ViewOutput.Visibility = Show(!missing);
        ViewOutput.Content = "View checks";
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
        requestedPane = false;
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
        if (closed || !args.Node.HasUnrealizedChildren || args.Node.Content is not FolderItem item) return;
        foreach (var child in item.Children) args.Node.Children.Add(Node(child));
        args.Node.HasUnrealizedChildren = false;
    }

    private void TreeInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (busy || !CanSwitchFile || listing.IsPending || args.InvokedItem is not TreeViewNode node ||
            node.Content is not FolderItem { Path: { } path }) return;
        if (FilePanel.DisplayMode == SplitViewDisplayMode.Overlay)
            FilePanel.IsPaneOpen = false;
        Paths.SelectedItem = path;
    }

    private void FitReviewControls(object sender, SizeChangedEventArgs args)
    {
        RepositoryScroll.MaxHeight = Math.Clamp(args.NewSize.Height * 0.45, 116, 385);
        // Keep both revision selectors readable beside the full change count on narrow panes.
        bool compact = args.NewSize.Width < 430;
        Grid.SetRow(Changes, compact ? 1 : 0);
        Grid.SetColumn(Changes, compact ? 0 : 1);
        Grid.SetColumnSpan(Changes, compact ? 5 : 1);
        Changes.Margin = compact ? new Thickness(0, 4, 0, 0) : new Thickness();

        Grid.SetRow(CompareRange, compact ? 1 : 0);
        Grid.SetColumn(CompareRange, compact ? 0 : 2);
        Grid.SetColumnSpan(CompareRange, compact ? 3 : 1);
        CompareRange.Margin = compact ? new Thickness(0, 8, 0, 0) : new Thickness(8, 0, 0, 0);
    }

    private void ResetReview(CodeSession? live)
    {
        RangeBar.Visibility = Visibility.Collapsed;
        RangeFrom.ItemsSource = RangeTo.ItemsSource = null;
        rangeOffered = OffersRange;
        Scope.ItemsSource = rangeOffered ? ReviewViewModel.Scopes.Append(new ReviewScope("range", "Revision range")).ToArray() : ReviewViewModel.Scopes;
        Scope.Visibility = Show(access?.ReviewScopes is true && live is { State: "review" });
        Scope.SelectedIndex = 0;
        ApplyReview(live?.Review, "branch");
        var browserOnly = BrowserAvailable && access?.SideChat is not true;
        (ReviewIcon.Glyph, ReviewLabel.Text) = (WaitingForReview, browserOnly) switch
        {
            (true, true) => ("\uE774", "Open browser"),
            (true, false) => ("\uE8BD", "Open side chat"),
            _ when live?.Review == null => ("\uE8A5", "Open workspace"),
            _ when review.Files.Length == 0 => ("\uE8A5", "Open workspace · No file changes"),
            _ => ("\uE8A5", $"Review changes   ·   {review.Totals}")
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ShowReview, ReviewLabel.Text);
    }

    private bool CanStage => !stale && Interactive && access?.ReviewScopes is true &&
        access.Targets?.Any(target => target.Id == detail?.TargetId && target.Interactive) is true;

    private void ApplyReview(CodeReview? value, string key, string? reason = null)
    {
        review.Replace(value, key);
        string? action = !CanStage ? null : key switch
        {
            "staged" => "Unstage",
            "unstaged" => "Stage",
            _ => null
        };
        Patch.LoadFiles(review.Files, action, reason, access?.CanStageHunks(detail) is true, CanCommentOnFile);
        PathFilter.Text = "";
        PathFilter.Visibility = Show(review.Files.Length > 1);
        JumpList.ItemsSource = review.Files;
        NoFiles.Visibility = Visibility.Collapsed;
        FileJump.Visibility = Show(review.Files.Length > 0);
        Changes.Text = review.Totals;
        Fold.Visibility = Show(review.Files.Length > 0);
        UpdateFold(false);
    }

    private void ChangeDiffOptions(object sender, RoutedEventArgs args) => UpdateDiff();

    private void UpdateDiff()
    {
        var options = new DiffOptions(SplitDiff.IsChecked, WrapDiff.IsChecked, WordDiff.IsChecked,
            TrimDiff.IsChecked, ImportsDiff.IsChecked);
        Patch.Configure(options);
        DiffNotice.Visibility = Show(options.Filtered);
    }

    private void ClearDiffFilters(object sender, RoutedEventArgs args)
    {
        TrimDiff.IsChecked = ImportsDiff.IsChecked = false;
        UpdateDiff();
    }

    private void ResetDiffOptions(object sender, RoutedEventArgs args)
    {
        SplitDiff.IsChecked = false;
        WrapDiff.IsChecked = WordDiff.IsChecked = true;
        ClearDiffFilters(sender, args);
    }

    private void FoldFiles(object sender, RoutedEventArgs args)
    {
        UpdateFold(!folded);
        Patch.FoldAll(folded);
    }

    private void UpdateFold(bool allFolded)
    {
        folded = allFolded;
        var label = folded ? "Expand all diffs" : "Collapse all diffs";
        FoldIcon.Glyph = folded ? "\uE70D" : "\uE70E";
        ToolTipService.SetToolTip(Fold, label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Fold, label);
    }

    private void FilterChangedFiles(object sender, TextChangedEventArgs args)
    {
        if (JumpList == null || NoFiles == null) return;
        var query = PathFilter.Text.Trim();
        var matches = query.Length == 0 ? review.Files : review.Files.Where(file =>
            file.Label.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            file.Path.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        JumpList.ItemsSource = matches;
        NoFiles.Visibility = Show(matches.Length == 0);
    }

    private void JumpToFile(object sender, ItemClickEventArgs args)
    {
        FileJump.Flyout.Hide();
        if (args.ClickedItem is CodeDiffFile file) Patch.Reveal(file);
    }

    private bool CanCommentOnFile(CodeDiffFile file) =>
        !stale && !requiresRefresh && access?.Allows(detail, "comment") is true &&
        review.CanAnnotate(detail?.Review, file);

    private sealed record CommentTarget(int? Line, string Caption);

    private void CommentOnFile(CodeDiffFile file) =>
        Observe(CommentOnFileAsync(file), "Couldn’t confirm the review comment. Refresh before trying again.");

    private async Task CommentOnFileAsync(CodeDiffFile file)
    {
        if (busy || dirty || connection == null || detail == null || !CanCommentOnFile(file)) return;
        var session = detail;
        var peer = connection;
        var options = CommentLocations(file);

        var location = new ComboBox
        {
            Header = "Location",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = options.Select(option => option.Caption).ToArray(),
            SelectedIndex = 0
        };
        var message = new TextBox
        {
            Header = "Session note",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 90,
            MaxHeight = 180
        };
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(Label(file.Path));
        panel.Children.Add(location);
        panel.Children.Add(message);
        panel.Children.Add(Label("This note stays in the GAIA session. It won’t be posted to GitHub."));
        var dialog = ReadDialog("Add session note", panel);
        dialog.PrimaryButtonText = "Save note";
        dialog.CloseButtonText = "Cancel";
        dialog.DefaultButton = ContentDialogButton.None;
        dialog.IsPrimaryButtonEnabled = false;
        message.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(message.Text);

        await GuardedAsync(async () =>
        {
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || closed ||
                location.SelectedIndex < 0) return;

            var target = options[location.SelectedIndex];
            if (peer != connection || detail != session || !CanCommentOnFile(file))
            {
                Warn("The review changed. Refresh the file before commenting.");
                return;
            }

            var updated = await peer.Sessions.ActAsync(Guid.NewGuid(), session, "comment",
                message.Text.Trim(), file.Path, target.Line);
            if (!closed && peer == connection && detail == session) Accept(updated);
        });
    }

    private static List<CommentTarget> CommentLocations(CodeDiffFile file)
    {
        var options = new List<CommentTarget> { new(null, "Entire file") };
        foreach (var row in file.Lines)
        {
            if (int.TryParse(row.After, out var line) && line > 0)
            {
                var excerpt = row.Text.Trim();
                if (excerpt.Length > 80) excerpt = excerpt[..80] + "…";
                options.Add(new(line, $"Line {line}   {excerpt}"));
            }
        }
        return options;
    }

    private async void ScopeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (busy || rendering || detail == null || Scope.SelectedItem is not ReviewScope item) return;
        await GuardedAsync(() => ReadScopeAsync(item.Key));
    }

    private async Task ReadScopeAsync(string key)
    {
        if (connection == null || detail?.State != "review" || access?.ReviewScopes is not true) return;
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

    private void StageRequested(CodeDiffFile file, string label, string? range) =>
        Observe(StageAsync(file, label, range), "Couldn’t confirm the change. Refresh the diff before trying again.");

    private async Task StageAsync(CodeDiffFile file, string label, string? range)
    {
        if (!Interactive || dirty || requiresRefresh || detail?.Review == null || connection == null ||
            review.Evidence is not { } comparison || !review.Files.Any(item => ReferenceEquals(item, file))) return;
        if (access is not { } capabilities || (range != null && !capabilities.CanStageHunks(detail))) return;
        var action = label == "Stage" ? "stage" : "unstage";
        if (!CanStage ||
            (action == "stage" ? review.Scope != "unstaged" : review.Scope != "staged")) return;

        var key = review.Scope;
        await GuardedAsync(async () =>
        {
            var result = range == null
                ? await connection.Sessions.ActAsync(Guid.NewGuid(), detail, action, path: file.Path)
                : await connection.Sessions.ChangeHunkAsync(Guid.NewGuid(), capabilities, detail,
                    new CodeHunkSelection(comparison, key, file.Path, range));
            Accept(result);
            Scope.SelectedItem = ReviewViewModel.Scopes.Single(scope => scope.Key == key);
            await ReadScopeAsync(key);
        });
    }

    private async Task LoadSideAsync()
    {
        if (connection == null || detail == null || access?.SideChat is not true || sidePending) return;
        RenderQuestions(await connection.SideDiscussionAsync(detail.Id));
    }

    private void RenderQuestions(CodeDiscussion discussion)
    {
        SideTranscript.Text = string.Join("\n\n", (discussion.Messages ?? []).OfType<CodeQuestion>()
            .Select(pair => $"You\n{pair.Question}\n\nGAIA\n{pair.Answer}"));
    }

    private async void AskQuestion(object sender, RoutedEventArgs args)
    {
        if (sidePending || connection == null || detail == null || access?.SideChat is not true ||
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
