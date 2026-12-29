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
