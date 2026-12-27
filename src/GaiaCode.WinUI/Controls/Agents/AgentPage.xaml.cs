using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

public sealed partial class AgentPage : Page
{
    private Specialist? member;
    private AgentTranscript? history;
    private Action? goBack;
    private bool updatePending;

    internal string? AgentId => member?.Agent.Id;

    public AgentPage()
    {
        InitializeComponent();
    }

    internal void Open(string activityId, Specialist agent, ReadAgentPage? read, Action back)
    {
        goBack = back;
        if (read != null)
        {
            history = new AgentTranscript(activityId, agent, read);
            Transcript.ItemsSource = history.Messages;
        }

        Update(agent);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (IsLoaded && member != null) BackToAgents.Focus(FocusState.Programmatic);
        });
    }

    internal void Update(Specialist agent)
    {
        if (AgentGroup.SameAgent(member?.Agent, agent.Agent)) return;

        member = agent;
        AgentName.Text = agent.Name;
        ToolTipService.SetToolTip(AgentName, agent.Name);
        Status.Text = agent.DisplayStatus;
        Assignment.Text = agent.Assignment;
        Model.Text = agent.Model;
        Usage.Display(agent.Usage, "Agent context");
        Updated.Text = agent.Updated;
        Workspace.Visibility = Show(agent.WorkspaceDescription.Length > 0);
        Workspace.Text = agent.WorkspaceDescription;
        Files.Visibility = Show(agent.Files.Length > 0);
        FileCount.Text = agent.FileCount;
        if (ChangedFiles.ItemsSource is not AgentFile[] prior || !prior.SequenceEqual(agent.Files))
            ChangedFiles.ItemsSource = agent.Files;

        Summary.Text = agent.Summary;
        Report.Visibility = Show(agent.HasSummary && history == null);
        RefreshMessages.Visibility = Show(history != null);

        if (history?.Loading == true)
            updatePending = true;
        else if (history != null)
            _ = LoadAsync();
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void GoBack(object sender, RoutedEventArgs args) => goBack?.Invoke();

    private void Refresh(object sender, RoutedEventArgs args) => _ = LoadAsync();

    private void Earlier(object sender, RoutedEventArgs args) => _ = LoadAsync(earlier: true);

    private async Task LoadAsync(bool earlier = false)
    {
        if (history is not { Loading: false } current) return;

        RefreshMessages.IsEnabled = EarlierMessages.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        Progress.IsIndeterminate = true;
        do
        {
            updatePending = false;
            await current.LoadAsync(earlier, member?.Active);
            if (current != history || member == null) return;
            earlier = false;
        } while (updatePending);

        Progress.IsIndeterminate = false;
        Progress.Visibility = Visibility.Collapsed;
        RefreshMessages.IsEnabled = EarlierMessages.IsEnabled = true;
        EarlierMessages.Visibility = Show(current.HasEarlier);
        Notice.Text = current.Notice;
        Notice.Visibility = Show(current.Notice.Length > 0);
        ConversationHeading.Visibility = Show(current.Messages.Count > 0);
        AssignmentPreview.Visibility = Show(!current.HasAssignment);
        Report.Visibility = Show(member.HasSummary && !current.HasAnswer);
    }

    internal void CloseTranscript()
    {
        var previous = history;
        history = null;
        member = null;
        goBack = null;
        Transcript.ItemsSource = null;
        Usage.Display(null);
        Progress.IsIndeterminate = false;
        previous?.Dispose();
    }
}
