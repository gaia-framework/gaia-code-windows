#if GAIA_SMOKE
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string BriefAnswer = "Brief";

    private async Task VerifyRemoteGroupAsync(string id)
    {
        const string marker = "For Windows QA, use the code_workspace askGroup action first.";
        Ensure(detail is { TargetId: "interactive", Question.Items.Length: 3 } && detail.Id == id &&
            detail.History?[0].Prompt.StartsWith(marker, StringComparison.Ordinal) == true);
        Ensure(access?.GroupedQuestions == true && group != null && !group.HasLocalChanges);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1150, 790));
        AppWindow.Show(false);
        await Task.Delay(400);
        Ensure(QuestionPosition.Text == "1 of 3" && AgentAnswer.Text.Length == 0);
        await CaptureAsync("live-group-start", ElementTheme.Dark);
        InvokeButton(Descendants<Button>(AnswerOptions).Single(b => b.Tag as string == "UTC"));
        await AwaitVoiceAsync(() => NextPending.IsEnabled, "Time zone");
        InvokeButton(NextPending);
        Ensure(QuestionPosition.Text == "2 of 3" && AgentAnswer.Text.Length == 0);
        AgentAnswer.Text = "Light";
        await AwaitVoiceAsync(() => NextPending.IsEnabled, "Theme");
        InvokeButton(NextPending);
        Ensure(QuestionPosition.Text == "3 of 3" && AgentAnswer.Text.Length == 0);
        await AwaitVoiceAsync(() => Descendants<Button>(AnswerOptions).Any(b => b.Tag as string == BriefAnswer),
            "Format options loaded");
        InvokeButton(Descendants<Button>(AnswerOptions).Single(b => b.Tag as string == BriefAnswer));
        await AwaitVoiceAsync(() => ReviewAnswers.IsEnabled, "Format");
        InvokeButton(PreviousQuestion);
        Ensure(AgentAnswer.Text == "Light");
        InvokeButton(NextQuestion);
        Ensure(AgentAnswer.Text == BriefAnswer);
        InvokeButton(ReviewAnswers);
        await AwaitVoiceAsync(() => SubmitAnswers.IsEnabled && GroupReview.Items.Count == 3, "Group review");
        await CaptureAsync("live-group-ready", ElementTheme.Light);

        InvokeButton(SubmitAnswers);
        await AwaitVoiceAsync(() => !busy, "Group submission");
        Ensure(!requiresRefresh && detail?.Id == id && detail.Question == null && !SubmitAnswers.IsEnabled);
        await OpenAsync(id);
        var rows = detail!.History!.SelectMany(turn => turn.Clarifications ?? []).ToArray();
        Ensure(rows.Select(row => row.Answer).SequenceEqual(new[] { "UTC", "Light", BriefAnswer }));
        await CaptureAsync("live-group-confirmed", ElementTheme.Dark);
    }
}
#endif
