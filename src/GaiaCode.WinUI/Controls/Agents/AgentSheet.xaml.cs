using System.Collections.ObjectModel;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

public sealed partial class AgentSheet : UserControl
{
    private readonly ObservableCollection<Specialist> members = [];
    private AgentGroup? shown;
    private AgentPage? page;
    internal ReadAgentPage? Fetch { get; init; }
    internal string ActivityId { get; init; } = "";

    public AgentSheet()
    {
        InitializeComponent();
        Agents.ItemsSource = members;
    }

    internal void Update(AgentGroup group)
    {
        if (ReferenceEquals(shown, group)) return;

        shown = group;
        StatusLine.Text = group.Heading;
        while (members.Count > group.Members.Length)
            members.RemoveAt(members.Count - 1);

        for (int i = 0; i < group.Members.Length; i++)
        {
            var next = group.Members[i];
            if (i >= members.Count)
                members.Add(next);
            else if (!AgentGroup.SameAgent(members[i].Agent, next.Agent))
                members[i] = next;
        }

        if (page == null) return;
        var current = members.FirstOrDefault(agent => agent.Agent.Id == page.AgentId);
        if (current == null) ClosePage();
        else page.Update(current);
    }

    private void OpenAgent(object sender, RoutedEventArgs args)
    {
        if (page != null || sender is not Button { DataContext: Specialist member } || !members.Contains(member))
            return;

        page = new AgentPage();
        Overview.Visibility = Visibility.Collapsed;
        Details.Content = page;
        Details.Visibility = Visibility.Visible;
        page.Open(ActivityId, member, Fetch, () => ClosePage(true));
    }

    internal void ClosePage(bool restoreFocus = false)
    {
        if (page == null) return;
        var id = page.AgentId;
        page.CloseTranscript();
        page = null;
        Details.Content = null;
        Details.Visibility = Visibility.Collapsed;
        Overview.Visibility = Visibility.Visible;

        if (restoreFocus && members.FirstOrDefault(agent => agent.Agent.Id == id) is { } previous)
        {
            Agents.ScrollIntoView(previous);
            DispatcherQueue.TryEnqueue(() =>
            {
                if (page == null && IsLoaded &&
                    Agents.ContainerFromItem(previous) is ListViewItem { ContentTemplateRoot: Button button })
                    button.Focus(FocusState.Programmatic);
            });
        }
    }
}
