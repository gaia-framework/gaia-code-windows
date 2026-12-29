using GaiaCode.Services;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

public sealed partial class ReplyActions : UserControl
{
    private ClipPlayback? player;
    private Func<ReplyActions, Task>? speak;
    private Func<string, bool>? copy;
    private Action<string>? draft;
    private Action<ReplyActions>? quote;
    private TranscriptLine? recording;
    private int revision;

    internal RunActivityView? Activity { get; private set; }

    internal int Index { get; private set; }

    internal string Answer { get; private set; } = "";

    public ReplyActions() => InitializeComponent();

    internal void SetQuoteAction(Action<ReplyActions>? action, bool enabled)
    {
        quote = action;
        Quote.Visibility = action == null ? Visibility.Collapsed : Visibility.Visible;
        Quote.IsEnabled = enabled;
    }

    internal void Attach(RunActivityView activity, int index, string answer, ClipPlayback playback,
        bool canRead, Func<ReplyActions, Task> start, Func<string, bool> copyAnswer)
    {
        Bind(playback, index, answer, canRead && !string.IsNullOrWhiteSpace(answer), start, copyAnswer);
        Activity = activity;
        Options.Visibility = activity.DataContext == null ? Visibility.Collapsed : Visibility.Visible;
        activity.HasResponseActions = Visibility == Visibility.Visible;
    }

    internal void AttachRecording(TranscriptLine line, ClipPlayback playback, Func<ReplyActions, Task>? playClip,
        Func<string, bool> copyText, Action<string>? addToDraft)
    {
        Bind(playback, -1, line.DisplayText, line.HasClip && playClip != null, playClip, copyText, line);
        Options.Visibility = Visibility.Collapsed;
        draft = addToDraft;
        Draft.Visibility = draft == null || string.IsNullOrWhiteSpace(line.DisplayText) ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(CopyAnswer, "Copy transcript");
        ToolTipService.SetToolTip(CopyAnswer, "Copy transcript");
    }

    private void Bind(ClipPlayback playback, int index, string answer, bool canRead, Func<ReplyActions, Task>? start,
        Func<string, bool> copyAnswer, TranscriptLine? line = null)
    {
        if (player != playback)
        {
            DetachPlayback();
            player = playback;
            player.Changed += ShowPlayback;
        }
        if (Index != index || Answer != answer || !ReferenceEquals(recording, line))
        {
            revision++;
            CopyIcon.Glyph = "\uE8C8";
            if (ReferenceEquals(player.Owner, this))
                player.Stop();
        }

        Index = index;
        Answer = answer;
        recording = line;
        speak = start;
        copy = copyAnswer;
        Visibility = string.IsNullOrWhiteSpace(answer) && !canRead ? Visibility.Collapsed : Visibility.Visible;
        CopyAnswer.Visibility = string.IsNullOrWhiteSpace(answer) ? Visibility.Collapsed : Visibility.Visible;
        Listen.Visibility = canRead ? Visibility.Visible : Visibility.Collapsed;
        ShowPlayback();
    }

    private void ShowPlayback()
    {
        bool playing = ReferenceEquals(player?.Owner, this);
        var label = (recording, playing) switch
        {
            (null, true) => "Stop reading",
            (null, false) => "Read aloud",
            (_, true) => "Stop original recording",
            _ => "Play original recording"
        };
        ListenIcon.Glyph = playing ? "\uE71A" : "\uE767";
        AutomationProperties.SetName(Listen, label);
        ToolTipService.SetToolTip(Listen, label);
    }

    private async void OnCopy(object sender, RoutedEventArgs args)
    {
        int current = ++revision;
        CopyIcon.Glyph = copy?.Invoke(Answer) == true ? "\uE73E" : "\uE7BA";
        await Task.Delay(1300);
        if (current == revision)
            CopyIcon.Glyph = "\uE8C8";
    }

    private async void OnListen(object sender, RoutedEventArgs args)
    {
        if (speak != null) await speak(this);
    }

    private void OnDraft(object sender, RoutedEventArgs args) => draft?.Invoke(Answer);

    private void OnQuote(object sender, RoutedEventArgs args) => quote?.Invoke(this);

    private void OnInspect(object sender, RoutedEventArgs args) => Activity?.Inspect(sender, args);

    private void Detached(object sender, RoutedEventArgs args)
    {
        DetachPlayback();
        speak = null;
        copy = null;
        draft = null;
        quote = null;
        recording = null;
        Activity = null;
    }

    private void DetachPlayback()
    {
        if (player == null)
            return;

        player.Changed -= ShowPlayback;
        if (ReferenceEquals(player.Owner, this))
            player.Stop();
        player = null;
    }
}
