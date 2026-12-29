using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace GaiaCode.Controls;

public sealed partial class DebuggerView : UserControl
{
    private const string ExceptionsFeature = "exceptions";
    private sealed record FrameOption(int Id, string Label);

    private bool rendering;
    private bool wasActive;
    private string? leaseId;
    private string? setupKey;

    public DebuggerView()
    {
        InitializeComponent();
        Refresh();
    }

    public DebuggerViewModel Model { get; } = new();

    public event Action<CodeDebugRequest>? Requested;

    public void ShowSnapshot(CodeShell shell, string key)
    {
        var changed = leaseId != shell.Id;
        leaseId = shell.Id;
        setupKey = key;
        Model.Bind(shell);
        Refresh();

        if (changed && shell.Debug == null)
            RestoreSetup(shell);
    }

    public void Reset()
    {
        leaseId = setupKey = null;
        SaveStatus.Text = "";
        Model.Reset();
        Refresh();
    }

    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private static void Options<T>(ComboBox picker, T[] choices, T? selected) where T : class
    {
        if (picker.ItemsSource is not T[] previous || !previous.SequenceEqual(choices))
            picker.ItemsSource = choices;

        if (!Equals(picker.SelectedItem, selected))
            picker.SelectedItem = selected;

        picker.Visibility = Show(choices.Length > 0);
    }

    private void Refresh()
    {
        rendering = true;
        var snapshot = Model.Snapshot;
        RefreshLaunchFields();
        Heading.Text = Model.Heading;
        Location.Text = Model.Location;
        ExceptionNote.Text = string.IsNullOrWhiteSpace(snapshot?.Exception)
            ? ""
            : $"Exception message · {snapshot.Exception}";
        ExceptionNote.Visibility = Show(ExceptionNote.Text.Length > 0);
        if (Model.Active != wasActive)
        {
            wasActive = Model.Active;
            PointCard.IsExpanded = !Model.Active;
        }

        int pointCount = snapshot?.Points?.Length ?? snapshot?.Breakpoints.Length ?? 0;
        string header = Model.Offers(ExceptionsFeature) && Model.Active ? "Breakpoints and exceptions" : "Breakpoints";
        PointCard.Header = Model.Active ? $"{header} ({pointCount})" : header;
        Controls.Visibility = Show(Model.Active);
        Launch.Visibility = LaunchActions.Visibility = Show(!Model.Active);
        StackCard.Visibility = LocalsCard.Visibility = Show(Model.Paused);
        OutputCard.Visibility = Show(snapshot != null);
        Apply.Visibility = Show(Model.Active);
        Resume.Visibility = Show(Model.Paused);
        Restart.Visibility = Show(Model.Advanced);
        Restart.IsEnabled = Model.Request("restart") != null;
        Steps.Visibility = Show(Model.Paused);
        Pause.Visibility = Show(Model.Running);
        FirstFile.Visibility = Show(!Model.Active && Model.Advanced);
        if (FirstFile.Text != Model.InitialFile)
            FirstFile.Text = Model.InitialFile;

        PointPath.Visibility = Show(Model.Active && Model.Advanced);
        Conditions.Visibility = Show(Model.Offers("conditional"));
        Points.Text = string.Join("\n", (snapshot?.Points ?? []).Select(p => $"{p.Path}:{p.Line}  {p.Condition}".TrimEnd()));
        Points.Visibility = Show(Model.Active && Points.Text.Length > 0);
        ExceptionControls.Visibility = Show((Model.Paused || Model.Running) && Model.Offers(ExceptionsFeature));
        ExceptionControls.IsOn = snapshot?.BreakOnExceptions is true;
        BrowserPage.Text = snapshot?.Page ?? "";
        BrowserPage.Visibility = Show(BrowserPage.Text.Length > 0);
        Browser.Visibility = Show(Model.Offers("browser") && Model.Active);
        CaptureBrowser.IsEnabled = Model.Request("capture") != null;
        RenderScreenshot(previewVisible ? snapshot?.Screenshot : null);
        ProgramOutput.Text = snapshot?.Output is { Length: > 0 } output ? output : "No program output yet.";
        RefreshInspection();
        rendering = false;
        Validate();
    }

    private void RefreshLaunchFields()
    {
        var adapter = Model.Adapter;
        if (RuntimePicker.ItemsSource is not CodeDebugAdapter[] options ||
            !options.Select(a => (a.Id, a.Label)).SequenceEqual(Model.Adapters.Select(a => (a.Id, a.Label))))
            RuntimePicker.ItemsSource = Model.Adapters;

        RuntimePicker.SelectedIndex = Array.FindIndex(Model.Adapters, a => a.Id == Model.Runtime);
        Options(Mode, adapter?.Modes ?? [], Model.Mode);
        Mode.Visibility = Show(adapter?.Modes.Length > 1);
        Script.PlaceholderText = adapter == null ? "Relative file path" : string.Join(", ", adapter.Extensions);

        if (Script.Text != Model.Script)
            Script.Text = Model.Script;
        if (Lines.Text != Model.Lines)
            Lines.Text = Model.Lines;
        if (Conditions.Text != Model.Conditions)
            Conditions.Text = Model.Conditions;
        if (PointPath.FocusState == FocusState.Unfocused && PointPath.Text != Model.BreakpointPath)
            PointPath.Text = Model.BreakpointPath;
        if (Expression.Text != Model.Expression)
            Expression.Text = Model.Expression;
    }

