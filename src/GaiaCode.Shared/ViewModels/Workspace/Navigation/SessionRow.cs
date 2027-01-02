using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record SessionRow(CodeSession Session, bool Pinned, string? Project)
{
    public string? Reference { get; init; }
    public int RepositoryCount { get; init; } = 1;
    public string SidebarStamp => Reference ?? Updated;
    public string Repository => Session.Repository;
    public string Title => Session.Title;
    public string Branch => Session.Branch;
    public string Label => $"{Repository} · {Session.Host}";
    private bool HasQuestion => ConversationViewModel.OpenQuestion(Session) != null;
    private bool HasApproval => Session is { State: "running", Approval: not null };
    private bool HasQueue => Session.State == "running" && !string.IsNullOrWhiteSpace(Session.QueuedModel);
    public bool Acknowledged { get; init; }
    public bool NeedsAttention => Session.Attention() switch
    {
        "none" => false,
        "failure" => !Acknowledged,
        _ => true
    };
    private string RequestPrefix
    {
        get
        {
            if (HasApproval) return "Approval · ";
            return HasQuestion ? "Question · " : "";
        }
    }

    public string SidebarLabel
    {
        get
        {
            var prefix = RequestPrefix;
            if (prefix.Length > 0) return prefix + Repository;
            if (HasQueue) return $"Follow-up queued · {Repository}";
            var state = SessionStatus.Label(Session);
            if (RepositoryCount > 1) return $"{RepositoryCount} repositories · {state}";
            return Reference == null ? $"{Repository} · {state}" : $"{state} · {Repository}";
        }
    }
    public string PinLabel => Pinned ? "Unpin session" : "Pin session";
    public string Activity => RequestPrefix + SessionStatus.Label(Session) + (HasQueue ? " · Follow-up queued" : "");
    public string ActivityIcon => Session.State switch
    {
        _ when HasApproval => "\uEA18",
        _ when HasQuestion => "\uE897",
        _ when HasQueue => "\uE823",
        "running" => "\uE768",
        "queued" => "\uE823",
        _ when SessionStatus.FailedReview(Session) || Session.State is "blocked" or "failed" => "\uE7BA",
        "review" => "\uE73E",
        _ => "\uE8D7"
    };

    public string Updated
    {
        get
        {
            var time = Session.UpdatedAt.ToLocalTime();
            var today = DateTimeOffset.Now;
            if (time.Date == today.Date) return time.ToString("t");
            return time.ToString(time.Year == today.Year ? "MMM d" : "d");
        }
    }

    public string Details => $"{Title}\n{Label}\n{Branch}\n{Status}" +
        (Project == null ? "" : $"\nProject: {Project}") +
        (Pinned ? "\nPinned" : "") +
        (Reference == null ? "" : $"\n{Reference}") + $"\nSession #{Session.Id}";
    public string Status => $"{Activity}  ·  {Session.UpdatedAt.ToLocalTime():G}";
}
