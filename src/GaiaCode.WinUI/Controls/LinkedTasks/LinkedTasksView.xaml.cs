using System.Net;
using System.Text.Json;
using Gaia.Sdk.Core;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

public sealed partial class LinkedTasksView : UserControl
{
    private readonly LinkedTasksViewModel model;
    private readonly TaskCompletionSource<string?> completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource lifetime = new();
    private bool updating;
    private bool working;
    private int? drafting;

    public LinkedTasksView(LinkedTasksViewModel model, string? current)
    {
        this.model = model;
        updating = true;
        InitializeComponent();
        Project.ItemsSource = model.Projects;
        Project.SelectedIndex = 0;
        SetChoices(current, null);
        Loaded += (_, _) => Two.Focus(FocusState.Programmatic);
    }

    public Task<string?> Completion => completed.Task;
    public bool Unauthorized { get; private set; }

    public void Expire()
    {
        if (completed.Task.IsCompleted) return;
        Unauthorized = true;
        lifetime.Cancel();
        Finish(null);
    }

    private void Finish(string? id)
    {
        if (completed.TrySetResult(id))
        {
            Instructions.Text = "";
            lifetime.Dispose();
        }
    }

    private string? ProjectId => (this.Project.SelectedItem as ProjectChoice)?.Id;
    private static int Index(object sender) => (int)((Button)sender).Tag;

    private void SizeChangedView(object sender, SizeChangedEventArgs args)
    {
        bool stacked = args.NewSize.Width < 760;
        this.GroupActions.Orientation = args.NewSize.Width < 570 ? Orientation.Vertical : Orientation.Horizontal;
        this.Surface.Width = Math.Min(1140, args.NewSize.Width);
        this.Draft.Width = Math.Clamp(args.NewSize.Width - 48, 0, 700);
        Grid.SetColumnSpan(this.First, stacked ? 2 : 1);
        Grid.SetColumn(this.Second, stacked ? 0 : 1);
        Grid.SetColumnSpan(this.Second, stacked ? 2 : 1);
        Grid.SetRow(this.Second, stacked ? 1 : 0);
    }

    private void FilterProject(object sender, SelectionChangedEventArgs args)
    {
        if (!updating && !working) SetChoices(null, null);
    }

    private void SetChoices(string? first, string? second)
    {
        updating = true;
        var one = model.Candidates(ProjectId, second);
        var two = model.Candidates(ProjectId, first);
        One.ItemsSource = one;
        Two.ItemsSource = two;
        One.SelectedItem = one.FirstOrDefault(item => item.Id == first);
        Two.SelectedItem = two.FirstOrDefault(item => item.Id == second);
        model.Select(ProjectId, (One.SelectedItem as LinkedChoice)?.Id, (Two.SelectedItem as LinkedChoice)?.Id);
        updating = false;
        Problem.IsOpen = false;
        Render();
    }

    private async void ChooseTask(object sender, SelectionChangedEventArgs args)
    {
        if (updating || working || model.HasPending) return;
        SetChoices((One.SelectedItem as LinkedChoice)?.Id, (Two.SelectedItem as LinkedChoice)?.Id);
        if (model.HasPair) await RunAsync(model.LoadAsync);
    }

