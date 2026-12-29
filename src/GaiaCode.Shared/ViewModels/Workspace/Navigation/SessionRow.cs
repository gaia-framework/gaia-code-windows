using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record SessionRow(CodeSession Session, bool Pinned, string? Project)
{
    public string Heading { get; init; } = "";
    public bool StartsGroup => Heading.Length > 0;
    public string Repository => Session.Repository;
    public string Title => Session.Title;
    public string Branch => Session.Branch;
    public string Label => $"{Repository} · {Session.Host}";
    private bool HasQuestion => ConversationViewModel.OpenQuestion(Session) != null;
    private bool HasApproval => Session is { State: "running", Approval: not null };
    private bool HasQueue => Session.State == "running" && !string.IsNullOrWhiteSpace(Session.QueuedModel);
    public string SidebarLabel => HasApproval ? $"Approval · {Repository}" : HasQuestion ? $"Question · {Repository}" :
        HasQueue ? $"Follow-up queued · {Repository}" :
        $"{Repository} · {(Session.State == "review" ? "Review" : Session.StateLabel)}";
    public string PinLabel => Pinned ? "Unpin session" : "Pin session";
    public string Activity => (HasApproval ? "Approval · " : HasQuestion ? "Question · " : "") +
        Session.StateLabel + (HasQueue ? " · Follow-up queued" : "");
    public string ActivityIcon => HasApproval ? "\uEA18" : HasQuestion ? "\uE897" : HasQueue ? "\uE823" : Session.State switch
    {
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
            return time.ToString(time.Date == today.Date ? "t" : time.Year == today.Year ? "MMM d" : "d");
        }
    }

    public string Details => $"{Title}\n{Label}\n{Branch}\n{Status}";
    public string Status => $"{Activity}  ·  {Session.UpdatedAt.ToLocalTime():G}";
}
