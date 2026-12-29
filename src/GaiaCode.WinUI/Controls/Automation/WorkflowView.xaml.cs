using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

public sealed partial class WorkflowView : UserControl
{
    private readonly CodeCapabilities access;
    private readonly WorkflowPlan plan;
    private readonly Action<string> open;
    private readonly Action<bool> enable;

    public WorkflowView(CodeCapabilities access, WorkflowPlan plan, CodeWorkflow? current,
        Action<string> open, Action<bool> enable)
    {
        this.access = access;
        this.plan = plan;
        this.open = open;
        this.enable = enable;
        InitializeComponent();
        if (current == null) Edit();
        else ShowProgress(current);
    }

    private static TextBlock Text(string text, bool bold = false) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Style = (Style)Application.Current.Resources[bold ? "BodyStrongTextBlockStyle" : "BodyTextBlockStyle"]
    };

    private string Dependencies(string[] ids) => ids.Length == 0
        ? "Independent" : "After passing · " + string.Join(", ", ids.Select(plan.Name));

    private void ShowProgress(CodeWorkflow current)
    {
        bool active = current.State == "running";
        Editor.Visibility = Visibility.Collapsed;
        NewPlan.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
        Help.Text = current.State switch
        {
            "running" => "The workflow continues while you work. Refresh to see the latest results.",
            "cancelled" => "Pending steps were cancelled. Tasks that already started can finish.",
            "blocked" => "The workflow stopped. Check your access and review the latest routine definitions.",
            _ when current.Steps.Any(row => row.State != "passed") =>
                "Some steps failed or were blocked. Open a task to inspect its results.",
            _ => "All steps passed. Open a task to inspect its results."
        };
        foreach (var step in current.Steps)
        {
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(0, 5, 0, 5) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var labels = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            labels.Children.Add(Text($"{plan.Name(step.Id)} · {step.State}", true));
            labels.Children.Add(Text(Dependencies(step.After)));
            row.Children.Add(labels);
            if (step.TaskId is { } id)
            {
                var button = new Button { Content = "Open task", VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(button, 1);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"Open {plan.Name(step.Id)} task");
                button.Click += (_, _) => open(id);
                row.Children.Add(button);
            }
            Summary.Children.Add(row);
        }
    }

    private void Edit()
    {
        Summary.Children.Clear();
        Editor.Visibility = Visibility.Visible;
        NewPlan.Visibility = Visibility.Collapsed;
        Help.Text = "Choose 2–8 approved routines. Independent steps run two at a time. A failed check blocks dependent steps.";
        foreach (var item in plan.Steps)
        {
            var title = new StackPanel { Spacing = 2, Margin = new Thickness(0, 6, 0, 6) };
            title.Children.Add(Text(item.Routine.Name, true));
            title.Children.Add(Text(Dependencies(item.After)));
            Summary.Children.Add(new Expander
            {
                Header = title,
                Content = Text(item.Routine.Describe(access)),
                HorizontalAlignment = HorizontalAlignment.Stretch
            });
        }
        Count.Text = $"{plan.Steps.Count} of 8 steps";
        Undo.IsEnabled = plan.Steps.Count > 0;
        var choices = plan.Choices;
        Routine.ItemsSource = choices;
        Routine.SelectedIndex = choices.Length > 0 ? 0 : -1;
        Routine.Visibility = Add.Visibility = choices.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Details.Visibility = Requirements.Visibility = Add.Visibility;
        RefreshChoice();
        enable(plan.CanStart);
    }

    private void RefreshChoice()
    {
        Requirements.Children.Clear();
        Details.Text = "";
        if (Routine.SelectedItem is not CodeRoutine item) return;
        Details.Text = item.Describe(access);
        if (plan.Steps.Count > 0)
            Requirements.Children.Add(Text("Wait for passing checks from", true));
        foreach (var earlier in plan.Steps.Select(step => step.Routine))
        {
            bool required = item.RequiresPassing == earlier.Id;
            Requirements.Children.Add(new CheckBox
            {
                Content = Text(earlier.Name + (required ? " (required)" : "")),
                Tag = earlier.Id,
                IsEnabled = !required,
                IsChecked = required
            });
        }
    }

    private void AddStep(object sender, RoutedEventArgs args)
    {
        if (Routine.SelectedItem is not CodeRoutine row) return;
        var after = Requirements.Children.OfType<CheckBox>().Where(box => box.IsChecked == true)
            .Select(box => (string)box.Tag).ToArray();
        plan.Add(row.Id, after);
        Edit();
    }

    private void PlanAnother(object sender, RoutedEventArgs args) => Edit();
    private void SelectRoutine(object sender, SelectionChangedEventArgs args) => RefreshChoice();

    private void RemoveLast(object sender, RoutedEventArgs args)
    {
        plan.Undo();
        Edit();
    }
}
