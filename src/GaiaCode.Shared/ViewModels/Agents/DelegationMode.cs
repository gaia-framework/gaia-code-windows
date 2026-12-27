using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record DelegationMode(string? Id, string Name, string Description)
{
    private static readonly DelegationMode Off = new(null, "Off", "The coding agent handles this task on its own.");

    private static readonly DelegationMode[] Modes =
    [
        new("standard", "Subagents",
            "Specialists analyze individual assignments. The lead agent owns repository actions for this task."),
        new("team", "Agent team",
            "The lead agent coordinates a team of specialists and owns repository actions for this task.")
    ];

    public static DelegationMode? For(string? id) => Modes.FirstOrDefault(mode => mode.Id == id);

    public static DelegationMode[] Choices(CodeCapabilities? capabilities, CodeSession? session)
    {
        if (session != null)
            return For(session.Delegation) is { } saved ? [saved] : [];

        if (capabilities?.DelegationModes is not { Length: > 0 }) return [];

        var available = Modes.Where(mode => capabilities.SupportsDelegation(mode.Id)).ToArray();
        return available.Length > 0 ? [Off, .. available] : [];
    }
}
