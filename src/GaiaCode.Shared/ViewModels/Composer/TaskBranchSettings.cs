using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

/// <summary>Preview the name sent on a new task. The server also checks for existing branches.</summary>
public sealed record TaskBranchSettings(string? Name, string? Issue)
{
    public string Caption => Name == null ? "Task branch · Automatic (gaia/…)" : $"Task branch · {Name}";

    public static TaskBranchSettings For(CodeTarget? target, bool supported, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new(null, null);
        if (!supported) return new(text, "This server no longer offers custom branches. Choose Use automatic.");
        if (string.Equals(text, target?.Branch, StringComparison.OrdinalIgnoreCase))
            return new(text, "Choose a task branch different from the base branch.");
        if (text.Length > 128 || text.Any(char.IsWhiteSpace))
            return new(text, "Use up to 128 characters without spaces.");
        if (text.Equals("HEAD", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("refs/", StringComparison.OrdinalIgnoreCase) ||
            text.Length is 40 or 64 && text.All(char.IsAsciiHexDigit) ||
            !text.Split('/').All(ValidPart))
            return new(text, "Use a new Git branch name such as feature/calendar. Start each part with a letter or number.");
        return new(text, null);
    }

    private static bool ValidPart(string part)
    {
        if (part.Length == 0 || !char.IsAsciiLetterOrDigit(part[0]) ||
            part.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_')) ||
            part.Contains("..", StringComparison.Ordinal) || part.EndsWith('.') ||
            part.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)) return false;
        var stem = part.Split('.')[0].ToUpperInvariant();
        return stem is not ("AUX" or "PRN" or "CON" or "NUL") &&
            !(stem.Length == 4 && char.IsAsciiDigit(stem[3]) && stem[..3] is "LPT" or "COM");
    }
}
