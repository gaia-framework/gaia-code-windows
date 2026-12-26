using Gaia.Sdk.Code;
using GaiaCode.Services;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace GaiaCode.Controls;

public sealed partial class VoicePanel : UserControl, IDisposable
{
    private readonly VoiceCallViewModel call;
    private readonly ClipPlayback player;
    private readonly Func<string, string, CancellationToken, Task<CodeSpeechAudio>> readClip;
    private readonly Func<string, bool> copy;
    private readonly string voice;
    private bool preview;
    private bool opened;
    private bool typing;
    private readonly Action<string>? draft;
    private readonly CancellationTokenSource lifetime = new();
    private readonly HashSet<ReplyActions> renderedActions = [];
    private bool disposed;
    private bool loading;
    private string? error;
    private Task? running;

    internal string? SessionId => call.SessionId;

    internal bool Active => call.Active;

    internal bool HistoryUnavailable => call.HistoryUnavailable;

    internal bool Muted => call.Muted;

    internal bool Ready => call.Ready;

    internal bool CanType => call.CanType || call.Sending;

    internal string Label => $"{call.Status} · {voice}";

    internal event Action? StateChanged;

    internal event Action? ScrollRequested;

    internal event Action? SessionChanged;

    internal event Action? Dismissed;

    internal VoicePanel(CodeSpeechClient api, string? session, CodeVoiceTask? task, string description, SpeechPicker selected, ClipPlayback player,
        Func<IVoiceAudio> openAudio, Action<string>? draft, Func<string, bool> copy,
        Func<string, string, CancellationToken, Task<CodeSpeechAudio>> readClip)
    {
        this.readClip = readClip;
        this.copy = copy;
        voice = selected.Voice?.Label ?? "Voice call";
        this.player = player;
        this.draft = draft;
        call = new(api, session, task, selected.Choice, openAudio, selected.Model?.TextInput == true);
        InitializeComponent();
        TargetInfo.Text = description;
        Model.Text = selected.Choice == null ? "Saved calls" :
            $"{selected.Provider?.Label} · {selected.Model?.Label} · {selected.Voice?.Label}";
        Transcript.ItemsSource = call.Messages;
        call.PropertyChanged += Refresh;
        call.SessionStarted += Attached;
        call.Messages.CollectionChanged += MessagesChanged;
        Render();
    }

    private void Attached() => SessionChanged?.Invoke();

    internal async void Initialize(bool start)
    {
        preview = start && call.Available;
        opened = start;
        await LoadAsync();
    }

