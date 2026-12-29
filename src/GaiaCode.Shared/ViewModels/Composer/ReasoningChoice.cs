using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record ReasoningOption(string? Value)
{
    public string Label => Value switch
    {
        null => "Auto",
        "none" => "Off",
        "xhigh" => "Extra high",
        { Length: > 0 } level => char.ToUpperInvariant(level[0]) + level[1..],
        _ => "Auto"
    };
}

/// <summary>Retain an unsent choice across polls, scoped to the selected task and exact model.</summary>
public sealed class ReasoningChoice
{
    private (string? Id, string? Model, string? Level) source;
    private readonly Dictionary<string, string?> pending = new(StringComparer.Ordinal);
    private string? selectedModel;
    public ReasoningOption[] Options { get; private set; } = [];
    public ReasoningOption? Current { get; private set; }

    public void Refresh(CodeCapabilities? access, CodeSession? session, string? model)
    {
        var next = (session?.Id, session?.Model, session?.ReasoningEffort);
        if (source != next || access == null)
        {
            source = next;
            pending.Clear();
        }

        selectedModel = model;
        var levels = access?.EffortsFor(model) ?? [];
        if (model == null || levels.Length == 0 || session is { CanContinue: false, CanQueue: false })
        {
            if (model != null) pending.Remove(model);
            Options = [];
            Current = null;
            return;
        }

        if (!Options.Select(choice => choice.Value).Skip(1).SequenceEqual(levels))
            Options = [new(null), .. levels.Select(level => new ReasoningOption(level))];

        if (!pending.TryGetValue(model, out var value))
            value = source.Model == model ? source.Level : null;
        Current = Options.FirstOrDefault(option => option.Value == value) ?? Options[0];
        if (value != Current.Value) pending.Remove(model);
    }

    public void Choose(ReasoningOption option)
    {
        if (selectedModel == null || !Options.Contains(option)) return;
        pending[selectedModel] = option.Value;
        Current = option;
    }

    public CodeReasoning ForRequest(CodeCapabilities access, string? model)
    {
        if (model != null && model == selectedModel && Current?.Value is { } value)
            return CodeReasoning.Select(access, model, value);

        // Omit the property for older servers. Send null when clearing an existing override.
        return access.ReasoningEfforts != null && source.Model == model && source.Level != null
            ? CodeReasoning.Automatic : default;
    }
}
