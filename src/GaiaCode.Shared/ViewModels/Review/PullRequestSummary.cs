using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

/// <summary>Display the published head for one session, even after a later local commit.</summary>
public sealed record PullRequestSummary(Uri Link, string Title, string ShortHead)
{
    public static PullRequestSummary? For(CodeSession? session)
    {
        if (session == null || PublicationAction.PullRequestLink(session) is not { } link) return null;
        var state = State(session.MergedSha, session.PullRequestReady);
        var head = session.Pushed is { Length: >= 8 } sha && sha.All(char.IsAsciiHexDigit) ? sha[..8] : "";
        return new(link, $"PR #{link.Segments[^1]}  ·  {state}", head);
    }

    public static string State(string? mergedSha, bool? ready)
    {
        if (!string.IsNullOrEmpty(mergedSha)) return "Merged";
        return ready.GetValueOrDefault() ? "Ready for review" : "Draft";
    }

    public string Label => ShortHead.Length == 0 ? Title : $"{Title}, pushed commit {ShortHead}";
}
