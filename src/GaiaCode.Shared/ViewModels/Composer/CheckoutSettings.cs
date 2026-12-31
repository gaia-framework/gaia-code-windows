using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

/// <summary>Changes apply to a new conversation only. Keep restrictions when an advertised target disappears.</summary>
public sealed class CheckoutSettings
{
    public const string FullWarning = "GAIA can run commands as you, access files outside this checkout and use your " +
        "credentials, including GitHub CLI logins. Disconnect the Local Agent to revoke access.";

    private string? targetId;
    private CodeBranches? discovered;

    public CodeCheckoutOptions Value { get; private set; } = new();

    public void Clear()
    {
        targetId = null;
        discovered = null;
        Value = new();
    }

    public void Select(CodeTarget? target)
    {
        if (target == null || target.Id == targetId) return;
        targetId = target.Id;
        discovered = null;
        Value = new(DefaultMode(target));
    }

    public void Restore(CodeTarget target, CodeCheckoutOptions prior)
    {
        targetId = target.Id;
        discovered = null;
        Value = prior with { AccessMode = prior.AccessMode == "full" ? DefaultMode(target) : prior.AccessMode };
    }

    public void SetAccess(string mode) => Value = Value with { AccessMode = mode };
    public void ResetAccess(CodeTarget target)
    {
        if (targetId == target.Id) Value = Value with { AccessMode = DefaultMode(target) };
    }
    public void SetBase(string? branch) => Value = Value with { BaseBranch = branch };
    public void SetRepositories(string[]? ids) => Value = Value with { AdditionalTargetIds = ids };

    private static string? DefaultMode(CodeTarget target) =>
        target.AccessModes switch
        {
            null => null,
            var modes when modes.Contains("workspace") => "workspace",
            _ => "read"
        };

    public static string Describe(string? mode) => mode switch
    {
        "read" => "Read only",
        "full" => "Full access",
        "workspace" => "Workspace access",
        _ => "Permissions"
    };

    public static string[] Branches(CodeTarget target)
    {
        string[] configured = target.Local ? [] : target.BaseBranches ?? [];
        return configured.Prepend(target.Branch)
            .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.Ordinal).ToArray();
    }

    public bool UpdateBranches(CodeTarget target, CodeBranches? response)
    {
        if (targetId != target.Id) return false;
        discovered = response?.DefaultBranch == target.Branch ? response : null;
        return discovered != null;
    }

    public string[] StartingBranches(CodeTarget target)
    {
        if (targetId != target.Id || discovered is not { } current || current.DefaultBranch != target.Branch)
            return Branches(target);

        return current.Branches.Prepend(target.Branch).Distinct(StringComparer.Ordinal).ToArray();
    }

    public static CodeTarget[] Eligible(CodeTarget target, CodeCapabilities? access)
    {
        var allowed = (target.RelatedTargetIds ?? []).ToHashSet(StringComparer.Ordinal);
        return (access?.Targets ?? []).Where(item => item.Id != target.Id && allowed.Contains(item.Id))
            .DistinctBy(item => item.Id).ToArray();
    }

    public string? Issue(CodeTarget target, CodeCapabilities? capabilities)
    {
        if (Value.AccessMode == "full" && !target.Local ||
            Value.AccessMode is { } mode && !(target.AccessModes ?? []).Contains(mode))
            return "Select a permission level available for this repository.";
        if (Value.BaseBranch is { } start && !StartingBranches(target).Contains(start))
            return "Select an available starting branch.";
        if (Value.AdditionalTargetIds?.Count > 15)
            return "Choose up to 15 additional repositories.";
        if (Value.AdditionalTargetIds is { } ids && (target.RelatedTargetIds == null ||
            ids.Except(Eligible(target, capabilities).Select(item => item.Id)).Any()))
            return "The approved repositories changed. Review your workspace settings.";
        return null;
    }

    public static Uri? GitHubSettings(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && uri.UserInfo.Length == 0 &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)
            ? new Uri(uri, "/integrations/github") : null;
}
