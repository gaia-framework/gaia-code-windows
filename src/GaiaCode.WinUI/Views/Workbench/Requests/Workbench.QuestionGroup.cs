using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private QuestionGroup? group;
    private bool ReviewingAnswers => group?.CanSubmit is true && GroupReview.ItemsSource != null;

    private static bool SameVoiceDrafts(CodePendingQuestion? prior, CodePendingQuestion? next)
    {
        if (prior?.Id != next?.Id) return false;
        if (prior?.Items is not { } items) return next?.Items == null;
        if (next?.Items is not { } nextItems || items.Length != nextItems.Length) return false;

        for (var index = 0; index < items.Length; index++)
        {
            var before = items[index];
            var after = nextItems[index];
            if (before == null || after == null || before.Id != after.Id || before.Text != after.Text ||
                before.Draft != after.Draft || before.Skipped != after.Skipped ||
                !SameOptions(before.Options, after.Options))
                return false;
        }

        return true;
    }

    private static bool SameOptions(string[]? left, string[]? right) =>
        ReferenceEquals(left, right) || (left ?? []).SequenceEqual(right ?? [], StringComparer.Ordinal);

    private void ShowGroupPage()
    {
        if (group == null) return;

        GroupReview.ItemsSource = null;
        QuestionPosition.Text = $"{group.Index + 1} of {group.Count}";
        AutomationProperties.SetName(QuestionPosition, $"Question {QuestionPosition.Text}");
        DisplayPrompt(group.Current.Text, group.Current.Options, group.Text);
        UpdateAnswerControls();
    }

    private void UpdateGroupActions(bool ready)
    {
        var reviewing = ReviewingAnswers;
        UpdateReviewRows(reviewing);
        if (GroupReview.Visibility != Show(reviewing))
        {
            GroupReview.Visibility = Show(reviewing);
            UpdateComposerLimit();
        }

        SetGroupButtons(ready, reviewing);
        AutomationProperties.SetName(JumpToReply, reviewing ? "Go to submit" : "Go to reply");
        ToolTipService.SetToolTip(JumpToReply, reviewing ? "Go to submit" : "Go to reply");
        AgentAnswer.PlaceholderText = group?.Skipped is true ? "Skipped · Type to answer" : "Reply…";
        if (group?.CanUseVoice is not true && VoiceSuggestion.Text.Length > 0)
        {
            VoiceSuggestion.Text = "";
            AutomationProperties.SetName(UseVoiceDraft, "");
            ToolTipService.SetToolTip(UseVoiceDraft, null);
        }

        UpdateGroupNavigation(ready);
    }

    private void SetGroupButtons(bool ready, bool reviewing)
    {
        GroupReview.IsEnabled = ready;
        AgentQuestion.Visibility = ReplyInput.Visibility = Show(!reviewing);
        AnswerOptions.Visibility = Show(!reviewing && AnswerOptions.Items.Count > 0);
        SkipItem.Visibility = Show(!reviewing);
        UseVoiceDraft.Visibility = Show(!reviewing && group?.CanUseVoice is true);
        VoiceChoice.Visibility = Show(!reviewing && group is { HasVoiceChoice: true, CanUseVoice: false });
        ReviewAnswers.Visibility = Show(!reviewing && group?.CanSubmit is true);
        ReviewAnswers.IsEnabled = ready && !reviewing && group?.CanSubmit is true;
        SubmitAnswers.Visibility = Show(reviewing);
        SubmitAnswers.IsEnabled = ready && !dirty && !stale && reviewing;
    }

    private void UpdateGroupNavigation(bool ready)
    {
        if (group == null) return;

        PreviousQuestion.IsEnabled = ready && group.Index > 0;
        NextQuestion.IsEnabled = ready && group.Index < group.Count - 1;
        NextPending.IsEnabled = ready && group.CanAdvance;
        NextPending.Visibility = Show(!group.CanSubmit);
        SkipItem.IsEnabled = ready;
        SkipItem.Content = group.Skipped ? "Undo skip" : "Skip";
        AutomationProperties.SetName(SkipItem, group.Skipped ? "Undo skip" : "Skip this question");
        GroupStatus.Text = group.SkippedCount == 0
            ? $"{group.Answered} answered"
            : $"{group.Answered} answered · {group.SkippedCount} skipped";
        UseVoiceDraft.IsEnabled = ready;

        if (group.CanUseVoice)
        {
            VoiceSuggestion.Text = group.Current.Skipped ? "Skip requested by voice" : group.Current.Draft;
            AutomationProperties.SetName(UseVoiceDraft, group.Current.Skipped
                ? "Skip as requested during the call" : $"Use voice reply. {group.Current.Draft}");
            ToolTipService.SetToolTip(UseVoiceDraft, group.Current.Skipped
                ? "Skip this question as requested during the call."
                : group.Current.Draft);
        }
    }

    private void UpdateReviewRows(bool review)
    {
        if (!review || group == null)
        {
            GroupReview.ItemsSource = null;
            ReviewVoiceHint.Visibility = Visibility.Collapsed;
            ReviewVoiceHint.Text = "";
            return;
        }

        var rows = group.Review();
        if (GroupReview.ItemsSource is not QuestionReviewRow[] current || !current.SequenceEqual(rows))
        {
            // Replacing the template containers while someone is navigating with
            // Tab must not move focus onto Submit all or the follow-up composer.
            var selected = GroupReview.XamlRoot is { } root &&
                FocusManager.GetFocusedElement(root) is Button { DataContext: QuestionReviewRow focused }
                ? focused.Index : -1;

            GroupReview.ItemsSource = rows;
            if (selected >= 0)
                FocusReview(selected);
        }

        var conflicts = rows.Where(row => row.VoiceConflict).Select(row => row.Index + 1).ToArray();
        ReviewVoiceHint.Text = conflicts.Length switch
        {
            1 => $"Edit question {conflicts[0]} to compare its voice draft.",
            > 1 => $"Edit questions {string.Join(", ", conflicts)} to compare voice drafts.",
            _ when group.HasLocalChanges && callPanel?.Active is true =>
                "Choose Submit all here to include typed edits.",
            _ => ""
        };
        ReviewVoiceHint.Visibility = Show(ReviewVoiceHint.Text.Length > 0);
    }

    private void FocusReview(int index = 0)
    {
        GroupReview.UpdateLayout();
        var container = GroupReview.ContainerFromIndex(index) ?? GroupReview;
        if (FocusManager.FindFirstFocusableElement(container) is Control row)
            row.Focus(FocusState.Programmatic);
    }

    private void ReviewGroup(object sender, RoutedEventArgs args)
    {
        if (group?.CanSubmit is not true || !ReviewAnswers.IsEnabled) return;

        GroupReview.ItemsSource = group.Review();
        UpdateAnswerControls();
        FocusReview();
        ScrollToQuestion();
    }

    private void QuestionKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (group == null || args.KeyStatus.WasKeyDown ||
            args.Key is not (VirtualKey.Escape or VirtualKey.PageUp or VirtualKey.PageDown)) return;

        static bool Down(VirtualKey key) => Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        if (Down(VirtualKey.Menu) || Down(VirtualKey.Shift)) return;
        args.Handled = HandleGroupNavigation(args.Key, Down(VirtualKey.Control));
    }

    private bool HandleGroupNavigation(VirtualKey key, bool control)
    {
        if (group == null || QuestionCard.Visibility != Visibility.Visible || QuestionEditor.Visibility != Visibility.Visible)
            return false;

        if (!control && key == VirtualKey.Escape && ReviewingAnswers && GroupReview.IsEnabled)
        {
            ReturnToEditor(edit: true);
            return true;
        }

        if (!control || ReviewingAnswers || key is not (VirtualKey.PageUp or VirtualKey.PageDown)) return false;

        var button = key == VirtualKey.PageUp ? PreviousQuestion : NextQuestion;
        if (button.IsEnabled)
            NavigateQuestion(button, new RoutedEventArgs());
        return true;
    }

    private void ReturnToEditor(bool edit)
    {
        // A focused TextBox may scroll to its caret after its text is replaced.
        // Release the old field before loading the next question's long draft.
        if (!edit && AgentAnswer.FocusState != FocusState.Unfocused)
            (NextQuestion.IsEnabled ? NextQuestion : PreviousQuestion).Focus(FocusState.Programmatic);

        ShowGroupPage();
        if (group?.HasLocalChanges is true) GroupEdited();
        ComposerViewport.UpdateLayout();

        // A collapsed Review or Next button otherwise moves focus to the unrelated
        // follow-up composer. A new long question should start at its first line.
        if (!edit && JumpToReply.Visibility == Visibility.Visible)
        {
            JumpToReply.Focus(FocusState.Programmatic);
            ScrollToQuestion();
            return;
        }

        AgentAnswer.SelectionStart = AgentAnswer.Text.Length;
        AgentAnswer.SelectionLength = 0;
        AgentAnswer.Focus(FocusState.Programmatic);
        if (edit && JumpToReply.Visibility == Visibility.Visible)
            AgentAnswer.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0.5 });
        else
            ScrollToQuestion();
    }

    private void EditGroupReply(object sender, RoutedEventArgs args)
    {
        if (group == null || !ReviewingAnswers || !GroupReview.IsEnabled ||
            sender is not Button { DataContext: QuestionReviewRow item }) return;

        group.Move(item.Index - group.Index);
        ReturnToEditor(edit: true);
    }

    private void NavigateQuestion(object sender, RoutedEventArgs args)
    {
        if (group == null || sender is not Button { IsEnabled: true } || AgentAnswer.IsReadOnly)
            return;

        if (ReferenceEquals(sender, NextPending))
            group.Advance();
        else
            group.Move(ReferenceEquals(sender, NextQuestion) ? 1 : -1);

        ReturnToEditor(edit: false);
    }

    private void ToggleItemSkip(object sender, RoutedEventArgs args)
    {
        if (group == null || !SkipItem.IsEnabled || AgentAnswer.IsReadOnly) return;

        var index = group.Index;
        group.ToggleSkip();
        ReturnToEditor(edit: group.Index == index);
    }

    private void UseVoiceReply(object sender, RoutedEventArgs args)
    {
        if (group?.CanUseVoice is not true || AgentAnswer.IsReadOnly) return;

        group.UseVoice();
        GroupEdited();
        ShowGroupPage();
        FocusReply(sender, args);
    }
}
