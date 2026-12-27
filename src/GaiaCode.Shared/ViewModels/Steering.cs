using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

/// <summary>One instruction on its originating turn, separate from any queued follow-up.</summary>
public sealed class SteeringMessage
{
    private readonly CodeSteeringNote note;

    private SteeringMessage(CodeSteeringNote note) => this.note = note;

    public string Prompt => note.Prompt;

    public bool CanReuse => note.Status == "undelivered";

    public string Label => note.Status switch
    {
        "pending" => "Steer · Waiting for the next model request",
        "applied" => "Steer · Added to model input",
        "undelivered" => "Steer · Not delivered",
        _ => "Steer · Delivery unknown"
    };

    public static SteeringMessage[] From(CodeSteeringNote[]? notes, SteeringMessage[]? prior = null)
    {
        if (notes is not { Length: > 0 })
            return [];

        if (prior?.Length == notes.Length && !prior.Where((item, index) => item.note != notes[index]).Any())
            return prior;

        return notes.Where(note => note != null && !string.IsNullOrWhiteSpace(note.Prompt))
            .Select(note => new SteeringMessage(note)).ToArray();
    }
}

/// <summary>A lost response can be retried across progress updates, only for the same text and attempt.</summary>
public sealed record SteeringRequest(string Session, string Attempt, string Prompt, Guid Key)
{
    public static SteeringRequest Prepare(CodeSession session, string draft, SteeringRequest? previous)
    {
        var prompt = draft.Trim();
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(session.Attempt);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prompt.Length, 4000, nameof(draft));

        if (previous != null && previous.Session == session.Id && previous.Attempt == session.Attempt &&
            previous.Prompt == prompt)
            return previous;

        return new(session.Id, session.Attempt, prompt, Guid.NewGuid());
    }

    public bool Confirmed(CodeSession snapshot)
    {
        bool Contains(CodeSteeringNote[]? notes) => notes?.Any(note =>
            note != null && Guid.TryParse(note.Id, out var id) && id == Key && note.Prompt == Prompt) == true;

        return snapshot.Id == Session && (Contains(snapshot.Steering) ||
            snapshot.History?.Any(turn => Contains(turn?.Steering)) == true);
    }
}
