using System.Collections.ObjectModel;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

public sealed partial class AgentSheet : UserControl
{
    private readonly ObservableCollection<Specialist> members = [];
    private AgentGroup? shown;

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
            else if (members[i].Agent != next.Agent)
                members[i] = next;
        }
    }
}
