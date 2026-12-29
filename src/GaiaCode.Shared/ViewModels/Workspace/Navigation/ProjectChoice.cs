namespace GaiaCode.ViewModels;

public sealed record ProjectChoice(string? Id, string Title, bool Pinned = false)
{
    public string Icon => Id switch
    {
        null => "\uE8A9",
        "" => "\uE718",
        _ => Pinned ? "\uE840" : "\uE8B7"
    };

    public string AccessibleTitle => Pinned ? $"Pinned project, {Title}" : Title;
    public string Caption => Pinned ? $"📌  {Title}" : Title;
}
