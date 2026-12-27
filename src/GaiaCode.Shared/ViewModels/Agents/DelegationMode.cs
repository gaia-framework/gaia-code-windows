using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record DelegationMode(string? Id, string Name, string Description)
{
    private static readonly DelegationMode Off = new(null, "Off", "The coding agent handles this task on its own.");

    private static readonly DelegationMode[] Modes =
    [
        new("standard", "Subagents",
            "Specialists review separate assignments and report back to the lead."),
        new("team", "Agent team",
            "The lead assigns work to a team of specialists and reviews their results.")
    ];

    public static DelegationMode? For(string? id) => Modes.FirstOrDefault(mode => mode.Id == id);

    public static bool CanEdit(CodeCapabilities? capabilities, CodeTarget? target, string? delegation) =>
        capabilities is { AgentEdits: true } && capabilities.SupportsDelegation(delegation) &&
        target != null && (!target.Local || capabilities.LocalAgentEdits);

    public static DelegationMode[] Choices(CodeCapabilities? capabilities, CodeSession? session)
    {
        if (session != null)
            return For(session.Delegation) is { } saved ? [saved] : [];

        if (capabilities?.DelegationModes is not { Length: > 0 }) return [];

        var available = Modes.Where(mode => capabilities.SupportsDelegation(mode.Id)).ToArray();
        return available.Length > 0 ? [Off, .. available] : [];
    }
}