    private void Render()
    {
        RenderGroup();
        Project.IsEnabled = One.IsEnabled = Two.IsEnabled = !model.HasPending;
        Saved.Visibility = model.SavedPair == null || model.HasPending ? Visibility.Collapsed : Visibility.Visible;
        var pending = model.PendingCount;
        Resume.Content = $"Resume pending checks ({pending})";
        Resume.Visibility = pending > 0 ? Visibility.Visible : Visibility.Collapsed;
        Both.IsEnabled = model.CanCheck(0) && model.CanCheck(1);
        Refresh.IsEnabled = model.HasPair;
        Hint.Text = model switch
        {
            { HasPending: true } => "A request needs confirmation. Retry only that task or refresh the comparison.",
            { HasPair: true } => "",
            _ when model.Candidates(ProjectId).Length < 2 => "Choose a project with two active tasks or use all active tasks.",
            _ => "Choose two different tasks to load the saved reviews."
        };
        Hint.Visibility = Hint.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        LeftCard.Content = model.HasPair ? new LinkedTaskCard(model, 0) : null;
        RightCard.Content = model.HasPair ? new LinkedTaskCard(model, 1) : null;
        LeftCard.Visibility = RightCard.Visibility = model.HasPair ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (working || completed.Task.IsCompleted) return;
        working = true;
        Problem.IsOpen = false;
        Viewport.IsEnabled = Done.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            await action(timeout.Token);
            if (completed.Task.IsCompleted) return;
            if (model.Expired) { Expire(); return; }
            if (drafting != null) HideDraft();
            Render();
        }
        catch (Exception error) when (error is InvalidOperationException or GaiaApiException or HttpRequestException
            or OperationCanceledException or InvalidDataException or JsonException)
        {
            ShowActionFailure(error);
        }
        finally
        {
            Progress.Visibility = Visibility.Collapsed;
            Viewport.IsEnabled = true;
            Done.IsEnabled = drafting == null;
            working = false;
        }
    }

    private void ShowActionFailure(Exception error)
    {
        if (completed.Task.IsCompleted) return;
        if (error is GaiaApiException { StatusCode: HttpStatusCode.Unauthorized } or
            HttpRequestException { StatusCode: HttpStatusCode.Unauthorized }) { Expire(); return; }
        if (drafting == null) Render();
        Problem.Message = error switch
        {
            InvalidOperationException => error.Message,
            _ when drafting == null => "Couldn’t confirm these requests. Reopen Linked tasks to refresh before retrying.",
            _ => "Couldn’t verify the destination. Check the Local Agent and retry. No handoff was sent."
        };
        Problem.IsOpen = true;
    }

    private async void OpenSaved(object sender, RoutedEventArgs args)
    {
        if (working || model.HasPending || model.SavedPair is not { } saved) return;
        var active = model.Candidates(null);
        if (saved.Any(check => !active.Any(choice => choice.Id == check.SessionId)))
        {
            Problem.Message = "A task in the saved pair is unavailable or archived. Reopen Linked tasks to refresh.";
            Problem.IsOpen = true;
            return;
        }
        updating = true;
        Project.SelectedIndex = 0;
        SetChoices(saved[0].SessionId, saved[1].SessionId);
        await RunAsync(model.LoadAsync);
    }

    private async void ForgetSaved(object sender, RoutedEventArgs args) => await RunAsync(model.ForgetAsync);
    private async void ResumeChecks(object sender, RoutedEventArgs args) => await RunAsync(model.ResumeAsync);
    private async void RefreshPair(object sender, RoutedEventArgs args) => await RunAsync(model.LoadAsync);
    private async void CheckTask(object sender, RoutedEventArgs args) => await RunAsync(token => model.CheckAsync(Index(sender), token));
    private async void CheckBoth(object sender, RoutedEventArgs args) => await RunAsync(token => model.CheckAsync(null, token));
    private async void RetryTask(object sender, RoutedEventArgs args) => await RunAsync(token => model.RetryAsync(Index(sender), token));
    private void OpenTask(object sender, RoutedEventArgs args) => Finish(model.Side(Index(sender)).Session?.Id);
    private void PrepareTask(object sender, RoutedEventArgs args) => Prepare(Index(sender));

    private void Prepare(int index)
    {
        if (working || !model.CanHandoff(index) || model.Side(index).Session is not { } session) return;
        drafting = index;
        Destination.Text = $"Send to {session.Repository}  /  {session.Branch}";
        DestinationTitle.Text = $"{session.Host}  ·  {session.Title}";
        var models = model.Models(index);
        var preferred = models.FirstOrDefault(item => item == session.Model) ?? models.FirstOrDefault();
        Generation.Configure(models, preferred, preferred, models.Length > 1, model.HandoffReasoning, selected =>
        {
            model.SelectHandoffModel(index, selected);
            UpdateSend();
        });
        Instructions.Text = "";
        Insert.Visibility = model.PeerSummary(index) == null ? Visibility.Collapsed : Visibility.Visible;
        Comparison.Visibility = Visibility.Collapsed;
        Draft.Visibility = Visibility.Visible;
        Done.IsEnabled = false;
        Viewport.ChangeView(0, 0, null, true);
        UpdateSend();
        Instructions.Focus(FocusState.Programmatic);
    }

    private void PromptChanged(object sender, TextChangedEventArgs args) => UpdateSend();

    private void UpdateSend()
    {
        if (drafting is not int index) return;
        Insert.IsEnabled = Instructions.Text.Length == 0;
        Send.IsEnabled = !string.IsNullOrWhiteSpace(Instructions.Text) &&
            Generation.Model is string selected && model.Models(index).Contains(selected);
    }

    private void InsertSummary(object sender, RoutedEventArgs args)
    {
        if (drafting is int index && Instructions.Text.Length == 0 && model.PeerSummary(index) is string summary)
            Instructions.Text = summary;
    }

    private async void SubmitDraft(object sender, RoutedEventArgs args)
    {
        if (drafting is int index && Generation.Model is string selected)
            await RunAsync(token => model.HandoffAsync(index, Instructions.Text, selected, token));
    }

    private void HideDraft()
    {
        drafting = null;
        model.HandoffReasoning.Refresh(null, null, null);
        Generation.Clear();
        Instructions.Text = "";
        Draft.Visibility = Visibility.Collapsed;
        Comparison.Visibility = Visibility.Visible;
        Problem.IsOpen = false;
        Done.IsEnabled = true;
    }

    private async Task<bool> ConfirmDiscardAsync(string title, string message)
    {
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = message,
            DefaultButton = ContentDialogButton.Close,
            PrimaryButtonText = "Discard",
            CloseButtonText = "Keep reviewing"
        };
        return await confirm.ShowAsync() == ContentDialogResult.Primary;
    }

    private async void CancelDraft(object sender, RoutedEventArgs args)
    {
        if (Instructions.Text.Length == 0 || await ConfirmDiscardAsync("Discard handoff?", "The instructions have not been sent."))
            HideDraft();
    }

    private async void Leave(object sender, RoutedEventArgs args)
    {
        if (working) return;
        if (drafting != null) { CancelDraft(sender, args); return; }
        if (!model.HasPending || await ConfirmDiscardAsync("Leave without confirmation?",
            "A task may already be running. Closing discards its retry request. Refresh the task before starting another run."))
            Finish(null);
    }
}
