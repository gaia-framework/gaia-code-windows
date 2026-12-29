using System.Net;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.Services;

namespace GaiaCode.ViewModels;

public sealed record LinkedChoice(string Id, string Caption, string? ProjectId, string? TargetId, long Version,
    bool Reviewable = false);

public sealed record LinkedSide(CodeSession? Session, string Notice = "", LinkedOperation? Retry = null);

public sealed partial class LinkedTasksViewModel : ObservableObject
{
    private readonly ILinkedTasksClient client;
    private readonly CodeCapabilities access;
    private readonly LinkedChoice[] choices;
    private readonly LinkedSide[] sides = [new(null), new(null)];
    private LinkedChoice[] pair = [];
    private CodeProjects organization;

    public LinkedTasksViewModel(ILinkedTasksClient client, CodeCapabilities access, CodeProjects organization, CodeSession[] sessions)
    {
        this.client = client;
        this.access = access;
        this.organization = organization;
        Projects = [new(null, "All active tasks"), .. organization.Projects.Select(p => new ProjectChoice(p.Id, p.Name))];
        var membership = organization.Items.ToDictionary(item => item.SessionId, StringComparer.Ordinal);
        choices = sessions.Where(row => membership.GetValueOrDefault(row.Id)?.ArchivedVersion is not long archived ||
                archived < row.Version)
            .Select(row => new LinkedChoice(row.Id, Caption(row),
                membership.GetValueOrDefault(row.Id)?.ProjectId, row.TargetId, row.Version,
                row.State == "review" && row.QueuedPrompt == null))
            .ToArray();
        RefreshGroupRows();
    }

    private static string Caption(CodeSession row)
    {
        var branch = row.Branch == $"gaia/{row.Id}" && Guid.TryParse(row.Id, out _)
            ? row.Branch[..13] : row.Branch;
        return $"{row.Repository} · {branch} · {row.Title}";
    }

    public ProjectChoice[] Projects { get; }
    public LinkedChoice[] Candidates(string? project, string? other = null)
        => choices.Where(item => (project == null || item.ProjectId == project) && item.Id != other).ToArray();

    [ObservableProperty]
    public partial bool Busy { get; private set; }

    public bool HasPair => pair.Length == 2;
    public CodeLinkedCheck[]? SavedPair => access.LinkedChecks && organization.LinkedChecks is { Length: 2 } saved ? saved : null;
    public int PendingCount => Recoverable().Length;
    public bool CanResume(int index) => Recoverable().Contains(index);
    public bool NeedsRefresh { get; private set; }
    public bool HasPending => sides.Any(side => side.Retry != null);
    public bool Expired { get; private set; }
    public LinkedSide Side(int index) => sides[index];

    public void Select(string? project, string? first, string? second)
    {
        if (Busy || HasPending) throw new InvalidOperationException("Resolve pending requests first.");
        var candidates = Candidates(project);
        if (first != null && first == second) throw new ArgumentException("Choose two different tasks.");
        pair = first == null || second == null ? [] :
            [candidates.Single(item => item.Id == first), candidates.Single(item => item.Id == second)];
        sides[0] = sides[1] = new(null);
    }

    public Task LoadAsync(CancellationToken token = default)
        => RunAsync(() => ReadPairAsync(token));

    private async Task ReadPairAsync(CancellationToken token)
    {
        if (!HasPair) return;
        var results = await Task.WhenAll(pair.Select((choice, index) => ReadSideAsync(choice, index, token)));
        results.CopyTo(sides, 0);
    }

