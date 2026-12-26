#if GAIA_SMOKE
using Gaia.Sdk.Code;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Text.Json;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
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
            Replies++;
            Ensure(Replies switch
            {
                1 => payload.GetProperty("answer").GetString() == "Use 12 pixels",
                2 => payload.GetProperty("skip").GetBoolean() && !payload.TryGetProperty("answer", out _),
                3 => payload.GetProperty("answer").GetString() == "Leave weekends unchanged",
                _ => false
            });
            var reply = new CodeClarification(CurrentSession.Question!.Text,
                payload.TryGetProperty("answer", out var answer) ? answer.GetString() : null);
            var turn = CurrentSession.History!.Single();
            return Update = CurrentSession with
            {
                Question = null,
                Version = CurrentSession.Version + 1,
                History = [turn with { Clarifications = [.. turn.Clarifications ?? [], reply] }]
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
            var initial = detail! with
            {
                UpdatedAt = DateTimeOffset.UtcNow,
                History = [new("Improve the calendar layout", "Updated the narrow layout and its tests.")]
            };
            Ensure(access is { Questions: true, RenameSessions: true });
            Accept(initial with
            {
                Version = 4,
                State = "running",
                History = null,
                Review = null,
                Message = null,
                Question = new("one", "Which spacing should I use between days on a narrow calendar?", ["Use 8 pixels", "Use 12 pixels"]),
                Compaction = new("compacting", DateTimeOffset.UtcNow)
            });
            Ensure(QuestionCard.Visibility == Visibility.Visible && !SendAnswer.IsEnabled);
            AnswerOptions.SelectedIndex = 1;
            await CaptureAsync("question-running", ElementTheme.Dark);
            Ensure(SendAnswer.IsEnabled && AgentAnswer.Text == "Use 12 pixels" && CompactionStatus.Text.StartsWith("Compacting"));

            // The task finishes while a reply is in progress.
            fixture.Update = initial with
            {
                Version = 5,
                Question = detail!.Question,
                Compaction = new("compacted", DateTimeOffset.UtcNow)
            };
            await ReadStatusAsync(connection!, detail!);
            Ensure(detail?.State == "review" && AgentAnswer.Text == "Use 12 pixels");
            await CaptureAsync("question-review", ElementTheme.Light);
            Ensure(CompactionStatus.Text.StartsWith("Context automatically compacted"));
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

            fixture.Update = detail! with { Version = 7, Question = new("two", "Any other suggestions?", []) };
            Accept(fixture.Update);
            Ensure(AnswerOptions.Visibility == Visibility.Collapsed);
            await ClickAndWaitAsync(SkipQuestion);
            Ensure(fixture.Replies == 2 && QuestionCard.Visibility == Visibility.Collapsed);
            await CaptureAsync("question-history", ElementTheme.Light);
            var replies = Descendants<TextBlock>(CurrentReplies).Select(item => item.Text).ToArray();
            Ensure(replies.Contains("Skipped") && replies.Contains("Use 12 pixels"));

            await CaptureDialogAsync("rename-session", await ChooseSessionActionAsync("Rename session"),
                dialog => DialogInput(dialog).Text = "Phone layout");
            Ensure(ThreadTitle.Text == "Phone layout" && TitleText.Text == initial.Title);
            await CaptureDialogAsync("rename-project", () => _ = NameProjectAsync(navigator.Choices.Single()),
                dialog => DialogInput(dialog).Text = "Layout");
            Ensure(navigator.Choices.Single().Title == "Layout");
            await CaptureDialogAsync("move-session", await ChooseSessionActionAsync("Move to project"),
                dialog => ((ComboBox)dialog.Content).SelectedIndex = 1);
            Ensure(navigator.Find(detail!.Id)?.ProjectId == "team");

            fixture.Update = detail! with { Version = 10, Question = new("three", "Should weekends change?", []) };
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
                dialog => DialogInput(dialog).Text = "Archived calendar layout");
            Ensure(Archived.IsChecked == true && navigator.IsArchived(detail!) &&
                visibleRows.Single().Title == "Archived calendar layout");
        }
        finally
        {
            await DisconnectAsync();
        }

        static TextBox DialogInput(ContentDialog dialog) =>
            (TextBox)((StackPanel)((ScrollViewer)dialog.Content).Content).Children.Last();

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
