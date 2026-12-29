using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace GaiaCode.Controls;

public sealed partial class ModelMenu : UserControl
{
    private bool updating;
    private ReasoningChoice? reasoning;
    private Action<string?>? refresh;
    private string? fallback;
    private string[] catalog = [];
    private CodeCapabilities? media;

    public ModelMenu() => InitializeComponent();

    internal ListView ModelList => this.Models;
    internal TextBox Filter => this.Search;
    internal ListView EffortList => this.Levels;
    internal string? Model { get; private set; }
    internal string? Active => Model ?? fallback;
    internal string Caption => this.NameLabel.Text;

    internal void Configure(string[] models, string? selected, string? current, bool canSelect,
        ReasoningChoice choices, Action<string?> update, CodeCapabilities? capabilities = null)
    {
        media = capabilities;
        updating = true;
        fallback = current;
        reasoning = choices;
        refresh = update;
        Model = selected;
        catalog = models;
        Search.Visibility = canSelect ? Visibility.Visible : Visibility.Collapsed;
        Fixed.Visibility = canSelect ? Visibility.Collapsed : Visibility.Visible;
        FilterModels();
        updating = false;
        UpdateEfforts();
    }

    internal void Clear()
    {
        media = null;
        Settings.Hide();
        updating = true;
        fallback = null;
        catalog = [];
        Model = null;
        Search.Text = "";
        reasoning = null;
        refresh = null;
        Models.ItemsSource = Levels.ItemsSource = null;
        Fixed.Text = ReadOnly.Text = NameLabel.Text = EffortLabel.Text = "";
        updating = false;
    }

    private void OpeningSettings(object _, object __)
    {
        Search.Text = "";
        Sheet.ChangeView(null, 0, null, true);
        Sheet.Width = Math.Clamp(XamlRoot.Size.Width - 52, 180, 302);
        Sheet.MaxHeight = Math.Clamp(XamlRoot.Size.Height - 88, 135, 470);
        FilterModels();
        if (Models.SelectedItem != null) Models.ScrollIntoView(Models.SelectedItem);
    }

    private void SearchChanged(object sender, TextChangedEventArgs args)
    {
        if (!updating) FilterModels();
    }

    private void ClosedSettings(object _, object __) => this.Search.Text = "";

    private void SearchKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter || Models.Items.Count != 1) return;
        args.Handled = true;
        Models.SelectedIndex = 0;
        if (reasoning?.Current == null) Settings.Hide();
        else Levels.Focus(FocusState.Keyboard);
    }

    private void FilterModels()
    {
        var selectable = Search.Visibility == Visibility.Visible;
        var terms = Search.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var matches = terms.Length == 0 ? catalog : catalog.Where(name =>
            terms.All(term => name.Contains(term, StringComparison.OrdinalIgnoreCase))).ToArray();

        // Filtering hides rows without choosing a new model or losing the current effort.
        var restore = updating;
        updating = true;
        Models.Visibility = selectable && matches.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        NoMatches.Visibility = selectable && matches.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Models.ItemsSource is not string[] prior || !prior.SequenceEqual(matches))
            Models.ItemsSource = matches;
        Models.SelectedItem = Model != null && matches.Contains(Model) ? Model : null;
        UpdateHeading();
        updating = restore;
    }

    private void SelectedModel(object sender, SelectionChangedEventArgs args)
    {
        UpdateChecks(Models, args);
        if (updating || Models.SelectedItem is not string selected) return;
        Model = selected;
        UpdateEfforts();
    }

    private void ModelMarkLoaded(object sender, RoutedEventArgs args) => ShowSelection((FontIcon)sender, this.Models);

    private void MediaLoaded(object sender, RoutedEventArgs args)
    {
        var label = (TextBlock)sender;
        DescribeMedia(label, label.DataContext as string);
    }

    private void MediaChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        => DescribeMedia((TextBlock)sender, args.NewValue as string);

    private void DescribeMedia(TextBlock label, string? model)
    {
        if (media?.MediaInputs is not { Count: > 0 } || model == null)
        {
            label.Visibility = Visibility.Collapsed;
            return;
        }

        var inputs = media.MediaFor(model);
        label.Text = inputs.Length > 0 ? string.Join(" · ", inputs.Select(kind => kind switch
        {
            "image" => "Images",
            "audio" => "Audio",
            _ => "Video"
        })) : "Text only";
        label.Visibility = Visibility.Visible;
    }

    private void EffortMarkLoaded(object sender, RoutedEventArgs args) => ShowSelection((FontIcon)sender, this.Levels);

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
        UpdateHeading();
        var name = Active ?? "Server default";
        var option = reasoning?.Current;
        var interactive = Search.Visibility == Visibility.Visible || option != null;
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

    private void UpdateHeading()
    {
        ReasoningHeading.Text = !string.IsNullOrWhiteSpace(Search.Text) && Active != null
            ? $"Reasoning effort · {Active}" : "Reasoning effort";
    }

    private void ModelClicked(object sender, ItemClickEventArgs args)
    {
        Models.SelectedItem = args.ClickedItem;
        if (reasoning?.Current == null) Settings.Hide();
    }

    private void EffortClicked(object sender, ItemClickEventArgs args)
    {
        this.Levels.SelectedItem = args.ClickedItem;
        this.Settings.Hide();
    }
}
