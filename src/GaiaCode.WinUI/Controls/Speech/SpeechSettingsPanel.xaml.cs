using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

public sealed partial class SpeechSettingsPanel : UserControl
{
    internal Services.TrayBehavior TrayBehavior
    {
        get => (Services.TrayBehavior)this.TrayPicker.SelectedIndex;
        set => this.TrayPicker.SelectedIndex = (int)value;
    }

    internal SpeechSettingsPanel(string endpoint, CodeSpeechCatalog catalog, SpeechSettings settings, string note,
        string[] codingModels)
    {
        InitializeComponent();
        AccountName.Text = string.IsNullOrWhiteSpace(catalog.Account) ? "Paired account" : catalog.Account;
        Server.Text = endpoint;
        GitHubSettings.NavigateUri = CheckoutSettings.GitHubSettings(endpoint);
        GitHubSettings.Visibility = GitHubSettings.NavigateUri == null ? Visibility.Collapsed : Visibility.Visible;
        Scope.Text = note;
        ThemePicker.SelectedIndex = settings.Theme;
        ThemePicker.SelectionChanged += (_, _) => settings.Theme = ThemePicker.SelectedIndex;
        if (codingModels.Length > 1)
        {
            Grid.SetColumnSpan(ThemePicker, 1);
            CodingModel.Visibility = Visibility.Visible;
            CodingModel.ItemsSource = new[] { "Server default" }.Concat(codingModels).ToArray();
            CodingModel.SelectedIndex = Array.IndexOf(codingModels, settings.CodingModel) + 1;
            ToolTipService.SetToolTip(CodingModel, CodingModel.SelectedItem);
            CodingModel.SelectionChanged += (_, _) =>
            {
                settings.CodingModel = CodingModel.SelectedIndex > 0 ? CodingModel.SelectedItem as string : null;
                ToolTipService.SetToolTip(CodingModel, CodingModel.SelectedItem);
            };
        }

        Setup(settings.Read, Reader, ReadUnavailable, ReadProvider, ReadModel, ReadVoice);
        Setup(settings.Call, Caller, CallUnavailable, CallProvider, CallModel, CallVoice);
    }

    private static void Setup(SpeechPicker source, Grid selectors, TextBlock unavailable,
        ComboBox provider, ComboBox model, ComboBox voice)
    {
        selectors.Visibility = source.Available ? Visibility.Visible : Visibility.Collapsed;
        if (!source.Available)
            return;

        void ShowSelection()
        {
            ToolTipService.SetToolTip(provider, source.Provider?.Label);
            ToolTipService.SetToolTip(model, source.Model?.Label);
            ToolTipService.SetToolTip(voice, source.Voice?.Label);
            unavailable.Visibility = source.Choice == null ? Visibility.Visible : Visibility.Collapsed;
            if (source.Choice == null)
            {
                string missing = source switch
                {
                    { Provider: null } => "provider",
                    { Model: null } => "model",
                    _ => "voice"
                };
                unavailable.Text = $"Your saved {missing} is unavailable. Choose another {missing} to resume.";
            }
        }

        void LoadVoices()
        {
            voice.ItemsSource = source.Voices;
            voice.SelectedItem = source.Voice;
            voice.IsEnabled = source.Voices.Length > 0;
            ShowSelection();
        }

        void LoadModels()
        {
            model.ItemsSource = source.Models;
            model.SelectedItem = source.Model;
            model.IsEnabled = source.Models.Length > 0;
            LoadVoices();
        }

        provider.ItemsSource = source.Providers;
        provider.SelectedItem = source.Provider;
        LoadModels();
        provider.SelectionChanged += (_, _) =>
        {
            if (provider.SelectedItem is not SpeechProvider next)
                return;

            source.Provider = next;
            LoadModels();
        };
        model.SelectionChanged += (_, _) =>
        {
            if (model.SelectedItem is not CodeSpeechModel next)
                return;

            source.Model = next;
            LoadVoices();
        };
        voice.SelectionChanged += (_, _) =>
        {
            if (voice.SelectedItem is not CodeVoice next)
                return;

            source.Voice = next;
            ShowSelection();
        };
    }
}
