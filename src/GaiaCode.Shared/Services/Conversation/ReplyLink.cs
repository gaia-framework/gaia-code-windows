namespace GaiaCode.Services;

/// <summary>External destinations that a reader can review before opening the browser.</summary>
public static class ReplyLink
{
    public static Uri? ForConfirmation(string? url)
    {
        if (url is not { Length: > 0 and <= 2048 } || url.Any(c => c < '!' || c > '~' || c == '\\') ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !uri.IsWellFormedOriginalString() || uri.UserInfo.Length > 0 || uri.IsLoopback ||
            uri.HostNameType != UriHostNameType.Dns || !uri.Host.Contains('.'))
            return null;

        // GitHub pull requests require an exact repository and number in the label.
        if (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
            uri.AbsolutePath.Contains("/pull/", StringComparison.OrdinalIgnoreCase))
            return null;

        return uri;
    }
}