    private async Task<LinkedSide> ReadSideAsync(LinkedChoice choice, int index, CancellationToken token)
    {
        var previous = sides[index].Session ?? sides[index].Retry?.Destination;
        try
        {
            var session = await client.ReadAsync(choice.Id, token);
            var target = previous?.TargetId ?? choice.TargetId;
            if (session.Id != choice.Id || target != null && target != session.TargetId)
                return new LinkedSide(null, "The response did not match this task. Check access.");
            if (session.Version < Math.Max(choice.Version, previous?.Version ?? 0))
                return new LinkedSide(null, "The review is out of date. Refresh again.");
            if (sides[index].Retry is { } retry && session.Version == retry.Destination.Version)
                return session.Review?.Revision == retry.Destination.Review?.Revision
                    ? new LinkedSide(session, "No confirmation. Retry this request or refresh again.", retry)
                    : new LinkedSide(session, "The review changed. Check the new revision before trying again.");
            return new LinkedSide(session);
        }
        catch (Exception error) when (Expected(error))
        {
            var status = Status(error);
            if (status == HttpStatusCode.Unauthorized) Expired = true;
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                return new LinkedSide(null, "Task unavailable. Check your access.");
            return new LinkedSide(null, "Couldn’t load this task. Refresh or check access.", sides[index].Retry);
        }
    }

    private CodeTarget? Target(CodeSession session)
        => access.Targets?.FirstOrDefault(item => item.Id == session.TargetId);

    private bool Ready(int index) => !Expired && access.Available && access.CanReview &&
        sides[index] is { Retry: null, Session: { State: "review", Version: > 0, QueuedPrompt: null } session } &&
        !string.IsNullOrWhiteSpace(session.Review?.Revision) && Target(session) != null;

    public bool CanCheck(int index) => Ready(index) && access.Allows(sides[index].Session, "rerun");

    public bool CanHandoff(int index) => Ready(index) && !HasPending && access.CanCreate &&
        sides[1 - index].Session != null && sides[index].Session is { Routine: null, InterruptedBase: null } session &&
        (Target(session)?.Local is not true || access.WorktreeStatus) && Models(index).Length > 0;

    public string[] Models(int index)
    {
        if (sides[index].Session is not { } session) return [];
        var models = access.GetModelChoices();
        if (access.TurnModels && models.Length > 0) return models;
        return !string.IsNullOrWhiteSpace(session.Model) && (access.Models == null || models.Contains(session.Model))
            ? [session.Model] : [];
    }

    public ReasoningChoice HandoffReasoning { get; } = new();

    public void SelectHandoffModel(int index, string? model)
        => HandoffReasoning.Refresh(access, sides[index].Session, model);

    public string? PeerSummary(int index)
    {
        var peer = sides[1 - index].Session;
        var summary = peer?.History?.LastOrDefault()?.Summary;
        return peer?.State == "review" && summary is { Length: > 0 and <= 4000 } ? summary : null;
    }

    public Task CheckAsync(int? index, CancellationToken token = default)
        => RunAsync(async () =>
        {
            int[] indices = index == null ? [0, 1] : [index.Value];
            if (indices.Any(i => !CanCheck(i))) throw new InvalidOperationException("Refresh the reviews.");
            if (index == null && access.LinkedChecks)
            {
                NeedsRefresh = true;
                organization = await client.LinkAsync(organization.Version, pair[0].Id, pair[1].Id, token);
                if (Recoverable().Length != 2)
                    throw new InvalidOperationException("The pair changed. Refresh both reviews before running checks.");
                await DispatchSavedAsync(indices, token);
                return;
            }
            await Task.WhenAll(indices.Select(i => DispatchAsync(i, new(sides[i].Session!, Guid.NewGuid()), token)));
        });

    private int[] Recoverable()
    {
        if (!HasPair || SavedPair is not { } saved || saved[0].RequestId == saved[1].RequestId ||
            saved[0].SessionId != pair[0].Id || saved[1].SessionId != pair[1].Id) return [];
        return Enumerable.Range(0, 2).Where(i => CanCheck(i) && saved[i].RequestId != Guid.Empty &&
            sides[i].Session is { } session && session.Version == saved[i].Version &&
            session.Review?.Revision == saved[i].Revision).ToArray();
    }

    private Task DispatchSavedAsync(int[] indices, CancellationToken token)
    {
        var saved = SavedPair!;
        var requests = indices.Select(i => (Index: i, Operation:
            new LinkedOperation(sides[i].Session!, saved[i].RequestId))).ToArray();
        return Task.WhenAll(requests.Select(item => DispatchAsync(item.Index, item.Operation, token)));
    }

