using System.Net;
using Gaia.Sdk.Code;
using GaiaCode.Services;

namespace GaiaCode.ViewModels;

public sealed record CheckGroupRow(string Id, string Caption, string Status, bool CanOpen);

public sealed partial class LinkedTasksViewModel
{
    private readonly Dictionary<Guid, string> checkStatus = [];

    public bool OffersGroups => client is ICheckGroupClient && access is
        { Available: true, CheckBatches: true, CanReview: true, Projects: true } && !Expired;

    public bool GroupSaved => OffersGroups && organization.CheckBatch != null;
    public string GroupMessage { get; private set; } = "";
    public bool AllowsChecks => access.Actions?.Contains("rerun") is true;

    public LinkedChoice[] GroupChoices(string? project) => Candidates(project).Where(item =>
        item.Reviewable && item.TargetId != null && access.Targets?.Any(t => t.Id == item.TargetId) is true).ToArray();

    public CheckGroupRow[] GroupRows { get; private set; } = [];

    private void RefreshGroupRows() => GroupRows = (organization.CheckBatch ?? []).Select(entry =>
    {
        var choice = choices.FirstOrDefault(item => item.Id == entry.SessionId);
        var status = checkStatus.GetValueOrDefault(entry.RequestId, "Refresh to see current checks");
        return new CheckGroupRow(entry.SessionId, choice?.Caption ?? "Task unavailable or archived",
            choice == null ? "Reopen Linked tasks to check access." : status, choice != null);
    }).ToArray();

    private async Task<ICheckGroupClient> AuthorizeGroupAsync(bool run, CancellationToken token, string[]? ids = null)
    {
        token.ThrowIfCancellationRequested();
        if (!OffersGroups || HasPending || client is not ICheckGroupClient api)
            throw new InvalidOperationException("Finish any pending comparison before managing check groups.");

        var fresh = await api.RefreshAccessAsync(token);
        if (fresh is not { Available: true, Projects: true, CheckBatches: true, CanReview: true } ||
            fresh.DraftScope != access.DraftScope || run && (!AllowsChecks || fresh.Actions?.Contains("rerun") is not true))
            throw new InvalidOperationException("Access changed. Reopen Linked tasks before continuing.");

        if (ids != null)
            foreach (var id in ids)
            {
                var choice = choices.FirstOrDefault(row => row.Id == id);
                if (choice?.TargetId == null || fresh.Targets?.Any(t => t.Id == choice.TargetId) is not true)
                    throw new InvalidOperationException("A task is no longer available. Refresh access before continuing.");
            }
        return api;
    }

    private async Task<CodeSession> ReadGroupTaskAsync(string id, CancellationToken token)
    {
        var task = await client.ReadAsync(id, token);
        var choice = choices.FirstOrDefault(item => item.Id == id);
        if (task.Id != id || choice?.TargetId == null || choice.TargetId != task.TargetId ||
            task.Version < choice.Version || Target(task) == null)
            throw new InvalidOperationException("A task or its access changed. Reopen Linked tasks before continuing.");
        return task;
    }

    private async Task ConfirmSavedAsync(CodeLinkedCheck[] shown, CancellationToken token)
    {
        var current = await client.ProjectsAsync(token);
        if (current.Version < organization.Version || current.CheckBatch?.SequenceEqual(shown) is not true)
            throw new InvalidOperationException("Another client changed the group. Reopen Linked tasks to review it.");
        organization = current;
    }

    public Task RefreshGroupAsync(CancellationToken token = default) => RunAsync(async () =>
    {
        GroupMessage = "";
        checkStatus.Clear();
        var saved = organization.CheckBatch ?? throw new InvalidOperationException("No saved check group.");
        await AuthorizeGroupAsync(false, token, saved.Select(row => row.SessionId).ToArray());
        await ConfirmSavedAsync(saved, token);
        foreach (var entry in saved)
        {
            var row = await ReadGroupTaskAsync(entry.SessionId, token);
            var index = Array.FindIndex(choices, item => item.Id == row.Id);
            choices[index] = choices[index] with
            {
                Version = row.Version,
                Caption = Caption(row),
                Reviewable = row.State == "review" && row.QueuedPrompt == null
            };
            checkStatus[entry.RequestId] = row.State switch
            {
                "review" when row.Review?.Revision != entry.Revision => "Revision changed · Open task",
                "review" => $"{new ReviewChecks(row.Review).Heading} · {entry.Revision[..Math.Min(9, entry.Revision.Length)]}",
                _ => row.StateLabel
            };
        }
        GroupMessage = "Latest results loaded. Refresh again if a task is running.";
    });

