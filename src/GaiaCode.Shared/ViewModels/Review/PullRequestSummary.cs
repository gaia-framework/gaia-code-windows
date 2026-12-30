using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

/// <summary>Display the published head for one session, even after a later local commit.</summary>
public sealed record PullRequestSummary(Uri Link, string Title, string ShortHead)
{
    public static PullRequestSummary? For(CodeSession? session)
    {
        if (session == null || PublicationAction.PullRequestLink(session) is not { } link) return null;
        var state = session.MergedSha is { Length: > 0 } ? "Merged"
            : session.PullRequestReady is true ? "Ready for review" : "Draft";
        var head = session.Pushed is { Length: >= 8 } sha && sha.All(char.IsAsciiHexDigit) ? sha[..8] : "";
        return new(link, $"PR #{link.Segments[^1]}  ·  {state}", head);
    }

    public string Label => ShortHead.Length == 0 ? Title : $"{Title}, pushed commit {ShortHead}";
}
