using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record AgentWorkspaceChoice(string? Id, string Name)
{
    private static readonly AgentWorkspaceChoice Shared = new("shared", "Shared workspace");
    private static readonly AgentWorkspaceChoice Isolated = new("isolated", "Separate worktrees");
    private static readonly AgentWorkspaceChoice Advice = new(null, "Advice only");

    private static readonly AgentWorkspaceChoice[] AllChoices = [Shared, Isolated, Advice];
    private static readonly AgentWorkspaceChoice[] LegacyChoices = [Advice, Isolated];

    public static AgentWorkspaceChoice[] Choices(CodeCapabilities? access, CodeTarget? target, string? mode)
    {
        if (!DelegationMode.CanEdit(access, target, mode)) return [];
        return access!.SharedAgentEdits ? AllChoices : LegacyChoices;
    }

    public static AgentWorkspaceChoice From(string? id) => id switch
    {
        "shared" => Shared,
        "isolated" => Isolated,
        _ => Advice
    };

    public static AgentWorkspaceChoice Saved(CodeSession session) =>
        From(session.AgentEdits ? session.AgentWorkspace ?? "isolated" : null);

    public string Explain(bool local) => Id switch
    {
        "shared" => "Specialists edit task files directly. Revision checks and tool approvals still apply.",
        "isolated" when local => "Specialists use temporary server worktrees with only the files the lead reads. The lead reviews edits before import.",
        "isolated" => "Each specialist edits a separate worktree. The lead reviews edits before import.",
        _ => "Specialists advise the lead. Only the lead can edit files."
    };
}