    public Task ForgetGroupAsync(CancellationToken token = default) => RunAsync(async () =>
    {
        if (!GroupSaved) throw new InvalidOperationException("No saved check group.");
        var api = await AuthorizeGroupAsync(false, token);
        NeedsRefresh = true;
        organization = await api.ForgetChecksAsync(organization.Version, token);
        checkStatus.Clear();
        GroupMessage = "Group cleared. Running tasks continue.";
    });

    public Task StartGroupAsync(string[] selected, CancellationToken token = default) =>
        RunAsync(() => DispatchGroupAsync(selected.ToArray(), token));

    public Task ResumeGroupAsync(CancellationToken token = default) =>
        RunAsync(() => DispatchGroupAsync(null, token));

    private async Task DispatchGroupAsync(string[]? selected, CancellationToken token)
    {
        var saved = organization.CheckBatch;
        var ids = selected ?? saved?.Select(item => item.SessionId).ToArray() ?? [];
        if ((selected != null) == (saved != null) || ids.Length is < 2 or > 8 ||
            ids.Distinct().Count() != ids.Length || ids.Any(id => !choices.Any(c => c.Id == id)))
            throw new InvalidOperationException("Select two to eight different active reviews.");

        GroupMessage = "";
        checkStatus.Clear();
        var api = await AuthorizeGroupAsync(true, token, ids);
        var rows = await Task.WhenAll(ids.Select(id => ReadGroupTaskAsync(id, token)));
        bool Ready(CodeSession row) => row.QueuedPrompt == null && access.Allows(row, "rerun");
        if (selected != null)
        {
            if (rows.Any(row => !Ready(row) || !choices.Any(c => c.Id == row.Id && c.Reviewable && c.Version == row.Version)))
                throw new InvalidOperationException("A review changed. Reopen Linked tasks and check your selection.");
            NeedsRefresh = true;
            organization = await api.SaveChecksAsync(organization.Version, rows, token);
            saved = organization.CheckBatch;
        }
        if (saved == null || !saved.Select(item => item.SessionId).SequenceEqual(ids) ||
            saved.DistinctBy(item => item.RequestId).Count() != ids.Length || saved.Any(item => item.RequestId == Guid.Empty))
            throw new InvalidOperationException("The saved group could not be confirmed.");

        List<LinkedOperation> operations = [];
        foreach (var (entry, row) in saved.Zip(rows))
        {
            if (!Ready(row) || row.Version != entry.Version || row.Review?.Revision != entry.Revision)
            {
                if (selected != null) throw new InvalidOperationException("The saved reviews changed.");
                checkStatus[entry.RequestId] = "Skipped · Review changed or unavailable";
                continue;
            }
            operations.Add(new(row, entry.RequestId));
            checkStatus[entry.RequestId] = "Not sent";
        }

        await SendGroupAsync(operations, ids, saved, token);
    }

    private async Task SendGroupAsync(List<LinkedOperation> operations, string[] ids, CodeLinkedCheck[] saved,
        CancellationToken token)
    {
        int accepted = 0;
        foreach (var pairToRun in operations.Chunk(2))
        {
            // Another device can forget or replace a group while this window is open.
            await AuthorizeGroupAsync(true, token, ids);
            await ConfirmSavedAsync(saved, token);
            token.ThrowIfCancellationRequested();
            NeedsRefresh = true;
            var results = await Task.WhenAll(pairToRun.Select(op => SendGroupCheckAsync(op, token)));
            foreach (var (op, result) in pairToRun.Zip(results))
            {
                checkStatus[op.RequestId] = result.Message;
                if (result.Accepted) accepted++;
            }
            if (results.Any(result => result.Denied)) break;
        }
        GroupMessage = operations.Count == 0 ? "No unchanged reviews remain. Refresh results to see the latest checks." :
            $"{accepted} of {operations.Count} requests accepted. Refresh results to check progress.";
    }

    private async Task<(string Message, bool Accepted, bool Denied)> SendGroupCheckAsync(
        LinkedOperation operation, CancellationToken token)
    {
        try
        {
            var next = await client.SendAsync(operation, token);
            var task = operation.Destination;
            if (next.Id != task.Id || next.TargetId != task.TargetId || next.Version < task.Version)
                return ("Unexpected task response · Check access", false, true);
            return ("Request accepted", true, false);
        }
        catch (Exception error) when (Expected(error))
        {
            var status = Status(error);
            if (status == HttpStatusCode.Unauthorized) Expired = true;
            return status switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound =>
                    ("Access unavailable", false, true),
                HttpStatusCode.Conflict => ("Review changed", false, false),
                null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError =>
                    ("Unconfirmed · Refresh and resume", false, false),
                _ => ("Request declined", false, false)
            };
        }
    }
}
