using Gaia.Sdk.Code;
using GaiaCode.Services;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Input;

namespace GaiaCode.Controls;

internal sealed record VoicePanelServices(
    ClipPlayback Player,
    Func<IVoiceAudio> OpenAudio,
    Action<string>? Draft,
    Func<string, bool> Copy,
    Func<string, string, CancellationToken, Task<CodeSpeechAudio>> ReadClip);

public sealed partial class VoicePanel : UserControl, IDisposable
{
    private readonly VoiceCallViewModel call;
    private readonly ClipPlayback player;
    private readonly Func<string, string, CancellationToken, Task<CodeSpeechAudio>> readClip;
    private readonly Func<string, bool> copy;
    private readonly string voice;
    private bool preview;
    private bool opened;
    private bool transcriptOpen;
    private int failedPage;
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

    internal bool HistoryDisabledByServer => call.HistoryDisabledByServer;

    internal bool Muted => call.Muted;

    internal bool AudioPaused => call.AudioPaused;

    internal bool Ready => call.Ready;

    internal bool CanType => call.CanType || call.Sending;

    internal string Label => call switch
    {
        { AudioPaused: true } => call.Status,
        { Retrying: true, Ready: true, Muted: true } => "Retrying · Muted",
        { Retrying: true, Ready: true } => "Retrying connection…",
        _ => $"{call.Status} · {voice}"
    };

    internal event Action? StateChanged;

    internal event Action? ScrollRequested;

    internal event Action? SessionChanged;

    internal event Action? Dismissed;