    public Task ResumeAsync(CancellationToken token = default)
        => RunAsync(async () =>
        {
            var eligible = Recoverable();
            if (eligible.Length == 0 || SavedPair is not { } saved)
                throw new InvalidOperationException("No unchanged reviews are pending.");
            organization = await client.ProjectsAsync(token);
            if (SavedPair?.SequenceEqual(saved) != true)
                throw new InvalidOperationException("The saved pair changed. Open the latest pair before resuming.");
            await ReadPairAsync(token);
            var current = Recoverable().Intersect(eligible).ToArray();
            if (Expired) return;
            if (current.Length == 0)
                throw new InvalidOperationException("No reviews still match the saved checks. Nothing was sent.");
            await DispatchSavedAsync(current, token);
        });

    public Task ForgetAsync(CancellationToken token = default)
        => RunAsync(async () =>
        {
            if (SavedPair == null || HasPending) throw new InvalidOperationException("Resolve pending requests first.");
            NeedsRefresh = true;
            organization = await client.UnlinkAsync(organization.Version, token);
        });

    public Task RetryAsync(int index, CancellationToken token = default)
        => RunAsync(() => DispatchAsync(index, sides[index].Retry ??
            throw new InvalidOperationException("No pending request."), token));

    public Task HandoffAsync(int index, string instructions, string model, CancellationToken token = default)
        => RunAsync(async () =>
        {
            var prompt = instructions.Trim();
            if (!CanHandoff(index) || instructions.Length > 4000 || prompt.Length == 0 || !Models(index).Contains(model))
                throw new InvalidOperationException("Review the destination, instructions and model.");
            var session = sides[index].Session!;
            SelectHandoffModel(index, model);
            var reasoning = HandoffReasoning.ForRequest(access, model);
            await DispatchAsync(index, new(session, Guid.NewGuid(), prompt, model, reasoning), token);
        });

    private async Task RunAsync(Func<Task> operation)
    {
        if (Busy || Expired) throw new InvalidOperationException("This comparison is unavailable.");
        Busy = true;
        try
        {
            await operation();
        }
        finally
        {
            RefreshGroupRows();
            Busy = false;
        }
    }

    private async Task DispatchAsync(int index, LinkedOperation request, CancellationToken token)
    {
        var expected = request.Destination;
        // A lost reply can leave the request pending while the local checkout changes.
        if (request.Instructions != null && Target(expected)?.Local is true &&
            !await client.IsCurrentAsync(expected, token))
            throw new InvalidOperationException("The local review changed. Refresh the task and check the worktree before sending.");

        NeedsRefresh = true;
        try
        {
            var response = await client.SendAsync(request, token);
            if (response.Id != expected.Id || response.TargetId != expected.TargetId)
                sides[index] = new(null, "The response did not match this task. Refresh to check access.");
            else if (response.Version < expected.Version)
                sides[index] = new(null, "The task changed. Refresh to review it.");
            else
                sides[index] = new(response, "Accepted. Refresh to check progress.");
        }
        catch (Exception error) when (Expected(error))
        {
            var status = Status(error);
            if (status == HttpStatusCode.Unauthorized) Expired = true;
            sides[index] = status switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound =>
                    new(null, "Task unavailable. Check your access."),
                HttpStatusCode.Conflict => new(null, "The task changed. Refresh before trying again."),
                null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError =>
                    new(expected, "No confirmation. Retry only this request or refresh.", request),
                _ => new(null, "Request declined. Refresh to check this task.")
            };
        }
    }

    private static bool Expected(Exception error) => error is GaiaApiException or HttpRequestException or
        OperationCanceledException or JsonException or InvalidDataException;

    private static HttpStatusCode? Status(Exception error) => error switch
    {
        GaiaApiException api => api.StatusCode,
        HttpRequestException http => http.StatusCode,
        _ => null
    };
}