    private void RefreshInspection()
    {
        var state = Model.Snapshot;
        var threads = Model.Offers("threads") ? state?.Threads ?? [] : [];
        Options(Threads, threads, threads.FirstOrDefault(t => t.Id == state?.ThreadId));

        var frames = new List<FrameOption>();
        foreach (var frame in state?.Frames ?? [])
        {
            if (frame.Id is { } id)
                frames.Add(new FrameOption(id, $"{frame.Name}  ·  {frame.Path}:{frame.Line}"));
        }
        Options(FramePicker, frames.ToArray(), frames.FirstOrDefault(f => f.Id == state?.FrameId));
        Frames.Text = Model.Frames.Length > 0 ? Model.Frames : "No stack frames reported.";

        Variables.Text = Model.VariableSummary;
        WatchRow.Visibility = Show(Model.Offers("watches"));
        Watches.Text = string.Join("\n", (state?.Watches ?? []).Select(v => $"{v.Name} = {v.Value}"));
        WatchHeading.Visibility = Watches.Visibility = FrameHeading.Visibility =
            Show(Model.Paused && Watches.Text.Length > 0);

        var expandable = Model.Offers("variables") && state != null
            ? state.Variables.Concat(state.Expanded ?? []).Where(v => v.Reference > 0).DistinctBy(v => v.Reference).ToArray()
            : [];
        Options(Objects, expandable, null);
        Expanded.Text = string.Join("\n", (state?.Expanded ?? []).Select(v => $"{v.Name} = {v.Value}"));
        Expanded.Visibility = Show(Model.Paused && Expanded.Text.Length > 0);
    }

    private void Validate()
    {
        Start.IsEnabled = Save.IsEnabled = Model.Request("start") != null;
        Apply.IsEnabled = Model.Request("breakpoints") != null && (!Model.Advanced || PointPath.Text == Model.BreakpointPath);
        Watch.IsEnabled = Model.Request("watch") != null;
        Watch.Content = Model.Snapshot?.Watches?.Any(w => w.Name == Model.Expression.Trim()) is true ? "Remove" : "Watch";
        var ready = Model.Active ? Apply.IsEnabled : Start.IsEnabled;
        if (DebuggerViewModel.ParseLines(Model.Lines) == null)
            Hint.Text = "Enter up to 64 different line numbers from 1 to 1,000,000.";
        else if (Conditions.Text.Length > 0 && !ready)
            Hint.Text = "Match one comparison to each line, for example gap > 4. Only simple comparisons are allowed.";
        else if (!Model.Active)
            Hint.Text = "Choose a relative path. Leave the list empty to start without breakpoints.";
        else
            Hint.Text = ready ? "Clear the list and choose Update to remove breakpoints for this file." : "Choose a relative file path.";
    }

    private void Edited(object sender, TextChangedEventArgs args)
    {
        if (rendering || Lines == null || Script == null || Conditions == null || Expression == null)
            return;

        Model.Script = Script.Text;
        Model.InitialFile = FirstFile.Text;
        Model.Lines = Lines.Text;
        Model.Conditions = Conditions.Text;
        Model.Expression = Expression.Text;
        Validate();
    }

    private void FileChanged(object sender, RoutedEventArgs args)
    {
        if (!rendering && Model.Active && PointPath.Text != Model.BreakpointPath)
        {
            Model.LoadBreakpoints(PointPath.Text);
            Refresh();
        }
    }

    private void RuntimeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (rendering || RuntimePicker.SelectedItem is not CodeDebugAdapter adapter)
            return;

        Model.Runtime = adapter.Id;
        Model.InitialFile = "";
        Model.Conditions = "";
        Model.Mode = adapter.Modes[0];
        Refresh();
    }

    private void ModeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (rendering || Mode.SelectedItem is not string mode)
            return;

        Model.Mode = mode;
        Validate();
    }

    private void ClickAction(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: string action } && Model.Request(action) is { } request)
            Requested?.Invoke(request);
    }

    private void ExceptionsChanged(object sender, RoutedEventArgs args)
    {
        if (!rendering && Model.Active && Model.Offers(ExceptionsFeature))
            Requested?.Invoke(new(ExceptionsFeature) { Enabled = ExceptionControls.IsOn });
    }

    private void FrameChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!rendering && Model.Paused && FramePicker.SelectedItem is FrameOption frame && frame.Id != Model.Snapshot?.FrameId)
            Requested?.Invoke(new("frame") { FrameId = frame.Id });
    }

    private void ThreadChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!rendering && Model.Paused && Threads.SelectedItem is CodeDebugThread thread && thread.Id != Model.Snapshot?.ThreadId)
            Requested?.Invoke(new("thread") { ThreadId = thread.Id });
    }

    private void ObjectChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!rendering && Model.Paused && Objects.SelectedItem is CodeDebugVariable item)
            Requested?.Invoke(new("expand") { Reference = item.Reference });
    }
}
