namespace GaiaCode.Models;

public sealed record DebugLaunch(string Runtime, string Path, string Mode, string Lines, string? BreakpointPath = null);
