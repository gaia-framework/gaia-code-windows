using Gaia.Sdk.Code;

namespace GaiaCode.Models;

/// <summary>A lost response can be retried across progress updates, only for the same text and attempt.</summary>
public sealed record SteeringRequest(string Session, string Attempt, string Prompt, Guid Key)
{
    public static SteeringRequest Prepare(CodeSession session, string draft, SteeringRequest? previous)
    {
        var prompt = draft.Trim();
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(session.Attempt);
        if (prompt.Length > 4000)
            throw new ArgumentOutOfRangeException(nameof(draft), "Guidance cannot exceed 4000 characters.");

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
