using System.Text.Json;

namespace GaiaCode.Services;

public sealed record FolderRepository(string Handle, string Label, string Repository, string Branch, string Status,
    bool Owned, string? Reason = null);

public sealed record FolderReport(int Version, string Folder, string Operation, bool Applied,
    string PreviewHash, FolderRepository[] Repositories)
{
    public int ChangeCount => Applied ? 0 : Repositories.Count(repo =>
        Operation == "grant" ? repo.Status == "available" : repo.Owned && repo.Status == "existing");

    public bool CanApply => ChangeCount > 0;

    internal bool Matches(LocalGrant command, bool applied)
    {
        return Version == 1 && Applied == applied &&
            Operation == (command.Revoke ? "revoke" : "grant") &&
            PreviewHash is { Length: 64 } && PreviewHash.All(char.IsAsciiHexDigit) &&
            !string.IsNullOrWhiteSpace(Folder) &&
            string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(command.Repository)),
                Path.TrimEndingDirectorySeparator(Folder), StringComparison.OrdinalIgnoreCase) &&
            Repositories != null && Repositories.All(repo =>
                repo?.Status is "available" or "granted" or "existing" or "skipped" or "revoked" &&
                !string.IsNullOrWhiteSpace(repo.Label) && !string.IsNullOrWhiteSpace(repo.Repository) &&
                Path.IsPathFullyQualified(repo.Repository));
    }
}

public sealed partial record LocalGrant
{
    public IReadOnlyList<string> FolderArguments(FolderReport? preview = null)
    {
        if (!Folder) throw new InvalidOperationException("Choose a parent folder first.");
        List<string> arguments = ["--code-config", Config, "--code-folder", Repository];
        if (Revoke) arguments.Add("--revoke");
        else
        {
            arguments.AddRange((string[])["--worktrees", Worktrees]);
            if (Check.Length > 0) arguments.AddRange((string[])["--check", Check, "--image", Image]);
        }
        if (preview != null)
        {
            if (!preview.Matches(this, false) || !preview.CanApply)
                throw new InvalidOperationException("Review this folder again before applying changes.");
            arguments.AddRange((string[])["--apply", "--expected-preview", preview.PreviewHash]);
        }
        return arguments;
    }

    /// <summary>Only a matching dry run can authorize the agent to apply the reviewed repository set.</summary>
    public async Task<FolderReport?> InspectFolderAsync(FolderReport? preview = null)
    {
        if (!Folder || Validate() != null) return null;
        using var output = new MemoryStream();
        if (!await RunAsync(FolderArguments(preview), output)) return null;
        try
        {
            var report = JsonSerializer.Deserialize<FolderReport>(
                output.GetBuffer().AsSpan(0, (int)output.Length), JsonSerializerOptions.Web);
            if (report?.Matches(this, preview != null) is not true) return null;
            return preview == null || preview.PreviewHash == report.PreviewHash ? report : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
