using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record SessionRow(CodeSession Session, bool Pinned, string? Project)
{
    public string Heading { get; init; } = "";
    public string? Reference { get; init; }
    public string SidebarStamp => Reference ?? Updated;
    public bool StartsGroup => Heading.Length > 0;
    public string Repository => Session.Repository;
    public string Title => Session.Title;
    public string Branch => Session.Branch;
    public string Label => $"{Repository} · {Session.Host}";
    private bool HasQuestion => ConversationViewModel.OpenQuestion(Session) != null;
    private bool HasApproval => Session is { State: "running", Approval: not null };
    private bool HasQueue => Session.State == "running" && !string.IsNullOrWhiteSpace(Session.QueuedModel);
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
            var state = Session.State == "review" ? "Review" : Session.StateLabel;
            return Reference == null ? $"{Repository} · {state}" : $"{state} · {Repository}";
        }
    }
    public string PinLabel => Pinned ? "Unpin session" : "Pin session";
    public string Activity => RequestPrefix + Session.StateLabel + (HasQueue ? " · Follow-up queued" : "");
    public string ActivityIcon => Session.State switch
    {
        _ when HasApproval => "\uEA18",
        _ when HasQuestion => "\uE897",
        _ when HasQueue => "\uE823",
        "running" => "\uE768",
        "queued" => "\uE823",
        "blocked" or "failed" => "\uE7BA",
        "review" => "\uE8A5",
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
        (Reference?.StartsWith('#') is true ? $"\nSession {Reference}" : "");
    public string Status => $"{Activity}  ·  {Session.UpdatedAt.ToLocalTime():G}";
}
