using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record LinkedCheck(string Heading, string Output, string Status)
{
    public bool Passed => Status == "passed";
    public bool Failed => Status == "failed";
}

public sealed class LinkedTaskCard
{
    public LinkedTaskCard(LinkedTasksViewModel model, int index)
    {
        Index = index;
        var side = model.Side(index);
        var session = side.Session;
        var review = session?.Review;
        Repository = session?.Repository ?? "Task unavailable";
        Location = session == null ? "" : $"{session.Host}  /  {session.Branch}";
        State = session == null ? "" : $"{SessionStatus.Label(session)}  ·  {session.Model}";
        Title = session?.Title ?? "";
        var pullRequest = PullRequestSummary.For(session);
        PullRequestLink = pullRequest?.Link;
        PullRequestTitle = pullRequest?.Title ?? "";
        var status = new ReviewChecks(review);
        Message = SessionStatus.Message(session, status.Heading);
        var summary = session?.History?.LastOrDefault()?.Summary;
        Summary = summary == Message ? "" : summary ?? "";
        Revision = "";
        if (!string.IsNullOrWhiteSpace(review?.Revision))
        {
            Revision = $"Saved review  ·  {review.Revision[..Math.Min(10, review.Revision.Length)]}";
            if (review.Truncated) Revision += "  ·  Incomplete";
        }
        var files = (review?.Files ?? []).OfType<CodeChange>().ToArray();
        FileHeading = $"Changed files ({files.Length})";
        Files = string.Join("\n", files.Select(item => $"{item.Status}   {item.Path}"));
        CheckSummary = status.Heading;
        Checks = (review?.Checks ?? []).OfType<CodeCheck>().Select(item => new LinkedCheck(
            $"{item.Name}  ·  {(item.Status is "passed" or "failed" ? item.Status : "incomplete")}", item.Output switch
            {
                null or "" => "No output recorded.",
                { Length: > 8000 } output => "…" + output[^8000..],
                var output => output
            }, item.Status)).ToArray();
        Notice = model.CanResume(index) && side.Notice.Length == 0
            ? "Pending check · Resume to reuse the saved request." : side.Notice;
        CanRetry = side.Retry != null;
        ShowReview = review != null;
        CanOpen = session != null && !model.HasPending;
        CanCheck = model.CanCheck(index);
        CanHandoff = model.CanHandoff(index);
    }

    public int Index { get; }
    public string Repository { get; }
    public string Location { get; }
    public string State { get; }
    public string Title { get; }
    public Uri? PullRequestLink { get; }
    public string PullRequestTitle { get; }
    public bool HasPullRequest => PullRequestLink != null;
    public string Message { get; }
    public string Summary { get; }
    public string Revision { get; }
    public string FileHeading { get; }
    public string Files { get; }
    public string Notice { get; }
    public LinkedCheck[] Checks { get; }
    public bool HasNotice => Notice.Length > 0;
    public bool HasMessage => Message.Length > 0;
    public bool HasSummary => Summary.Length > 0;
    public bool HasFiles => Files.Length > 0;
    public string CheckSummary { get; }
    public bool ShowReview { get; }
    public bool CanOpen { get; }
    public bool CanRetry { get; }
    public bool CanCheck { get; }
    public bool CanHandoff { get; }
}
