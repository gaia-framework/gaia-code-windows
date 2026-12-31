using System.Diagnostics;
using System.Text.RegularExpressions;

namespace GaiaCode.Services;

/// <summary>Only values entered on this desktop can participate in local grant commands.</summary>
public sealed partial record LocalGrant(
    string Executable, string Config, string Handle,
    bool Revoke, string Repository = "", string Branch = "", string Worktrees = "",
    string Check = "", string Image = "", string GitHubRepository = "", bool Folder = false)
{
    [GeneratedRegex(@"^[a-zA-Z0-9][a-zA-Z0-9_-]{0,62}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex HandlePattern();

    [GeneratedRegex(@"^[a-zA-Z0-9/._:-]+@sha256:[0-9a-f]{64}$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex PinnedImage();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_][A-Za-z0-9_.-]{0,99}\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex GitHubName();

    public string? Validate()
    {
        if (!LocalPath(Executable) || !File.Exists(Executable) ||
            !Path.GetExtension(Executable).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            return "Choose a trusted local GAIA Local Agent executable.";
        if (!LocalPath(Config) || !Directory.Exists(Path.GetDirectoryName(Config)) ||
            !Path.GetExtension(Config).Equals(".json", StringComparison.OrdinalIgnoreCase) ||
            Directory.Exists(Config) || Revoke && !File.Exists(Config))
            return "Choose a private config JSON file in an existing local folder.";
        if (Folder) return ValidateParent();
        if (!HandlePattern().IsMatch(Handle)) return "Enter a short repository handle using up to 63 letters, numbers, underscores or hyphens.";
        if (Revoke) return null;
        if (ValidateFolders() is { } error) return error;
        if (!ValidBranch()) return "Enter a branch name such as develop.";
        return ValidateCheck();
    }

    private string? ValidateParent()
    {
        if (Handle.Length != 0 || Branch.Length != 0 || GitHubRepository.Length != 0)
            return "Use a single repository grant for a custom handle, base branch or GitHub export.";
        if (!LocalPath(Repository) || (!Revoke && !Directory.Exists(Repository)) ||
            Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Repository))) == null)
            return "Choose the specific parent folder that contains the repositories.";
        if (Nested(Repository, Config) || Nested(Repository, Executable))
            return "Keep the trusted Local Agent and private configuration outside the parent folder.";
        if (Revoke) return null;
        return ValidateFolders() ?? ValidateCheck();
    }

    private string? ValidateCheck()
    {
        if (Check.Length == 0 && Image.Length == 0 && GitHubRepository.Length == 0) return null;
        if (!Argument(Check) || Check.Length > 4096 || !PinnedImage().IsMatch(Image))
            return "Enter a test command and a Docker image pinned by its sha256 digest. GitHub export requires both.";
        if (GitHubRepository.Length > 0 && (!GitHubName().IsMatch(GitHubRepository) ||
            GitHubRepository.EndsWith(".git", StringComparison.OrdinalIgnoreCase)))
            return "Use the GitHub owner/repository name without a URL or .git suffix.";
        return null;
    }

    private string? ValidateFolders()
    {
        if (!LocalPath(Repository) || !Directory.Exists(Repository)) return "Choose an existing Git repository on this PC.";
        if (!LocalPath(Worktrees) || !Directory.Exists(Worktrees)) return "Choose an existing private worktree folder on this PC.";
        if (Nested(Repository, Worktrees) || Nested(Worktrees, Repository))
            return "Choose independent folders for the repository and worktrees.";
        if (Nested(Repository, Config) || Nested(Worktrees, Config))
            return "Keep the private config outside the repository and worktrees.";
        if (Nested(Repository, Executable) || Nested(Worktrees, Executable))
            return "Keep the trusted Local Agent separate from the repository and worktrees.";
        return null;
    }

    private bool ValidBranch() => Argument(Branch) &&
        (char.IsAsciiLetterOrDigit(Branch[0]) || Branch[0] == '_') &&
        Branch.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '/' or '-' or '_') &&
        !Branch.Contains("..", StringComparison.Ordinal) && Branch.Split('/').All(v =>
            v.Length > 0 && !v.StartsWith('.') && !v.EndsWith('.') && !v.EndsWith(".lock", StringComparison.Ordinal));

    private static bool Argument(string value) => !string.IsNullOrWhiteSpace(value)
        && !value.StartsWith("--", StringComparison.Ordinal) && !value.Any(char.IsControl);

    private static bool LocalPath(string path) => Argument(path) && Path.IsPathFullyQualified(path)
        && !path.StartsWith('\\') && !path.StartsWith('/') && !path.AsSpan(2).Contains(':');

    private static bool Nested(string parent, string path)
    {
        var relative = Path.GetRelativePath(parent, path);
        return relative != ".." && !relative.StartsWith(@"..\", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    public IReadOnlyList<string> Arguments()
    {
        if (Folder) return FolderArguments();
        List<string> arguments = ["--code-config", Config, Revoke ? "--code-revoke" : "--code-grant", Handle];
        if (!Revoke)
        {
            arguments.AddRange((string[])["--repository", Repository, "--branch", Branch, "--worktrees", Worktrees]);
            if (Check.Length > 0) arguments.AddRange((string[])["--check", Check, "--image", Image]);
            if (GitHubRepository.Length > 0) arguments.AddRange((string[])["--github-repository", GitHubRepository]);
        }
        return arguments;
    }

    public Task<bool> ExecuteAsync() => Folder ? Task.FromResult(false) : RunAsync(Arguments(), Stream.Null);

    private async Task<bool> RunAsync(IReadOnlyList<string> arguments, Stream output)
    {
        if (Validate() != null) return false;
        var start = new ProcessStartInfo(Executable)
        {
            WorkingDirectory = Path.GetDirectoryName(Executable)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment.Clear();
        foreach (var name in new[] { "SystemRoot", "TEMP", "TMP", "USERPROFILE", "LOCALAPPDATA", "APPDATA", "PATH", "PATHEXT", "ProgramFiles" })
            if (Environment.GetEnvironmentVariable(name) is { } value) start.Environment[name] = value;
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(Folder ? 180 : 45));
        try
        {
            process.StandardInput.Close();
            await Task.WhenAll(
                ReadOutputAsync(process.StandardOutput.BaseStream, output, timeout.Token),
                process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token),
                process.WaitForExitAsync(timeout.Token));
            return process.ExitCode == 0;
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill();
            return false;
        }
    }

    private static async Task ReadOutputAsync(Stream input, Stream output, CancellationToken cancellation)
    {
        if (output == Stream.Null)
        {
            await input.CopyToAsync(output, cancellation);
            return;
        }

        // The bounded agent scan returns a small JSON report. Drain excess output
        // without retaining it or treating a truncated response as a confirmation.
        const int limit = 4 * 1024 * 1024;
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await input.ReadAsync(buffer, cancellation)) > 0)
        {
            if (output.Length + read > limit)
            {
                output.SetLength(0);
                await input.CopyToAsync(Stream.Null, cancellation);
                return;
            }
            await output.WriteAsync(buffer.AsMemory(0, read), cancellation);
        }
    }
}
