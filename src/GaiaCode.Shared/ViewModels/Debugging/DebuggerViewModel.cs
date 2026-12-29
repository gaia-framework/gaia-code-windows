using GaiaCode.Models;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed partial class DebuggerViewModel : ObservableObject
{
    private const string PausedState = "paused";
    [ObservableProperty]
    public partial CodeDebugSnapshot? Snapshot { get; private set; }

    [ObservableProperty]
    public partial string Script { get; set; } = "";

    [ObservableProperty]
    public partial string Runtime { get; set; } = "node";

    [ObservableProperty]
    public partial string Lines { get; set; } = "";

    public string Mode { get; set; } = "run";

    public string BreakpointPath { get; set; } = "";

    public string InitialFile { get; set; } = "";

    public string Conditions { get; set; } = "";

    public string Expression { get; set; } = "";

    public CodeDebugAdapter[] Adapters { get; private set; } = CodeDebugAdapter.Legacy;

    public CodeDebugAdapter? Adapter => Adapters.FirstOrDefault(a => a.Id == Runtime);

    public bool Advanced { get; private set; }

    public bool Offers(string feature) => Adapter?.Offers(feature) is true;

    public bool Active => Snapshot?.Active is true;

    public bool Paused => Snapshot?.State == PausedState;

    public bool Running => Snapshot?.State == "running";

    public string Heading => Snapshot?.State switch
    {
        "starting" => "Starting debugger…",
        "running" => "Running",
        PausedState => "Paused",
        "ended" => "Program ended",
        "error" => "Debugger error",
        _ => "Start a debug session"
    };

    public string Location
    {
        get
        {
            if (Snapshot == null)
                return "Choose a debugger and entry point for the isolated workspace.";

            var frame = Paused
                ? Snapshot.Frames.FirstOrDefault(f => f.Id == Snapshot.FrameId) ?? Snapshot.Frames.FirstOrDefault()
                : null;
            var line = frame?.Line > 0 ? frame.Line : Snapshot.Line;
            if (!Paused) line = null;
            var path = string.IsNullOrEmpty(frame?.Path) ? Snapshot.Path : frame.Path;
            var position = line > 0 ? $"  ·  Line {line}" : "";
            var reason = string.IsNullOrWhiteSpace(Snapshot.Reason) ? "" : $"  ·  {Snapshot.Reason}";

            return path + position + reason;
        }
    }

    public string Frames => Paused
        ? string.Join("\n", Snapshot!.Frames.Select(f => $"{f.Name}   {f.Path}:{f.Line}"))
        : "";

    public string Variables => Paused
        ? string.Join("\n", Snapshot!.Variables.Select(v => $"{v.Name} = {v.Value}"))
        : "";

    public string VariableSummary => Snapshot switch
    {
        { State: PausedState, Variables.Length: > 0 } => Variables,
        { State: PausedState, Runtime: "dotnet-release" } =>
            "No locals available in this frame. Release builds may optimize variables away. Try .NET · Debug to inspect them.",
        _ => "No variables reported."
    };

    public static int[]? ParseLines(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return [];

        var numbers = new List<int>();
        foreach (var value in input.Split(',', StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int line))
                return null;

            numbers.Add(line);
        }

        var result = numbers.ToArray();
        return CodeDebugRequest.ValidLines(result) ? result : null;
    }

    public void Bind(CodeShell shell, DebugLaunch? saved = null)
    {
        Advanced = shell.Adapters != null;
        Adapters = shell.AvailableAdapters;
        if (saved != null && shell.Debug == null && Adapters.Any(a =>
            a.Id == saved.Runtime && a.Supports(saved.Path) && a.Modes.Contains(saved.Mode)) &&
            ParseLines(saved.Lines) != null)
        {
            Runtime = saved.Runtime;
            Mode = saved.Mode;
            Script = saved.Path;
            Lines = saved.Lines;
            InitialFile = saved.BreakpointPath ?? "";
        }

        if (Adapter == null)
            Runtime = Adapters.FirstOrDefault()?.Id ?? "";
        if (Adapter?.Modes.Contains(Mode) is not true)
            Mode = Adapter?.Modes.FirstOrDefault() ?? "run";

        if (!Offers("conditional"))
            Conditions = "";

        Update(shell.Debug);
    }

    public void LoadBreakpoints(string path)
    {
        BreakpointPath = path;
        var points = Snapshot?.Points?.Where(p => p.Path == path).ToArray();
        if (points != null)
        {
            Lines = string.Join(", ", points.Select(p => p.Line));
            Conditions = points.All(p => string.IsNullOrEmpty(p.Condition))
                ? ""
                : string.Join("; ", points.Select(p => p.Condition));
        }
        else
        {
            Lines = path == Snapshot?.Path ? string.Join(", ", Snapshot.Breakpoints) : "";
            Conditions = "";
        }
    }

    public void Update(CodeDebugSnapshot? latest)
    {
        var previous = Snapshot;
        Snapshot = latest;
        if (latest == null)
            return;

        if (previous == null || latest.Runtime != previous.Runtime || latest.Path != previous.Path ||
            !previous.Active && latest.Active)
        {
            LoadLaunch(latest);
            return;
        }

        if (!latest.Active)
        {
            // Keep the path associated with the lines still visible when starting another run.
            if (previous.Active && Advanced)
                InitialFile = BreakpointPath == latest.Path ? "" : BreakpointPath;

            return;
        }

        RefreshBreakpoints(previous, latest);
    }

    private void RefreshBreakpoints(CodeDebugSnapshot previous, CodeDebugSnapshot latest)
    {
        // A polling update for a different file must not replace the user's pending edits.
        if (latest.Points != null)
        {
            var before = previous.Points?.Where(p => p.Path == BreakpointPath) ?? [];
            if (!before.SequenceEqual(latest.Points.Where(p => p.Path == BreakpointPath)))
                LoadBreakpoints(BreakpointPath);
        }
        else if (BreakpointPath == latest.Path && !latest.Breakpoints.SequenceEqual(previous.Breakpoints))
        {
            LoadBreakpoints(BreakpointPath);
        }
    }

    private void LoadLaunch(CodeDebugSnapshot latest)
    {
        Runtime = latest.Runtime;
        Script = latest.Path;
        string path = latest.Path;
        var initial = InitialFile?.Trim();
        if (!string.IsNullOrEmpty(initial))
            path = initial;
        else if (Advanced && latest.Points is { Length: > 0 })
            path = latest.Points[0].Path;

        LoadBreakpoints(path);
    }

    public void Reset()
    {
        Advanced = false;
        BreakpointPath = InitialFile = Conditions = Expression = "";
        Mode = "run";
        Snapshot = null;
        Runtime = "node";
        Script = "";
        Lines = "";
    }

    // The preview uses uniform scaling. Its letterbox margins are outside the browser.
    public CodeDebugRequest? PreviewClick(double x, double y, double viewportWidth, double viewportHeight,
        int imageWidth, int imageHeight)
    {
        return Running && Offers("browser") && !string.IsNullOrEmpty(Snapshot?.Screenshot)
            ? LiveAppViewModel.Click(x, y, viewportWidth, viewportHeight, imageWidth, imageHeight,
                BrowserViewport.From(Snapshot))
            : null;
    }

    private CodeDebugRequest? BreakpointRequest(string action)
    {
        var lines = ParseLines(Lines);
        var conditions = string.IsNullOrWhiteSpace(Conditions) ? null : Conditions.Split(';', StringSplitOptions.TrimEntries);
        string? first = Advanced && lines is { Length: > 0 } && !string.IsNullOrWhiteSpace(InitialFile)
            ? InitialFile.Trim() : null;
        bool validConditions = conditions == null || (Offers("conditional") && conditions.Length == lines?.Length &&
            conditions.All(CodeDebugRequest.ValidCondition));

        return action switch
        {
            "start" when !Active && lines != null && validConditions && Adapter?.Supports(Script) is true &&
                Adapter.Modes.Contains(Mode) && (first == null || CodeDebugRequest.ValidPath(first))
                => new(action, Runtime, Script, lines) { Mode = Advanced ? Mode : null, Conditions = conditions, BreakpointPath = first },
            "breakpoints" when (Paused || Running) && lines != null && validConditions &&
                (!Advanced || CodeDebugRequest.ValidPath(BreakpointPath))
                => new(action, Path: Advanced ? BreakpointPath : null, Lines: lines) { Conditions = conditions },
            _ => null
        };
    }

    public CodeDebugRequest? Request(string action)
    {
        return action switch
        {
            "start" or "breakpoints" => BreakpointRequest(action),
            "restart" when Advanced && (Running || Paused) => new(action),
            "watch" when Paused && Offers("watches") && CodeDebugRequest.ValidWatch(Expression.Trim())
                => new(action) { Expression = Expression.Trim() },
            "capture" when Offers("browser") && (Paused || Running) => new(action),
            "continue" or "next" or "stepIn" or "stepOut" when Paused => new(action),
            "pause" when Running => new(action),
            "stop" when Active => new(action),
            _ => null
        };
    }
}