    internal VoicePanel(CodeSpeechClient api, string? session, CodeVoiceTask? task, string description,
        SpeechPicker selected, VoicePanelServices services)
    {
        readClip = services.ReadClip;
        copy = services.Copy;
        voice = selected.Voice?.Label ?? "Voice call";
        player = services.Player;
        draft = services.Draft;
        call = new(api, session, task, selected.Choice, services.OpenAudio, selected.Model?.TextInput is true);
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

    internal Task InitializeAsync(bool start)
    {
        preview = start && call.Available;
        opened = start;
        return LoadAsync();
    }

    internal async Task RevealAsync(bool type = false)
    {
        opened = true;
        if (call.RetryHistory && !call.Active && !loading)
            await LoadAsync();
        if (disposed)
            return;
        if (type && call.CanType)
            typing = !typing;
        Render();
        SetTranscriptOpen(!preview);
        DispatcherQueue.TryEnqueue(() => RevealTranscript(type));
    }

    private void RevealTranscript(bool type)
    {
        if (disposed)
            return;

        if (type && typing && call.CanType)
            Message.Focus(FocusState.Programmatic);
        if (transcriptOpen && Transcript.Items.Count > 0)
            Transcript.ScrollIntoView(call.Active ? Transcript.Items[^1] : Transcript.Items[0]);
        ScrollRequested?.Invoke();
    }

    internal void ToggleMute() => call.ToggleMute();

    internal void End() => call.Stop();

    private void RevealPickerPreview(object sender, RoutedEventArgs args)
    {
        // WinUI also uses the item template in the closed selector. Show the preview
        // in its drop-down only, since the transcript itself follows the selector.
        var sample = (TextBlock)sender;
        DependencyObject? parent = sample;
        while (parent != null && parent is not (ComboBoxItem or ComboBox))
            parent = VisualTreeHelper.GetParent(parent);

        // WinUI measures the popup at its preferred width. Constrain the preview
        // to the field, allowing room for item padding and the vertical scrollbar.
        if (parent is ComboBoxItem)
            sample.MaxWidth = Math.Max(1, this.CallPicker.ActualWidth - 48);

        sample.Visibility = Show(parent is ComboBoxItem);
    }

    private async void ReloadHistory(object sender, RoutedEventArgs args)
    {
        if (failedPage == 0)
            await RevealAsync();
        else
            await LoadAsync(failedPage);
    }

    private void CancelPreview(object sender, RoutedEventArgs args)
    {
        preview = opened = false;
        SetTranscriptOpen(false);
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

        var prior = direction == 0 ? null : (CallPicker.SelectedItem as SavedCall)?.CallId;
        loading = true;
        Render();
        await call.LoadAsync(lifetime.Token, direction);
        loading = false;
        failedPage = call.RetryHistory ? direction : 0;
        if (disposed) return;
        if (!call.RetryHistory && !call.Active)
            RestoreCallSelection(prior);
        Render();
        if (transcriptOpen && Transcript.Items.Count > 0)
        {
            Transcript.ScrollIntoView(call.Active ? Transcript.Items[^1] : Transcript.Items[0]);
            ScrollRequested?.Invoke();
        }
    }

    private void RestoreCallSelection(string? prior)
    {
        // One long recording may span more than one page of messages.
        // Follow the same call across that boundary without accumulating old pages.
        var match = prior == null ? -1 : Array.FindIndex(call.History, item => item.CallId == prior);
        CallPicker.ItemsSource = call.History;
        CallPicker.SelectedIndex = call.History.Length == 0 ? -1 : Math.Max(0, match);
        ShowSelectedCall();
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

        static bool IsStatus(TranscriptLine row) => row.Receipt || row.FoldedStatus != null;

        Empty.Visibility = Show(call.Messages.Count == 0);
        if (args.NewItems?.OfType<TranscriptLine>().Any(IsStatus) == true)
            StatusHint.Visibility = Visibility.Visible;
        else if (call.Messages.Count == 0 || args.OldItems?.OfType<TranscriptLine>().Any(IsStatus) == true)
            StatusHint.Visibility = Show(call.Messages.Any(IsStatus));

        if (call.Messages.Count == 0 || !call.Active || !transcriptOpen) return;

        // The recorded reply can replace a short status row with several lines.
        // Wait for the virtualized container to measure before aligning its end.
        var last = call.Messages[^1];
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (disposed || !call.Active || !transcriptOpen || call.Messages.Count == 0 ||
                !ReferenceEquals(call.Messages[^1], last)) return;

            Transcript.UpdateLayout();
            if (Transcript.ItemsPanelRoot is ItemsStackPanel rows)
                rows.ItemsUpdatingScrollMode = ItemsUpdatingScrollMode.KeepLastItemInView;
            if (Transcript.ContainerFromItem(last) == null)
            {
                Transcript.ScrollIntoView(last, ScrollIntoViewAlignment.Leading);
                Transcript.UpdateLayout();
            }

            AlignLastReceipt();
        });
    }

    private void AlignLastReceipt()
    {
        // A wrapped receipt may be taller than the virtualized row estimate.
        // Align this list only so someone reading older task messages stays put.
        for (DependencyObject? parent = this.Transcript.ItemsPanelRoot; parent != null && parent != this.Transcript;
            parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is not ScrollViewer scroller) continue;

            scroller.ChangeView(null, scroller.ScrollableHeight, null, true);
            return;
        }
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void Render()
    {
        Visibility = Show(preview || opened || call.Active || call.Messages.Count > 0 || call.RetryHistory);
        Consent.Visibility = Show(preview && !call.Active);
        DeviceHint.Text = call.AudioPaused ? call.AudioPauseHint : call.CaptureHint;
        DeviceHint.Visibility = Show(DeviceHint.Text.Length > 0);
        Notice.Text = error ?? call.Notice;
        Notice.Visibility = Show(!string.IsNullOrEmpty(Notice.Text));
        RetryHistory.Visibility = Show(call.RetryHistory && !loading);
        StartCall.IsEnabled = !loading && running == null;
        RenderHistoryControls();
        RenderMessageControls();
        UpdateRows();
        StateChanged?.Invoke();
    }

    private void RenderHistoryControls()
    {
        Details.Visibility = Show(call.Active || call.Messages.Count > 0 || opened && !preview);
        CallPicker.Visibility = Show(!call.Active && call.History.Length > 1);
        TranscriptNavigation.Visibility = Show(!call.Active && (call.CanLoadEarlier || call.CanLoadLater));
        Earlier.IsEnabled = !loading && call.CanLoadEarlier;
        Later.IsEnabled = !loading && call.CanLoadLater;
        Heading.Text = call.Active ? "Live transcript" : "Call history";
        CallIcon.Glyph = call.Active ? "\uE7F6" : "\uE81C";
        SingleCallDate.Text = !call.Active && call.History is [var saved] ? saved.Label : "";
        SingleCallDate.Visibility = Show(SingleCallDate.Text.Length > 0);
        UpdateDisclosure();
    }

    private void RenderMessageControls()
    {
        TextInput.Visibility = Show(typing && CanType);
        Message.IsEnabled = call.CanType;
        Send.IsEnabled = call.CanType && !string.IsNullOrWhiteSpace(Message.Text);
        Empty.Visibility = Show(call.Messages.Count == 0 && !call.RetryHistory);
        Empty.Text = call switch
        {
            _ when loading => "Loading saved calls…",
            { Active: true } => "Your conversation will appear here.",
            { SessionId: null } => "No task was started.",
            _ => "No saved calls for this task."
        };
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
        try { await Task.WhenAll(running, RevealAsync()); }
        finally { running = null; }
        if (disposed)
            return;

        // The recording joins the archive. Leave the conversation and its work visible after hangup.
        if (Transcript.ItemsPanelRoot is ItemsStackPanel rows)
            rows.ItemsUpdatingScrollMode = ItemsUpdatingScrollMode.KeepItemsInView;

        preview = call.SessionId == null;
        typing = false;
        SetTranscriptOpen(false);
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
        row.AttachRecording(line, player, call.Active ? null : PlayClipAsync, copy, call.Active ? null : draft);
        row.IsEnabled = !loading;
    }

    private void ToggleTranscript(object sender, RoutedEventArgs args)
    {
        SetTranscriptOpen(!transcriptOpen);
        if (!transcriptOpen) return;

        DispatcherQueue.TryEnqueue(() =>
        {
            if (disposed || !transcriptOpen) return;
            if (Transcript.Items.Count > 0)
                Transcript.ScrollIntoView(call.Active ? Transcript.Items[^1] : Transcript.Items[0]);
            ScrollRequested?.Invoke();
        });
    }

    private void SetTranscriptOpen(bool open)
    {
        if (!open) StopRecordingPlayback();
        transcriptOpen = open;
        UpdateDisclosure();
    }

    private void UpdateDisclosure()
    {
        TranscriptBody.Visibility = Show(transcriptOpen && Details.Visibility == Visibility.Visible);
        Chevron.Glyph = transcriptOpen ? "\uE70D" : "\uE76C";
        AutomationProperties.SetName(Details, Heading.Text);
        AutomationProperties.SetItemStatus(Details, transcriptOpen ? "Expanded" : "Collapsed");
    }

    private void StopRecordingPlayback()
    {
        if (player.Owner is ReplyActions row && renderedActions.Contains(row))
            player.Stop();
    }

    private async Task PlayClipAsync(ReplyActions row)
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
