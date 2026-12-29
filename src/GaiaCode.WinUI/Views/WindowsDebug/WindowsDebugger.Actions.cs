using GaiaCode.Services.WindowsDebug;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class WindowsDebugger
{
    private ContentDialog Approval(bool run, bool attach)
    {
        var build = model.Build!;
        var fields = new StackPanel { Spacing = 10 };
        string notice = attach
            ? "Attach only to the instance started here. Detach leaves the app running."
            : "Only start a build you trust. It runs with your Windows user permissions, including file and network access.";
        fields.Children.Add(new TextBlock { Text = notice, TextWrapping = TextWrapping.Wrap });
        fields.Children.Add(new TextBlock
        {
            Text = build.Executable,
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.Wrap
        });
        fields.Children.Add(new TextBlock
        {
            Text = $"Build fingerprint   {build.Digest[..16]}\nNetCoreDbg   {NetCoreAdapter.Version}",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
        });

        var (title, action) = (attach, run) switch
        {
            (true, _) => ("Attach debugger?", "Attach"),
            (_, true) => ("Run without debugger?", "Run app"),
            _ => ("Debug on this PC?", "Start debugging")
        };
        return new ContentDialog
        {
            XamlRoot = Surface.XamlRoot,
            Title = title,
            PrimaryButtonText = action,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            Content = new ScrollViewer { Content = fields, MaxHeight = 360 }
        };
    }

    private async void RunClick(object sender, RoutedEventArgs args) => await RequestLaunchAsync(true);

    private async void LaunchClick(object sender, RoutedEventArgs args) => await RequestLaunchAsync(false);

    private Task RequestLaunchAsync(bool run) => RunAsync(async () =>
    {
        if (model.Build == null || model.Source == null || archive == null)
            return;

        bool attach = session?.OwnsRunningApp == true;
        if (await Approval(run, attach).ShowAsync() != ContentDialogResult.Primary)
            return;

        await LaunchApprovedAsync(run, attach);
    });

    private async Task LaunchApprovedAsync(bool run, bool attach)
    {
        if (session == null)
        {
            session = new WinUiDebugSession(model.Build!, archive!);
            Observe(session);
        }

        Log.Text = "";
        if (run)
        {
            session.StartApp();
            Report("App started", "Choose Attach debugger when ready. Closing this window leaves the app open.");
            return;
        }

        attached = attach;
        Report(attach ? "Attaching" : "Starting debugger", "Waiting for the local adapter.");
        await session.ConnectAsync(attach, model.Source!, model.CurrentPoints(), model.OtherPoints());
        if (model.Paused == null)
            Report("Running", "Waiting for a breakpoint. You can pause at any time.");
    }

    private void Observe(WinUiDebugSession current)
    {
        void OnWindow(Action work) => DispatcherQueue.TryEnqueue(() =>
        {
            if (!closing && current == session)
                work();
        });

        current.Paused += stop => OnWindow(() => ShowPause(stop));
        current.Resumed += () => OnWindow(ShowRunning);
        current.Ended += reason => OnWindow(() =>
        {
            ClearFrame();
            Report("Session ended", reason);
            UpdateControls();
        });
        current.AppExited += () => OnWindow(() =>
        {
            if (!current.IsConnected)
                Report("App closed", "Start another debug session when ready.");

            UpdateControls();
        });

        current.Output += text => OnWindow(() =>
        {
            var content = Log.Text + text;
            Log.Text = content.Length > 16384 ? content[^16384..] : content;
        });
    }

    private void ClearFrame()
    {
        inspection++;
        model.ClearPause();
        Frames.ItemsSource = null;
        Objects.ItemsSource = null;
        Locals.Text = Children.Text = "";
    }

    private void ShowRunning()
    {
        ClearFrame();
        Report("Running", model.Build!.Name);
        UpdateControls();
    }

    private void ShowPause(WinUiStop stop)
    {
        ClearFrame();
        model.StopAt(stop);
        Report($"Paused · {stop.Reason}", stop.Frames.FirstOrDefault()?.Caption ?? "No stack frame available.");
        Frames.ItemsSource = stop.Frames;
        Frames.SelectedIndex = stop.Frames.Length == 0 ? -1 : 0;
        UpdateControls();
    }

    private async void FrameChanged(object sender, SelectionChangedEventArgs args)
    {
        if (Frames.SelectedItem is not WinUiFrame frame || session == null)
            return;

        int expected = ++inspection;
        Locals.Text = "Reading variables…";
        Children.Text = "";
        Objects.ItemsSource = null;
        Objects.Visibility = Visibility.Collapsed;
        try
        {
            if (model.Highlight(frame) is { } row)
            {
                changing = true;
                Files.SelectedItem = frame.Source;
                changing = false;
                SourceLines.ItemsSource = model.Rows;
                // Keep context after the current line without jumping back to the top on every step.
                int context = Math.Min(model.Rows.Length - 1, row.Number + 3);
                SourceLines.ScrollIntoView(model.Rows[context]);
                SourceLines.ScrollIntoView(row);
                UpdateControls();
            }

            var locals = await session.LocalsAsync(frame);
            if (expected != inspection || closing)
                return;

            Locals.Text = locals.Length == 0 ? "No local variables." : string.Join("\n", locals.Select(v => v.Caption));
            var expandable = locals.Where(v => v.Reference > 0).ToArray();
            Objects.ItemsSource = expandable;
            Objects.Visibility = Show(expandable.Length > 0);
        }
        catch (Exception error)
        {
            if (expected == inspection)
                Locals.Text = $"Could not inspect this frame. {error.Message}";
        }
    }

    private async void ObjectChanged(object sender, SelectionChangedEventArgs args)
    {
        if (Objects.SelectedItem is not WinUiVariable selected || session == null)
            return;

        int expected = ++inspection;
        try
        {
            var values = await session.VariablesAsync(selected.Reference);
            if (expected == inspection)
                Children.Text = string.Join("\n", values.Select(v => v.Caption));
        }
        catch (Exception error)
        {
            if (expected == inspection)
                Children.Text = $"Could not inspect this object. {error.Message}";
        }
    }

    private async void StepClick(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: string action })
            await RunAsync(() => StepAsync(action));
    }

    private async Task StepAsync(string action)
    {
        if (model.Paused is not { } stop || session == null)
            return;

        await session.StepAsync(action, stop.Thread);
        if (model.Paused == stop)
            ShowRunning();
    }

    private async void PauseClick(object sender, RoutedEventArgs args)
        => await RunAsync(() => session!.PauseAsync());

    private async void StopClick(object sender, RoutedEventArgs args) => await RunAsync(StopAsync);

    private async Task StopAsync()
    {
        await session!.DisconnectAsync();
        ClearFrame();
        Report(attached ? "Detached" : "Stopped", model.Build!.Name);
    }
}
