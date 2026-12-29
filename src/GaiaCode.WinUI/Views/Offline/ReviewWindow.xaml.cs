using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;
using Windows.Storage.Pickers;

namespace GaiaCode.Views;

public sealed partial class ReviewWindow : Window
{
    public OfflineReviewViewModel ViewModel { get; } = new();
    private bool choosing;

    public ReviewWindow()
    {
        InitializeComponent();
        App.ApplyWindowBrand(this);
        Bindings.Update();
        ViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(ViewModel.Sections)) return;
            var opened = ViewModel.Sections.Length != 0;
            Welcome.Visibility = opened ? Visibility.Collapsed : Visibility.Visible;
            Workspace.Visibility = opened ? Visibility.Visible : Visibility.Collapsed;
        };
    }

    private void ChangeWrap(object sender, RoutedEventArgs args)
    {
        bool wrap = WrapLines.IsChecked is true;
        Viewer.HorizontalScrollMode = wrap ? ScrollMode.Disabled : ScrollMode.Auto;
        Viewer.HorizontalScrollBarVisibility = wrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        ContentText.TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
    }

    private async void OpenReview(object sender, RoutedEventArgs args)
    {
        if (choosing) return;

        choosing = true;
        Problem.IsOpen = false;
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".json");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;

            await using var stream = await file.OpenStreamForReadAsync();
            await ViewModel.OpenAsync(stream);
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidDataException
            or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Problem.Message = "Open a valid Code session JSON snapshot up to 2 MiB.";
            Problem.IsOpen = true;
        }
        finally
        {
            choosing = false;
        }
    }

    private void OnSectionChanged(object sender, SelectionChangedEventArgs args)
    {
        ViewModel.SelectedSection = Section.SelectedItem as SectionEntry;
        Viewer.ChangeView(0, 0, null, true);
    }
}