    internal async void Reveal(bool type = false)
    {
        opened = true;
        if (call.RetryHistory && !call.Active && !loading)
            await LoadAsync();
        if (disposed)
            return;
        if (type && call.CanType)
            typing = !typing;
        Render();
        Details.IsExpanded = !preview;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (disposed)
                return;

            if (type && typing && call.CanType)
                Message.Focus(FocusState.Programmatic);
            if (Details.IsExpanded && Transcript.Items.Count > 0)
                Transcript.ScrollIntoView(Transcript.Items[^1]);
            ScrollRequested?.Invoke();
        });
    }

    internal void ToggleMute() => call.ToggleMute();

    internal void End() => call.Stop();

    private void ReloadHistory(object sender, RoutedEventArgs args) => Reveal();

    private void CancelPreview(object sender, RoutedEventArgs args)
    {
        preview = opened = false;
        Details.IsExpanded = false;
        Render();
        Dismissed?.Invoke();
    }

    private async void ChangePage(object sender, RoutedEventArgs args)
    {
        if (loading || call.Active || disposed)
            return;

        StopRecordingPlayback();
        await LoadAsync(ReferenceEquals(sender, Earlier) ? -1 : 1);
    }

    private async Task LoadAsync(int direction = 0)
    {
        if (disposed || loading)
            return;

        loading = true;
        Render();
        await call.LoadAsync(lifetime.Token, direction);
        loading = false;
        if (!disposed)
        {
            if (!call.RetryHistory && !call.Active)
            {
                CallPicker.ItemsSource = call.History;
                CallPicker.SelectedIndex = call.History.Length > 0 ? 0 : -1;
                ShowSelectedCall();
            }
            Render();
            if (Details.IsExpanded && Transcript.Items.Count > 0)
            {
                Transcript.ScrollIntoView(Transcript.Items[^1]);
                ScrollRequested?.Invoke();
            }
        }
    }

    private void SelectCall(object sender, SelectionChangedEventArgs args)
    {
        if (disposed || loading || call.Active)
            return;

        StopRecordingPlayback();
        ShowSelectedCall();
        if (Transcript.Items.Count > 0)
            Transcript.ScrollIntoView(Transcript.Items[0]);
    }

    private void ShowSelectedCall()
    {
        var selection = CallPicker.SelectedItem as SavedCall;
        Transcript.ItemsSource = selection == null ? call.Messages : selection.Messages;
        StatusHint.Visibility = Show(selection?.Messages.Any(item => item.Receipt || item.FoldedStatus != null) == true);
    }

    private void Refresh(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (!disposed)
            Render();
    }

    private void MessagesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
    {
        if (disposed || loading)
            return;

        Empty.Visibility = Show(call.Messages.Count == 0);
        if (args.NewItems?.OfType<TranscriptLine>().Any(item => item.Receipt || item.FoldedStatus != null) == true)
            StatusHint.Visibility = Visibility.Visible;
        if (call.Messages.Count > 0 && call.Active && Details.IsExpanded)
            Transcript.ScrollIntoView(call.Messages[^1]);
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void Render()
    {
        Visibility = Show(preview || opened || call.Active || call.Messages.Count > 0 || call.RetryHistory);
        Consent.Visibility = Show(preview && !call.Active);
        Commands.Visibility = Show(call.Active);
        Notice.Text = error ?? call.Notice;
        Notice.Visibility = Show(!string.IsNullOrEmpty(Notice.Text));
        RetryHistory.Visibility = Show(call.RetryHistory && !loading);
        StartCall.IsEnabled = !loading && running == null;
        Details.Visibility = Show(call.Active || call.Messages.Count > 0 || opened && !preview);
        CallPicker.Visibility = Show(!call.Active && call.History.Length > 1);
        TranscriptNavigation.Visibility = Show(!call.Active && (call.CanLoadEarlier || call.CanLoadLater));
        Earlier.IsEnabled = !loading && call.CanLoadEarlier;
        Later.IsEnabled = !loading && call.CanLoadLater;
        Heading.Text = call.Active ? (call.Ready ? "Voice call · Live" : "Voice call") :
            !call.CanLoadLater && call.History is [{ CallId: not null } saved] ?
                $"Last voice call · {saved.Label}" : "Call history";
        TextInput.Visibility = Show(typing && CanType);
        Message.IsEnabled = call.CanType;
        Send.IsEnabled = call.CanType && !string.IsNullOrWhiteSpace(Message.Text);
        Empty.Visibility = Show(call.Messages.Count == 0 && !call.RetryHistory);
        Empty.Text = loading ? "Loading saved calls…" : call.Active ? "Your conversation will appear here." :
            call.SessionId == null ? "No task was started." : "No saved calls for this task.";
        UpdateRows();
        StateChanged?.Invoke();
    }

    private async void Start(object sender, RoutedEventArgs args)
    {
        if (disposed || running != null || loading || !preview)
            return;

        player.Stop();
        error = null;
        preview = false;
        StatusHint.Visibility = Visibility.Collapsed;
        Transcript.ItemsSource = call.Messages;
        running = call.RunAsync(lifetime.Token);
        Reveal();
        try { await running; }
        finally { running = null; }
        if (disposed)
            return;

        if (call.SessionId == null)
        {
            preview = true;
            Details.IsExpanded = false;
        }
        SessionChanged?.Invoke();
        await LoadAsync();
    }

    private void Edited(object sender, TextChangedEventArgs args)
    {
        if (Send != null)
            Send.IsEnabled = call.CanType && !string.IsNullOrWhiteSpace(Message.Text);
    }

    private void Submit(object sender, RoutedEventArgs args)
    {
        if (call.Submit(Message.Text))
        {
            Message.Text = "";
            typing = false;
            Render();
        }
    }

    private void MessageKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == Windows.System.VirtualKey.Escape)
        {
            args.Handled = true;
            typing = false;
            Render();
            Details.Focus(FocusState.Programmatic);
            return;
        }

        if (args.Key == Windows.System.VirtualKey.Enter)
        {
            args.Handled = true;
            Submit(sender, args);
        }
    }

    private void UpdateRows()
    {
        if (disposed)
            return;

        foreach (var row in renderedActions)
            SetActions(row);
    }

    private void RefreshRow(object sender, RoutedEventArgs args)
    {
        var row = (ReplyActions)sender;
        renderedActions.Add(row);
        SetActions(row);
    }

    private void RemoveRow(object sender, RoutedEventArgs args) => renderedActions.Remove((ReplyActions)sender);

    private void RowChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (sender is ReplyActions row && renderedActions.Contains(row))
            SetActions(row);
    }

    private void SetActions(ReplyActions row)
    {
        if (disposed || row.DataContext is not TranscriptLine line)
        {
            if (ReferenceEquals(player.Owner, row))
                player.Stop();
            row.Visibility = Visibility.Collapsed;
            return;
        }

        // Copy stays available during the call. Never replay a recording into a live microphone.
        row.AttachRecording(line, player, call.Active ? null : PlayClip, copy, call.Active ? null : draft);
        row.IsEnabled = !loading;
    }

    private void StopReplay(Expander sender, ExpanderCollapsedEventArgs args)
        => StopRecordingPlayback();

    private void StopRecordingPlayback()
    {
        if (player.Owner is ReplyActions row && renderedActions.Contains(row))
            player.Stop();
    }

    private async void PlayClip(ReplyActions row)
    {
        if (disposed || loading || call.Active || call.SessionId is not { } session ||
            row.DataContext is not TranscriptLine { HasClip: true } line)
            return;

        if (error != null)
        {
            error = null;
            Render();
        }
        try
        {
            await player.ToggleAsync(row, (_, token) => readClip(session, line.Id, token));
        }
        catch (Exception)
        {
            if (disposed)
                return;

            error = "The saved recording could not be played. Try again.";
            Render();
        }
    }

    internal Task StopAsync()
    {
        Dispose();
        return running ?? Task.CompletedTask;
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        call.SessionStarted -= Attached;
        call.PropertyChanged -= Refresh;
        call.Messages.CollectionChanged -= MessagesChanged;
        renderedActions.Clear();
        player.Stop();
        lifetime.Cancel();
        call.Stop();
        lifetime.Dispose();
    }
}
