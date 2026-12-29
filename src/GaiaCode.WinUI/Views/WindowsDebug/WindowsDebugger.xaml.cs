using GaiaCode.Services.WindowsDebug;
using GaiaCode.ViewModels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace GaiaCode.Views;

public sealed partial class WindowsDebugger : Window
{
    private readonly WindowsDebugViewModel model = new();
    private WinUiDebugSession? session;
    private string? archive;
    private bool busy;
    private bool closing;
    private bool confirmedClose;
    private bool changing;
    private bool attached;
    private int inspection;

    public WindowsDebugger()
    {
        InitializeComponent();
        App.ApplyWindowBrand(this);
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(Math.Min(1100, area.Width), Math.Min(820, area.Height)));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 520;
            presenter.PreferredMinimumHeight = 560;
        }

        AppWindow.Closing += CloseWindow;
        UpdateControls();
    }

    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private async void CloseWindow(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (confirmedClose)
            return;

        args.Cancel = true;
        await RequestCloseAsync();
    }

    internal async Task<bool> RequestCloseAsync()
    {
        if (closing || busy)
            return false;

        closing = true;
        try
        {
            if (session != null)
                await session.DisposeAsync();
        }
        finally
        {
            confirmedClose = true;
            DispatcherQueue.TryEnqueue(Close);
        }

        return true;
    }

    private void FitPanels(object sender, SizeChangedEventArgs args)
    {
        bool compact = args.NewSize.Width < 570;
        Grid.SetColumn(Pickers, compact ? 0 : 1);
        Grid.SetRow(Pickers, compact ? 1 : 0);
        Pickers.Margin = compact ? new Thickness(0, 8, 0, 0) : new Thickness();
        bool narrow = args.NewSize.Width < 820;
        Grid.SetColumn(Details, narrow ? 0 : 1);
        Grid.SetRow(Details, narrow ? 1 : 0);
        Details.Width = narrow ? double.NaN : 370;
        Details.MaxHeight = narrow ? Math.Max(120, args.NewSize.Height * .31) : double.PositiveInfinity;
        Details.Margin = narrow ? new Thickness(0, 12, 0, 0) : new Thickness(12, 0, 0, 0);

        Grid.SetColumn(Steps, narrow ? 0 : 1);
        Grid.SetRow(Steps, narrow ? 1 : 0);
        Commands.RowSpacing = narrow && Steps.Visibility == Visibility.Visible ? 8 : 0;
    }

    private void UpdateControls()
    {
        bool connected = session?.IsConnected == true;
        bool owned = session?.OwnsRunningApp == true;
        bool paused = model.Paused != null && connected;
        bool ready = model.Source != null && archive != null && !busy;
        ChooseBuild.IsEnabled = ChooseAdapter.IsEnabled = !busy && !connected && !owned;
        Start.Visibility = Show(!connected);
        Run.Visibility = Show(!connected && !owned);
        Start.IsEnabled = Run.IsEnabled = ready;
        Start.Content = owned ? "Attach debugger" : "Start debugging";
        Stop.Visibility = Show(connected);
        Stop.Content = attached ? "Detach" : "Stop";
        Pause.Visibility = Show(connected && !paused);
        Steps.Visibility = Resume.Visibility = Show(paused);
        Commands.RowSpacing = Grid.GetRow(Steps) != 0 && paused ? 8 : 0;
        Files.IsEnabled = !busy && model.Build != null;
        SourceLines.IsEnabled = Frames.IsEnabled = Objects.IsEnabled = !busy;
        Resume.IsEnabled = Pause.IsEnabled = Stop.IsEnabled = !busy;
        foreach (var step in Steps.Children.OfType<Button>())
            step.IsEnabled = !busy;
        Introduction.Visibility = Show(!connected);
        Inspection.Visibility = Show(paused);
        ConsoleCard.Visibility = Show(connected || Log.Text.Length > 0);
        Markers.Text = model switch
        {
            { Source: null } => "Choose an app to see its source files.",
            { Lines.Length: 0 } => "Choose a line to set a breakpoint.",
            _ => $"Requested lines   {string.Join(", ", model.Lines)}"
        };
    }

    private void Report(string title, string text, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        Message.Title = title;
        Message.Message = text.Length > 360 ? text[..360] + "…" : text;
        Message.Severity = severity;
        Message.IsOpen = true;
    }

    private async Task RunAsync(Func<Task> operation)
    {
        if (busy || closing)
            return;

        busy = true;
        UpdateControls();
        try
        {
            await operation();
        }
        catch (Exception error)
        {
            Report("Could not complete debugger action", error.Message, InfoBarSeverity.Error);
        }
        finally
        {
            busy = false;
            UpdateControls();
        }
    }

    private async Task<string?> ChooseAsync(string extension)
    {
        var picker = new FileOpenPicker(AppWindow.Id);
        picker.FileTypeFilter.Add(extension);
        return (await picker.PickSingleFileAsync())?.Path;
    }

    private async void ChooseBuildClick(object sender, RoutedEventArgs args)
    {
        await RunAsync(async () =>
        {
            if (await ChooseAsync(".exe") is { } path)
                await OpenBuildAsync(path);
        });
    }

    private async Task OpenBuildAsync(string path)
    {
        var build = await Task.Run(() => WinUiBuild.Open(path));
        await ResetSessionAsync();
        model.Open(build);
        Heading.Text = build.Name;
        changing = true;
        Files.ItemsSource = build.Sources;
        changing = false;
        ShowSource(build.Sources[0]);
        if (model.Source != null)
            ReportReady();
    }

    private async void ChooseAdapterClick(object sender, RoutedEventArgs args)
    {
        await RunAsync(async () =>
        {
            if (await ChooseAsync(".zip") is { } path)
                await OpenAdapterAsync(path);
        });
    }

    private async Task OpenAdapterAsync(string path)
    {
        var verified = await Task.Run(() => NetCoreAdapter.Verify(path));
        await ResetSessionAsync();
        archive = verified;
        ChooseAdapter.Content = "Adapter verified";
        ReportReady();
    }

    private void ReportReady()
    {
        if (model.Build == null)
            Report("Adapter verified", "Choose the local app to debug.");
        else if (archive == null)
            Report("Choose the adapter ZIP", $"Use the official Windows x64 archive for NetCoreDbg {NetCoreAdapter.Version}.");
        else
            Report("Ready to debug", model.Build.Executable);
    }

    private async Task ResetSessionAsync()
    {
        var previous = session;
        session = null;
        if (previous != null)
            await previous.DisposeAsync();

        ClearFrame();
        Log.Text = "";
    }

    private void FileChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!changing && Files.SelectedItem is WinUiSource source)
            ShowSource(source);
    }

    private void ShowSource(WinUiSource source)
    {
        changing = true;
        try
        {
            model.Select(source);
            if (model.Paused?.Frames.FirstOrDefault(f => f.Source == source) is { } frame)
                model.Highlight(frame);
            Files.SelectedItem = source;
            SourceLines.ItemsSource = model.Rows;
            UpdateControls();
        }
        catch (Exception error)
        {
            Files.SelectedItem = model.Source;
            Report("Source unavailable", error.Message, InfoBarSeverity.Warning);
        }
        finally
        {
            changing = false;
        }
    }

    private async void ToggleMarker(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is SourceRow row)
            await RunAsync(() => ToggleAsync(row));
    }

    private async Task ToggleAsync(SourceRow row)
    {
        model.Toggle(row);
        if (session?.IsConnected != true)
            return;

        try
        {
            var accepted = await session.SetBreakpointsAsync(model.Source!, model.CurrentPoints());
            string text = accepted.Length == 0 ? "No confirmed locations." : $"Confirmed lines   {string.Join(", ", accepted)}";
            Report("Breakpoints updated", text);
        }
        catch
        {
            model.Toggle(row);
            throw;
        }
    }
}
