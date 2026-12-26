using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

public sealed partial class ModelMenu : UserControl
{
    private bool updating;
    private ReasoningChoice? reasoning;
    private Action<string?>? refresh;
    private string? fallback;

    public ModelMenu() => InitializeComponent();

    internal ListView ModelList => Models;
    internal ListView EffortList => Levels;
    internal string? Model => Models.SelectedItem as string;
    internal string? Active => Model ?? fallback;
    internal string Caption => NameLabel.Text;

    internal void Configure(string[] models, string? selected, string? current, bool canSelect,
        ReasoningChoice choices, Action<string?> update)
    {
        updating = true;
        fallback = current;
        reasoning = choices;
        refresh = update;
        Models.Visibility = canSelect ? Visibility.Visible : Visibility.Collapsed;
        Fixed.Visibility = canSelect ? Visibility.Collapsed : Visibility.Visible;
        if (Models.ItemsSource is not string[] prior || !prior.SequenceEqual(models))
            Models.ItemsSource = models;
        Models.SelectedItem = selected;
        updating = false;
        UpdateEfforts();
    }

    internal void Clear()
    {
        Settings.Hide();
        updating = true;
        fallback = null;
        reasoning = null;
        refresh = null;
        Models.ItemsSource = Levels.ItemsSource = null;
        Fixed.Text = ReadOnly.Text = NameLabel.Text = EffortLabel.Text = "";
        updating = false;
    }

    private void OpeningSettings(object sender, object args)
    {
        Sheet.Width = Math.Clamp(XamlRoot.Size.Width - 52, 180, 302);
        Sheet.MaxHeight = Math.Clamp(XamlRoot.Size.Height - 88, 135, 470);
        if (Models.SelectedItem != null) Models.ScrollIntoView(Models.SelectedItem);
    }

    private void SelectedModel(object sender, SelectionChangedEventArgs args)
    {
        UpdateChecks(Models, args);
        if (!updating) UpdateEfforts();
    }

    private void ModelMarkLoaded(object sender, RoutedEventArgs args) => ShowSelection((FontIcon)sender, Models);

    private void EffortMarkLoaded(object sender, RoutedEventArgs args) => ShowSelection((FontIcon)sender, Levels);

    private static void ShowSelection(FontIcon marker, ListView list) =>
        marker.Opacity = Equals(marker.DataContext, list.SelectedItem) ? 1 : 0;

    private static void UpdateChecks(ListView list, SelectionChangedEventArgs args)
    {
        foreach (var item in args.AddedItems.Concat(args.RemovedItems))
        {
            if (list.ContainerFromItem(item) is ListViewItem row && row.ContentTemplateRoot is FrameworkElement panel &&
                panel.FindName("Mark") is FontIcon marker)
                ShowSelection(marker, list);
        }
    }

    private void UpdateEfforts()
    {
        if (reasoning == null) return;
        refresh?.Invoke(Active);
        updating = true;
        Levels.Visibility = LevelSection.Visibility = reasoning.Current == null ? Visibility.Collapsed : Visibility.Visible;
        if (!ReferenceEquals(Levels.ItemsSource, reasoning.Options))
            Levels.ItemsSource = reasoning.Options;
        Levels.SelectedItem = reasoning.Current;
        updating = false;
        UpdateLabel();
    }

    private void SelectedEffort(object sender, SelectionChangedEventArgs args)
    {
        UpdateChecks(Levels, args);
        if (updating || Levels.SelectedItem is not ReasoningOption selected) return;
        reasoning?.Choose(selected);
        UpdateLabel();
    }

    private void UpdateLabel()
    {
        var name = Active ?? "Server default";
        var option = reasoning?.Current;
        var interactive = Models.Visibility == Visibility.Visible || option != null;
        var hint = option == null ? name : $"{name} · Reasoning effort · {option.Label}";
        Fixed.Text = ReadOnly.Text = NameLabel.Text = name;
        ReadOnly.Visibility = interactive ? Visibility.Collapsed : Visibility.Visible;
        Picker.Visibility = interactive ? Visibility.Visible : Visibility.Collapsed;
        EffortLabel.Text = option?.Label ?? "";
        EffortLabel.Visibility = option == null ? Visibility.Collapsed : Visibility.Visible;
        ToolTipService.SetToolTip(ReadOnly, name);
        ToolTipService.SetToolTip(Picker, hint);
        AutomationProperties.SetName(Picker, $"Model · {hint}");
    }

    private void ModelClicked(object sender, ItemClickEventArgs args)
    {
        Models.SelectedItem = args.ClickedItem;
        if (reasoning?.Current == null) Settings.Hide();
    }

    private void EffortClicked(object sender, ItemClickEventArgs args)
    {
        Levels.SelectedItem = args.ClickedItem;
        Settings.Hide();
    }
}
