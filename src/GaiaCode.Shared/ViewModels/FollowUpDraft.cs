namespace GaiaCode.ViewModels;

/// <summary>Build a follow-up without changing the original draft or sending a turn.</summary>
public static class FollowUpDraft
{
    public const int Limit = 4000;

    public static string? Append(string draft, string message, bool quote)
    {
        // Even if every character pair is CRLF, this cannot fit. Avoid allocating
        // an expanded block quote for an arbitrarily long assistant message.
        if (message.Length > (quote ? 2 * Limit : Limit) || string.IsNullOrWhiteSpace(message))
            return null;

        var prefix = string.IsNullOrWhiteSpace(draft) ? "" : draft;
        var separator = prefix.Length == 0 ? "" : "\n\n";
        if (quote)
        {
            var normalized = message.Replace("\r\n", "\n").Replace('\r', '\n');
            message = "> " + normalized.Replace("\n", "\n> ") + "\n\n";
        }

        return prefix.Length <= Limit - separator.Length - message.Length
            ? prefix + separator + message
            : null;
    }
}
