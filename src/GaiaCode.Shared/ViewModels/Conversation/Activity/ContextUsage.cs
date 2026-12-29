using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record ContextUsage(CodeRunContext Snapshot)
{
    public decimal Percent => 100m * Snapshot.InputTokens / Snapshot.UsableTokens;
    private decimal RoundedPercent => Math.Round(Percent, MidpointRounding.AwayFromZero);
    private string Rounded => RoundedPercent switch
    {
        0 when Snapshot.InputTokens > 0 => "<1%",
        100 when Snapshot.InputTokens < Snapshot.UsableTokens => ">99%",
        _ => $"{RoundedPercent:N0}%"
    };
    public string Label => Snapshot.Accuracy switch
    {
        "measured" => Rounded,
        _ when RoundedPercent is > 0 and < 100 => $"≈{Rounded}",
        _ => $"Est. {Rounded}"
    };
    public string Description => $"Last request · {Snapshot.Accuracy} at {Snapshot.At.ToLocalTime():G}\n" +
        $"{Label} used · {Snapshot.InputTokens:N0} of {Snapshot.UsableTokens:N0} usable tokens\n" +
        $"{Snapshot.WindowTokens:N0} total · {Snapshot.ReservedOutputTokens:N0} reserved for output";

    public static ContextUsage? From(CodeRunContext? value) =>
        value is { InputTokens: >= 0, UsableTokens: > 0, ReservedOutputTokens: >= 0, WindowTokens: > 0,
            Accuracy: "measured" or "estimated" } && value.At != default &&
            value.InputTokens <= value.UsableTokens &&
            value.UsableTokens == value.WindowTokens - value.ReservedOutputTokens ? new(value) : null;
}
