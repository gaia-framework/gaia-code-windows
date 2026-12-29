using Gaia.Sdk.Code;

namespace GaiaCode.Services;

/// <summary>The request identity and approved destination stay fixed during a retry.</summary>
public sealed record LinkedOperation(
    CodeSession Destination,
    Guid RequestId,
    string? Instructions = null,
    string? Model = null,
    CodeReasoning Reasoning = default);

public interface ILinkedTasksClient
{
    Task<CodeSession> ReadAsync(string id, CancellationToken token);
    Task<CodeProjects> ProjectsAsync(CancellationToken token);
    Task<CodeProjects> LinkAsync(long version, string first, string second, CancellationToken token);
    Task<CodeProjects> UnlinkAsync(long version, CancellationToken token);
    Task<bool> IsCurrentAsync(CodeSession session, CancellationToken token);
    Task<CodeSession> SendAsync(LinkedOperation operation, CancellationToken token);
}

public interface ICheckGroupClient : ILinkedTasksClient
{
    Task<CodeCapabilities?> RefreshAccessAsync(CancellationToken token);
    Task<CodeProjects> SaveChecksAsync(long version, CodeSession[] reviews, CancellationToken token);
    Task<CodeProjects> ForgetChecksAsync(long version, CancellationToken token);
}

public sealed class LinkedTasksClient(CodeSessionsClient client) : ICheckGroupClient
{
    public Task<CodeCapabilities?> RefreshAccessAsync(CancellationToken token) => client.RefreshCapabilitiesAsync(token);

    public Task<CodeProjects> SaveChecksAsync(long version, CodeSession[] reviews, CancellationToken token)
        => client.SaveCheckBatchAsync(version, reviews, token);

    public Task<CodeProjects> ForgetChecksAsync(long version, CancellationToken token)
        => client.ForgetCheckBatchAsync(version, token);

    public Task<CodeSession> ReadAsync(string id, CancellationToken token) => client.GetAsync(id, token);

    public Task<CodeProjects> ProjectsAsync(CancellationToken token) => client.ProjectsAsync(token);

    public Task<CodeProjects> LinkAsync(long version, string first, string second, CancellationToken token)
        => client.LinkChecksAsync(version, first, second, token);

    public Task<CodeProjects> UnlinkAsync(long version, CancellationToken token)
        => client.UnlinkChecksAsync(version, token);

    public Task<bool> IsCurrentAsync(CodeSession session, CancellationToken token)
        => client.IsWorktreeCurrentAsync(session, token);

    public Task<CodeSession> SendAsync(LinkedOperation operation, CancellationToken token)
    {
        var destination = operation.Destination;
        return operation.Instructions == null
            ? client.ActAsync(operation.RequestId, destination, "rerun", cancellationToken: token)
            : client.SubmitTurnAsync(destination.Id, operation.RequestId, destination.Version,
                operation.Instructions, new CodeTurnOptions(operation.Model, operation.Reasoning), cancellationToken: token);
    }
}
