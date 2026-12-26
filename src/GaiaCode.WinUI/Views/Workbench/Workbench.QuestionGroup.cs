using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private QuestionGroup? group;
    private bool ReviewingAnswers => group?.CanSubmit == true && GroupReview.ItemsSource != null;

    private static bool SameVoiceDrafts(CodePendingQuestion? prior, CodePendingQuestion? next)
    {
        if (prior?.Id != next?.Id || prior?.Items?.Length != next?.Items?.Length)
            return false;

        if (prior?.Items is not { } items) return true;

        for (var index = 0; index < items.Length; index++)
        {
            var before = items[index];
            var after = next!.Items![index];
            if (before?.Id != after?.Id || before?.Draft != after?.Draft || before?.Skipped != after?.Skipped)
                return false;
        }

        return true;
    }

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
        var review = ReviewingAnswers;
        if (!review)
            GroupReview.ItemsSource = null;
        else if (GroupReview.ItemsSource is QuestionReviewRow[] current && !current.SequenceEqual(group!.Review()))
            GroupReview.ItemsSource = group.Review();

        GroupReview.Visibility = Show(review);
        GroupReview.IsEnabled = ready;
        AgentQuestion.Visibility = ReplyInput.Visibility = Show(!review);
        AnswerOptions.Visibility = Show(!review && AnswerOptions.Items.Count > 0);
        SkipItem.Visibility = Show(!review);
        UseVoiceDraft.Visibility = Show(!review && group?.CanUseVoice == true);
        VoiceChoice.Visibility = Show(!review && group is { HasVoiceChoice: true, CanUseVoice: false });
        ReviewAnswers.Visibility = Show(!review && group?.CanSubmit == true);
        ReviewAnswers.IsEnabled = ready && !review && group?.CanSubmit == true;
        SubmitAnswers.Visibility = Show(review);
        SubmitAnswers.IsEnabled = ready && !dirty && !stale && review;
        AutomationProperties.SetName(JumpToReply, review ? "Go to submit" : "Go to reply");
        ToolTipService.SetToolTip(JumpToReply, review ? "Go to submit" : "Go to reply");
        AgentAnswer.PlaceholderText = group?.Skipped == true ? "Skipped · Type to answer" : "Reply…";
        if (group?.CanUseVoice != true && VoiceSuggestion.Text.Length > 0)
        {
            VoiceSuggestion.Text = "";
            ToolTipService.SetToolTip(UseVoiceDraft, null);
        }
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
            AutomationProperties.SetName(UseVoiceDraft, group.Current.Skipped ? "Use voice skip" : "Use voice reply");
            ToolTipService.SetToolTip(UseVoiceDraft, group.Current.Skipped
                ? "Skip this question as requested during the call."
                : group.Current.Draft);
        }
    }

    private void ReviewGroup(object sender, RoutedEventArgs args)
    {
        if (group?.CanSubmit != true || !ReviewAnswers.IsEnabled) return;

        GroupReview.ItemsSource = group.Review();
        UpdateAnswerControls();
        GroupReview.UpdateLayout();
        if (Microsoft.UI.Xaml.Input.FocusManager.FindFirstFocusableElement(GroupReview) is Control first)
            first.Focus(FocusState.Programmatic);
        ScrollToQuestion();
    }

    private void EditGroupReply(object sender, RoutedEventArgs args)
    {
        if (group == null || !ReviewingAnswers || !GroupReview.IsEnabled ||
            sender is not Button { DataContext: QuestionReviewRow item }) return;

        group.Move(item.Index - group.Index);
        ShowGroupPage();
        if (group.HasLocalChanges) GroupEdited();
        ScrollToQuestion();
    }

    private void NavigateQuestion(object sender, RoutedEventArgs args)
    {
        if (group == null || sender is not Button { IsEnabled: true } || AgentAnswer.IsReadOnly)
            return;

        if (ReferenceEquals(sender, NextPending))
            group.Advance();
        else
            group.Move(ReferenceEquals(sender, NextQuestion) ? 1 : -1);

        ShowGroupPage();
        if (group.HasLocalChanges) GroupEdited();
        ScrollToQuestion();
    }

    private void ToggleItemSkip(object sender, RoutedEventArgs args)
    {
        if (group == null || !SkipItem.IsEnabled || AgentAnswer.IsReadOnly) return;

        group.ToggleSkip();
        GroupEdited();
        ShowGroupPage();
        ScrollToQuestion();
    }

    private void UseVoiceReply(object sender, RoutedEventArgs args)
    {
        if (group?.CanUseVoice != true || AgentAnswer.IsReadOnly) return;

        group.UseVoice();
        GroupEdited();
        ShowGroupPage();
        FocusReply(sender, args);
    }
}
