using Gaia.Sdk.Code;

namespace GaiaCode.Services;

/// <summary>The request identity and approved destination stay fixed during a retry.</summary>
public sealed record LinkedOperation(CodeSession Destination, Guid RequestId, string? Instructions = null, string? Model = null);

public interface ILinkedTasksClient
{
    Task<CodeSession> ReadAsync(string id, CancellationToken token);
    Task<CodeProjects> ProjectsAsync(CancellationToken token);
    Task<CodeProjects> LinkAsync(long version, string first, string second, CancellationToken token);
    Task<CodeProjects> UnlinkAsync(long version, CancellationToken token);
    Task<bool> IsCurrentAsync(CodeSession session, CancellationToken token);
    Task<CodeSession> SendAsync(LinkedOperation operation, CancellationToken token);
}

public sealed class LinkedTasksClient(CodeSessionsClient client) : ILinkedTasksClient
{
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
            : client.FollowUpAsync(destination.Id, operation.RequestId, destination.Version,
                operation.Instructions, operation.Model, null, token);
    }
}
