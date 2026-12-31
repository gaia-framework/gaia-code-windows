#if GAIA_SMOKE
using Gaia.Sdk.Code;
using GaiaCode.Controls;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Text.Json;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string AnswerProperty = "answer";
    private const string WideSpacing = "Use 12 pixels";
    private const string NarrowSpacing = "Use 8 pixels";
    private const string CalendarModel = "Calendar QA";
    private const string RunHeading = "Heading";
    private const string ShowReasoningButton = "ReasoningButton";
    private const string TwoReasoningSummaries = "Reasoning (2)";
    private const string ReasoningLabelName = "ReasoningLabel";

    private sealed partial class ToolsFixture
    {
        private CodeProjects folders = new([new("team", "Team", false)], [], 0);
        public bool WithQuestions { get; init; }
        public bool LoseAnswerReceipt { get; set; }
        public int Replies { get; private set; }
        public CodeSession? Update { get; set; }
        private CodeSession CurrentSession => Update ?? task;

        private CodeProjects ProjectsReply(JsonElement payload)
        {
            if (!payload.TryGetProperty("action", out var action)) return folders;
            Ensure(payload.GetProperty("version").GetInt64() == folders.Version &&
                payload.GetProperty("projectId").GetString() == "team");
            var next = folders.Version + 1;
            return folders = action.GetString() switch
            {
                "rename" => new([new("team", payload.GetProperty("name").GetString()!, false)], folders.Items, next),
                "assign" => new(folders.Projects, [new(payload.GetProperty("sessionId").GetString()!, false, "team")], next),
                _ => throw new InvalidOperationException()
            };
        }

        private CodeSession RenameReply(JsonElement payload)
        {
            Ensure(payload.GetProperty("previousTitle").GetString() == CurrentSession.Title);
            if (folders.Items.SingleOrDefault() is { } row && row.ArchivedVersion == CurrentSession.Version)
            {
                folders = new(folders.Projects, [row with { ArchivedVersion = CurrentSession.Version + 1 }], folders.Version + 1);
            }
            return Update = CurrentSession with
            {
                Title = payload.GetProperty("title").GetString()!,
                Version = CurrentSession.Version + 1
            };
        }

        public void Archive()
        {
            var item = folders.Items.Single() with { ArchivedVersion = CurrentSession.Version };
            folders = new(folders.Projects, [item], folders.Version + 1);
        }

        private CodeSession AnswerReply(JsonElement payload)
        {
            Ensure(payload.GetProperty("questionId").GetString() == CurrentSession.Question?.Id);
            if (CurrentSession.Question?.Items != null)
                return GroupReply(payload);

            Replies++;
            Ensure(Replies switch
            {
                1 => payload.GetProperty(AnswerProperty).GetString() == WideSpacing,
                2 => payload.GetProperty("skip").GetBoolean() && !payload.TryGetProperty(AnswerProperty, out _),
                3 => payload.GetProperty(AnswerProperty).GetString() == "Leave weekends unchanged",
                _ => false
            });
            var reply = new CodeClarification(CurrentSession.Question!.Text,
                payload.TryGetProperty(AnswerProperty, out var answer) ? answer.GetString() : null);
            var turn = CurrentSession.History!.Single();
            return Update = CurrentSession with
            {
                Question = null,
                Version = CurrentSession.Version + 1,
                History = [ReplyHistory(turn, reply)]
            };
        }

        private static CodeTurn ReplyHistory(CodeTurn turn, params CodeClarification[] replies)
        {
            var existing = turn.Clarifications ?? [];
            var at = DateTimeOffset.UtcNow;
            var markers = replies.Select((reply, index) => new CodeRunEntry("clarification",
                reply.Answer == null ? "Question skipped" : "Question answered", at)
            {
                Id = $"clarification:{existing.Length + index}"
            });
            return turn with
            {
                Clarifications = [.. existing, .. replies],
                Activity = turn.Activity is { } run ? run with { Entries = [.. run.Entries, .. markers] } : null
            };
        }

        private CodeSession QueueReply(JsonElement payload)
        {
            Ensure(CurrentSession.CanQueue && payload.GetProperty("attempt").GetString() == CurrentSession.Attempt);
            Ensure(payload.GetProperty("version").GetInt64() == CurrentSession.Version);
            Ensure(payload.GetProperty("requestId").GetGuid() != Guid.Empty);
            Ensure(payload.GetProperty("reasoningEffort").GetString() == ExtraHighEffort);
            return Update = CurrentSession with
            {
                Version = CurrentSession.Version + 1,
                QueuedPrompt = payload.GetProperty("prompt").GetString(),
                QueuedReasoningEffort = payload.GetProperty("reasoningEffort").GetString(),
                QueuedModel = CurrentSession.Model
            };
        }

        private CodeSession StopReply(JsonElement payload)
        {
            Ensure(CurrentSession.CanStop && payload.GetProperty("version").GetInt64() == CurrentSession.Version);
            Ensure(CurrentSession.Attempt == payload.GetProperty("attempt").GetString());
            Ensure(payload.GetProperty("requestId").GetGuid() != Guid.Empty);
            return Update = CurrentSession with
            {
                Version = CurrentSession.Version + 1,
                State = StoppedStatus,
                Question = null
            };
        }
    }

    private async Task VerifySessionUpdatesAsync()
    {
        using var fixture = new ToolsFixture { WithQuestions = true };
        await GuardedAsync(() => ConnectAsync(fixture.Start(), "fixture"));
        timer.Stop();
        try
        {
            var start = DateTimeOffset.UtcNow.AddSeconds(-83);
            var activity = new CodeRunActivity("calendar-layout-qa", start, "running",
            [
                new("progress", "Reviewing how the calendar fits on phones.", start.AddSeconds(5)),
                new("tool", "Read src/main.js and the layout tests.", start.AddSeconds(18)),
                new("reasoning", "The mobile layout needs to fit seven days across without clipping labels.", start.AddSeconds(32)),
                new("progress", "Checking the weekday labels at narrow widths.", start.AddSeconds(62))
            ]);
            var completed = activity with
            {
                Status = CompletedStatus,
                FinishedAt = start.AddSeconds(83),
                InputTokens = 1452,
                OutputTokens = 281,
                Entries =
                [
                    .. activity.Entries,
                    new("compaction", "Context automatically compacted", start.AddSeconds(68)),
                    new("reasoning", "The existing layout check covers both phone and tablet widths.", start.AddSeconds(73)),
                    new("tool", "Ran the layout checks. All 12 passed.", start.AddSeconds(81))
                ]
            };
            var prompt = "Improve the calendar layout";
            var initial = detail! with
            {
                UpdatedAt = DateTimeOffset.UtcNow,
                Model = CalendarModel,
                ReasoningEffort = "high",
                History = [new(prompt, "Updated the narrow layout and its tests.", CalendarModel)
                    { Activity = completed, ReasoningEffort = "high" }]
            };
            Ensure(access is { Questions: true, RenameSessions: true });
            Ensure(connection is { Renewable: false });
            await VerifyRunningQuestionAsync(initial, prompt, activity);
            var master = (Button)CurrentRun.FindName(ShowReasoningButton);
            var masterLabel = (TextBlock)CurrentRun.FindName(ReasoningLabelName);
            await VerifySingleReasoningAsync(master, masterLabel, activity);
            await VerifyQueueDuringQuestionAsync(fixture);
            // The task finishes while a reply is in progress.
            fixture.Update = initial with
            {
                Version = 6,
                Message = "Ready for review.",
                Question = detail.Question,
                Compaction = new("compacted", start.AddSeconds(68))
            };
            await ReadStatusAsync(connection!, detail);
            await VerifyQuestionAtReviewAsync(fixture);
            await VerifyExpandedReasoningAsync(master, masterLabel);
            await VerifyQuestionProjectActionsAsync(fixture, initial);
            await VerifyEarlierRunAsync(completed);
            await VerifyShortWindowAsync();
            await VerifyStopWithQuestionsAsync(fixture);
        }
        finally
        {
            await DisconnectAsync();
        }

    }

    private async Task VerifyRunningQuestionAsync(CodeSession initial, string prompt, CodeRunActivity activity)
    {
        Accept(initial with
        {
            Version = 4,
            State = "running",
            History = [new(prompt, "", CalendarModel) { Activity = activity }],
            Attempt = "attempt-1",
            Review = null,
            Message = null,
            Question = new("one", "Which spacing should I use between days on a narrow calendar?", [NarrowSpacing, WideSpacing]),
            Compaction = new("compacting", DateTimeOffset.UtcNow)
        });
        Ensure(QuestionCard.Visibility == Visibility.Visible && !SendAnswer.IsEnabled);
        Ensure(ReasoningPicker.Visibility == Visibility.Visible && ModelPicker.Visibility == Visibility.Collapsed);
        ReasoningPicker.SelectedIndex = 3;
        await Task.Delay(200);
        InvokeButton(Descendants<Button>(AnswerOptions).Single(button => button.Tag as string == WideSpacing));
        await CaptureAsync("question-running", ElementTheme.Dark);
        Ensure(SendAnswer.IsEnabled && AgentAnswer.Text == WideSpacing && CompactionStatus.Text.StartsWith("Compacting"));
        Ensure(QueueIcon.Visibility == Visibility.Visible && Stop.Visibility == Visibility.Visible);
        Ensure(Send.Visibility == Visibility.Collapsed);
        Ensure(Body.Visibility == Visibility.Collapsed);
        Ensure(((TextBlock)CurrentRun.FindName(RunHeading)).Text.StartsWith("Working for "));
        Ensure(((TextBlock)CurrentRun.FindName("Latest")).Text == activity.Entries[^1].Text);
        Ensure(((RunActivityViewModel)CurrentRun.DataContext).Reasoning.All(entry => !entry.ReasoningExpanded));
        Ensure(((TextBlock)CurrentRun.FindName(ReasoningLabelName)).Text == "Reasoning");
    }

    private async Task VerifySingleReasoningAsync(Button master, TextBlock masterLabel, CodeRunActivity activity)
    {
        InvokeButton(master);
        await CaptureAsync("question-single", ElementTheme.Dark);
        Ensure(masterLabel.Text == "Reasoning");
        Ensure(AutomationProperties.GetName(master).StartsWith("Hide reasoning"));
        Ensure(Descendants<TextBlock>(CurrentRun).Any(block => block.Text == "Reasoning summary"));
        Ensure(!Descendants<Button>(CurrentRun).Any(button => button.Name == "ToggleSummary"));
        Ensure(Descendants<TextBlock>(CurrentRun).Any(row => row.Text == activity.Entries.Single(entry => entry.Kind == "reasoning").Text));
        InvokeButton(master);
        InvokeButton((Button)CurrentRun.FindName("ActivityButton"));
        var heading = (TextBlock)CurrentRun.FindName(RunHeading);
        var before = heading.Text;
        for (var tick = 0; tick < 30 && before == heading.Text; tick++)
            await Task.Delay(100);
        Ensure(heading.Text != before);
    }

    private async Task VerifyQueueDuringQuestionAsync(ToolsFixture fixture)
    {
        fixture.Update = detail;
        Prompt.Text = "Check the same layout in landscape orientation.";
        await Task.Delay(100);
        Ensure(Send.Visibility == Visibility.Visible);
        Ensure(Math.Abs(Send.TransformToVisual(Stop).TransformPoint(new Windows.Foundation.Point()).Y) < 1);
        await CaptureAsync("question-queue-draft", ElementTheme.Dark);
        InvokeButton(Send);
        for (var attempt = 0; attempt < 50 && (detail?.QueuedPrompt == null || busy); attempt++)
            await Task.Delay(50);
        Ensure(detail?.QueuedPrompt == "Check the same layout in landscape orientation." && Prompt.Text == "");
        await CaptureAsync("question-queued", ElementTheme.Dark);
        await CaptureAsync("question-queued-light", ElementTheme.Light);
        Ensure(Queued.Visibility == Visibility.Visible && Prompt.Visibility == Visibility.Collapsed);
        Ensure(detail?.QueuedReasoningEffort == ExtraHighEffort && ReasoningPicker.Visibility == Visibility.Collapsed);
        Ensure(Generation.Visibility == Visibility.Collapsed && ModelPicker.Visibility == Visibility.Collapsed);
        Ensure(AgentAnswer.Text == WideSpacing && Stop.Visibility == Visibility.Visible);
    }

    private async Task VerifyQuestionAtReviewAsync(ToolsFixture fixture)
    {
        Ensure(detail?.State == "review" && AgentAnswer.Text == WideSpacing);
        Ensure(LatestStatus.Visibility == Visibility.Collapsed && LatestAnswer.Visibility == Visibility.Visible);
        await CaptureAsync("question-review", ElementTheme.Light);
        Ensure(CompactionStatus.Visibility == Visibility.Collapsed && Queued.Visibility == Visibility.Collapsed);
        Ensure(SendArrow.Visibility == Visibility.Visible);
        Ensure(((ItemsControl)CurrentRun.FindName("Markers")).Items.Count == 1);
        Ensure(((TextBlock)CurrentRun.FindName(RunHeading)).Text == "Worked for 1m 23s");
        Ensure(((TextBlock)CurrentRun.FindName(ReasoningLabelName)).Text == TwoReasoningSummaries);
        var scale = Frame.XamlRoot.RasterizationScale;
        AppWindow.ResizeClient(new((int)(490 * scale), (int)(630 * scale)));
        await Task.Delay(300);
        paneOpen = false;
        LayoutPanes();
        await CaptureAsync("question-narrow", ElementTheme.Dark);
        Ensure(Conversation.ActualHeight > 80 && QuestionCard.ActualWidth <= Thread.ActualWidth);
        Ensure(ComposerViewport.ScrollableHeight == 0);
        AppWindow.ResizeClient(new((int)(1380 * scale), (int)(920 * scale)));
        await ClickAndWaitAsync(SendAnswer);
        Ensure(fixture.Replies == 1 && AgentAnswer.Text == "" && QuestionCard.Visibility == Visibility.Collapsed);

        fixture.Update = detail! with { Version = detail.Version + 1, Question = new("two", "Any other suggestions?", []) };
        Accept(fixture.Update);
        Ensure(AnswerOptions.Visibility == Visibility.Collapsed);
        await ClickAndWaitAsync(SkipQuestion);
        Ensure(fixture.Replies == 2 && QuestionCard.Visibility == Visibility.Collapsed);
        await CaptureAsync("question-history", ElementTheme.Light);
        Ensure(CurrentReplies.Visibility == Visibility.Collapsed && CurrentReplies.Items.Count == 0);
        Ensure(((ItemsControl)CurrentRun.FindName("Updates")).Items.Count == 0);

        async Task ClickAndWaitAsync(Button button)
        {
            InvokeButton(button);
            for (var i = 0; i < 50; i++)
            {
                await Task.Delay(50);
                if (!busy && detail?.Question == null) return;
            }
            throw new TimeoutException(button.Name);
        }
    }

    private async Task VerifyExpandedReasoningAsync(Button master, TextBlock masterLabel)
    {
        InvokeButton((Button)CurrentRun.FindName("ActivityButton"));
        InvokeButton((Button)CurrentRun.FindName(ShowReasoningButton));
        await CaptureAsync("question-expanded", ElementTheme.Dark);
        Ensure(masterLabel.Text == TwoReasoningSummaries);
        Ensure(AutomationProperties.GetName(master).StartsWith("Hide all reasoning"));
        var timeline = (ItemsControl)CurrentRun.FindName("Updates");
        Ensure(timeline.Items.Count == 9);
        Ensure(timeline.Items[7] is RunUpdate { IsClarification: true, Response: WideSpacing });
        Ensure(timeline.Items[8] is RunUpdate { IsClarification: true, Response: "Skipped" });
        Ensure(timeline.Items[2] is RunUpdate { Sequence: 1, ReasoningExpanded: true });
        Ensure(timeline.Items[5] is RunUpdate { Sequence: 2, ReasoningExpanded: true });
        var summaries = Descendants<Button>(timeline).Where(button => button.Name == "ToggleSummary").ToArray();
        Ensure(summaries.Length == 2);
        Ensure(Descendants<TextBlock>(timeline).Any(block => block.Text == "Reasoning summary 1 of 2"));
        Ensure(Descendants<TextBlock>(timeline).Any(block => block.Text == "Reasoning summary 2 of 2"));
        var scale = Frame.XamlRoot.RasterizationScale;
        AppWindow.ResizeClient(new((int)(380 * scale), (int)(830 * scale)));
        await Task.Delay(250);
        Conversation.ChangeView(null, 0, null, true);
        await CaptureAsync("reasoning-compact", ElementTheme.Light);
        VerifyReplyAlignment();
        Ensure(timeline.ActualWidth <= Conversation.ActualWidth && summaries.All(row => row.ActualWidth <= timeline.ActualWidth));
        AppWindow.ResizeClient(new((int)(1380 * scale), (int)(920 * scale)));
        await Task.Delay(250);
        InvokeButton(summaries[0]);
        Ensure(timeline.Items[2] is RunUpdate { ReasoningExpanded: false });
        Ensure(timeline.Items[5] is RunUpdate { ReasoningExpanded: true });
        Ensure(AutomationProperties.GetItemStatus(summaries[0]) == "Collapsed");
        Ensure(AutomationProperties.GetItemStatus(summaries[1]) == "Expanded");
        Ensure(masterLabel.Text == TwoReasoningSummaries);
        Ensure(AutomationProperties.GetName(master).StartsWith("Show all reasoning"));
        Ensure(AutomationProperties.GetItemStatus(master) == "1 of 2 expanded");
        await CaptureAsync("question-mixed", ElementTheme.Light);
        InvokeButton(master);
        Ensure(masterLabel.Text == TwoReasoningSummaries);
        Ensure(AutomationProperties.GetName(master).StartsWith("Hide all reasoning"));
        await CaptureDialogAsync("question-inspection", await ChooseInspectAsync(CurrentRun), inspect: async dialog =>
        {
            var disclosure = Descendants<Button>(dialog).Single(item => item.Name == "InspectReasoning");
            Ensure(disclosure.IsTabStop && AutomationProperties.GetItemStatus(disclosure) == "Collapsed");
            InvokeButton(disclosure);
            await RenderProofAsync("question-inspection-expanded", dialog);
            Ensure(AutomationProperties.GetItemStatus(disclosure) == "Expanded");
            Ensure(Descendants<TextBlock>(dialog).Any(block => block.Text.StartsWith("The mobile layout")));
            InvokeButton(disclosure);
            Ensure(AutomationProperties.GetItemStatus(disclosure) == "Collapsed");
        });
        InvokeButton((Button)CurrentRun.FindName(ShowReasoningButton));
        InvokeButton((Button)CurrentRun.FindName("ActivityButton"));
    }

    private async Task VerifyQuestionProjectActionsAsync(ToolsFixture fixture, CodeSession initial)
    {
        await CaptureDialogAsync("rename-session", await ChooseSessionActionAsync("Rename session"),
            dialog => DialogInput(dialog).Text = "Phone layout");
        Ensure(ThreadTitle.Text == "Phone layout" && TitleText.Text == initial.Title);
        await CaptureDialogAsync("rename-project", () => _ = NameProjectAsync(navigator.Choices.Single()),
            dialog => DialogInput(dialog).Text = "Layout");
        Ensure(navigator.Choices.Single().Title == "Layout");
        await CaptureDialogAsync("move-session", await ChooseSessionActionAsync("Move to project"),
            dialog => ((ComboBox)dialog.Content).SelectedIndex = 1);
        Ensure(navigator.Find(detail!.Id)?.ProjectId == "team");
        fixture.Update = detail with { Version = detail.Version + 1, Question = new("three", "Should weekends change?", []) };
        Accept(fixture.Update);
        fixture.LoseAnswerReceipt = true;
        AgentAnswer.Text = "Leave weekends unchanged";
        await Task.Delay(80);
        InvokeButton(SendAnswer);
        for (var i = 0; i < 50 && (!requiresRefresh || busy); i++)
            await Task.Delay(50);
        Ensure(requiresRefresh && !SendAnswer.IsEnabled && fixture.Replies == 3);
        await GuardedAsync(RefreshWorkspaceAsync);
        Ensure(!requiresRefresh && QuestionCard.Visibility == Visibility.Collapsed && fixture.Replies == 3);

        fixture.Archive();
        await GuardedAsync(RefreshWorkspaceAsync);
        Archived.IsChecked = true;
        FilterSessions();
        Ensure(visibleRows.Single().Title == "Phone layout");
        await CaptureDialogAsync("rename-archived", await ChooseSessionActionAsync("Rename session"),
            dialog => DialogInput(dialog).Text = "Calendar layout review");
        Ensure(Archived.IsChecked == true && navigator.IsArchived(detail) &&
            visibleRows.Single().Title == "Calendar layout review");

        static TextBox DialogInput(ContentDialog dialog) =>
            (TextBox)((StackPanel)((ScrollViewer)dialog.Content).Content).Children[^1];
    }

    private async Task VerifyStopWithQuestionsAsync(ToolsFixture fixture)
    {
        fixture.Update = detail! with
        {
            Version = detail.Version + 1,
            State = "running",
            Attempt = "attempt-2",
            Review = null
        };
        Accept(fixture.Update);
        UpdateControls();
        InvokeButton(Stop);
        for (var attempt = 0; attempt < 50 && (detail?.State != StoppedStatus || busy); attempt++)
            await Task.Delay(50);
        Ensure(detail?.State == StoppedStatus && Stop.Visibility == Visibility.Collapsed);
    }

    private async Task VerifyShortWindowAsync()
    {
        var scale = Frame.XamlRoot.RasterizationScale;
        AppWindow.ResizeClient(new((int)(400 * scale), (int)(520 * scale)));
        await Task.Delay(150);
        Accept(detail! with
        {
            Version = detail.Version + 1,
            Question = new("small", "How should I verify the remaining sizes?",
                ["Tablet", "Phone", "Both sizes", "Widescreen", "Include landscape orientation"])
        });
        UpdateControls();
        await Task.Delay(300);
        Ensure(Conversation.ActualHeight > 60 && ComposerViewport.ScrollableHeight == 0);
        Ensure(RevealComposer.Visibility == Visibility.Visible);
        var options = Descendants<Button>(AnswerOptions).ToArray();
        Ensure(options.Length == 5 && options.All(button => button.ActualWidth <= AnswerOptions.ActualWidth));
        InvokeButton(options[^1]);
        await CaptureAsync("question-short", ElementTheme.Dark);
        Ensure(SessionChevron.Visibility == Visibility.Visible && Pin.Visibility == Visibility.Collapsed &&
            Move.Visibility == Visibility.Collapsed && SessionActions.IsHitTestVisible);
        Ensure(BuildSessionMenu(detail).Items.Count == 3);
        Ensure(AgentAnswer.Text == "Include landscape orientation");
        InvokeButton(RevealComposer);
        await Task.Delay(250);
        Ensure(ComposerFields.Visibility == Visibility.Visible && AgentAnswer.Text == "Include landscape orientation");
        AppWindow.ResizeClient(new((int)(1380 * scale), (int)(920 * scale)));
    }

    private async Task VerifyEarlierRunAsync(CodeRunActivity earlier)
    {
        var planned = new CodeRunActivity("second-run", earlier.FinishedAt!.Value, CompletedStatus,
            [new("progress", "Checked landscape orientation.", earlier.FinishedAt.Value.AddSeconds(1))],
            FinishedAt: earlier.FinishedAt.Value.AddSeconds(3));
        var current = detail!;
        var session = current with
        {
            Version = current.Version + 1,
            History =
            [
                current.History!.Single() with { Summary = "Updated the layout and tests." },
                new("Check the landscape layout too.", "Landscape checks passed.", "Tablet QA") { Activity = planned }
            ],
            Message = "Landscape checks passed.",
            Model = "Tablet QA",
            UpdatedAt = planned.FinishedAt!.Value
        };
        Accept(session);
        await Task.Delay(300);
        Conversation.ChangeView(null, 0, null, true);
        await Task.Delay(100);
        var prior = Descendants<RunActivityView>(History).Single();
        Ensure(((Button)CurrentRun.FindName(ShowReasoningButton)).Visibility == Visibility.Collapsed);
        Ensure(((TextBlock)CurrentRun.FindName(RunHeading)).Text == "Worked for 3s");
        Ensure(((ItemsControl)prior.FindName("Markers")).Items.Count == 1);
        Ensure(CompactionStatus.Visibility == Visibility.Collapsed);
        InvokeButton((Button)prior.FindName(ShowReasoningButton));
        await Task.Delay(150);
        Accept(session with { Version = session.Version + 1 });
        await CaptureAsync("question-earlier", ElementTheme.Light);
        Ensure(Descendants<RunActivityView>(History).Single() == prior);
        Ensure(((RunActivityViewModel)prior.DataContext).Reasoning.Count(entry => entry.ReasoningExpanded) == 2);
        var replies = Descendants<TextBlock>(History).Where(item => item.Name == "QuestionResponse");
        Ensure(replies.Select(item => item.Text).SequenceEqual([WideSpacing, "Skipped", "Leave weekends unchanged"]));
        await CaptureDialogAsync("question-earlier-inspection", await ChooseInspectAsync(prior));
    }

    private async Task<Action> ChooseInspectAsync(RunActivityView view)
    {
        var bar = actionBars.SingleOrDefault(item => item.Activity == view && item.Visibility == Visibility.Visible);
        InvokeButton(bar == null ? (Button)view.FindName("RunMenu") : (Button)bar.FindName("Options"));
        for (var attempt = 0; attempt < 40; attempt++)
        {
            await Task.Delay(50);
            var inspect = VisualTreeHelper.GetOpenPopupsForXamlRoot(Frame.XamlRoot)
                .SelectMany(popup => Descendants<MenuFlyoutItem>(popup.Child))
                .FirstOrDefault(item => item.Text == "Inspect run details");
            if (inspect == null) continue;

            var peer = new MenuFlyoutItemAutomationPeer(inspect);
            return () => ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        }

        throw new TimeoutException("Inspect run details");
    }

    private async Task<Action> ChooseSessionActionAsync(string title)
    {
        InvokeButton(SessionActions);
        for (var attempt = 0; attempt < 40; attempt++)
        {
            await Task.Delay(50);
            var items = VisualTreeHelper.GetOpenPopupsForXamlRoot(Frame.XamlRoot)
                .SelectMany(popup => Descendants<MenuFlyoutItem>(popup.Child)).ToArray();
            if (items.Length != 3) continue;

            Ensure(items.Select(item => item.Text).SequenceEqual(new[] { "Pin session", "Rename session", "Move to project" }));
            var peer = new MenuFlyoutItemAutomationPeer(items.Single(item => item.Text == title));
            return () => ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        }

        throw new TimeoutException(title);
    }

    private void VerifyReplyAlignment()
    {
        double Left(FrameworkElement item) => item.TransformToVisual(Conversation).TransformPoint(default).X;

        var rail = (StackPanel)CurrentRun.FindName("UpdateGroup");
        var progress = Descendants<TextBlock>(rail).First(block => block.Name == "UpdateText");
        var replies = Descendants<Grid>(rail).Where(row => row.Name == "ResolvedQuestion").ToArray();
        Ensure(replies.Length == 2);
        foreach (var reply in replies)
        {
            var text = Descendants<TextBlock>(reply).Where(item => item.Name != "QuestionTime").ToArray();
            Ensure(text.Length == 2 && text.All(item => Math.Abs(Left(item) - Left(progress)) < 1));
            Ensure(Descendants<TextBlock>(reply).Single(item => item.Name == "QuestionTime").Text.Length > 0);
            Ensure(text[1].FontWeight.Weight > text[0].FontWeight.Weight);
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T item) yield return item;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(root, index)))
                yield return child;
        }
    }
}
#endif
