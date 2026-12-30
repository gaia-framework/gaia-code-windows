using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record ConversationTurn(CodeTurn Turn, int Index = 0)
{
    public string Prompt => Turn.Prompt;
    public CodeAttachment[]? Attachments => Turn.Attachments;
    public string Summary => Turn.Summary;
    public CodeClarification[]? Clarifications => Run == null ? Turn.Clarifications : null;
    public SteeringMessage[] Steering { get; } = SteeringMessage.From(Turn.Steering);
    public RunActivityViewModel? Run { get; } = RunActivityViewModel.FromTurn(Turn);

    internal bool Matches(CodeTurn next)
    {
        if (ReferenceEquals(next, Turn)) return true;
        if (Turn.Prompt != next.Prompt || Turn.Summary != next.Summary || Turn.Model != next.Model ||
            Turn.ReasoningEffort != next.ReasoningEffort ||
            !(Turn.Attachments ?? []).SequenceEqual(next.Attachments ?? []) ||
            !(Turn.Steering ?? []).SequenceEqual(next.Steering ?? []) ||
            !(Turn.Clarifications ?? []).SequenceEqual(next.Clarifications ?? []))
            return false;

        var prior = Turn.Activity;
        var current = next.Activity;
        if (prior == null || current == null) return prior == current;
        return prior == current with { Entries = prior.Entries, Agents = prior.Agents } &&
            AgentGroup.SameMembers(prior.Agents, current.Agents) &&
            (prior.Entries ?? []).SequenceEqual(current.Entries ?? []);
    }
}
