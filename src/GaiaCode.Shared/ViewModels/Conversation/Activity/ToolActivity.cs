using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using System.Text.Json;

namespace GaiaCode.ViewModels;

public sealed record ToolCapture(CodeDiffFile[] Files, string? Output, string Notice, string? Patch = null);

/// <summary>Only expanded rows hold read-only, in-memory captures.</summary>
public sealed partial class ToolActivity(CodeRunEntry entry) : ObservableObject
{
    private CancellationTokenSource? pending;
    public CodeRunEntry Entry => entry;
    public bool Running => entry.State == "running";
    public bool Failed => entry.State == "failed";
    public bool Completed => entry.State == "completed";
    public bool ShowState => !Completed && !Failed;
    public bool HasCommand => !string.IsNullOrWhiteSpace(entry.Command);
    public bool CanExpand => entry.HasDetail is true && Guid.TryParseExact(entry.Id, "D", out _);
    public bool HasPath => !string.IsNullOrWhiteSpace(entry.Path) && entry.Operation is "read" or "edit" or "create"
        && entry.Path.IndexOfAny(['\\', ':']) < 0 && !entry.Path.Any(char.IsControl)
        && entry.Path.Split('/').All(part => part is not ("" or "." or ".."));
    public string Label => entry.Command switch
    {
        { } command when HasCommand => command,
        _ when HasPath => entry.Path!.Split('/')[^1],
        _ => entry.Text
    };
    public string AccessibleLabel => $"{Label} · {Status} {Added} {Removed}";
    public bool HasLabel => !HasCommand;
    public string Info => $"{entry.Path ?? entry.Text}\n{Status} · {entry.At.ToLocalTime():T}";
    public string Status => entry.State switch
    {
        "running" => "Running",
        "failed" => "Failed",
        "stopped" => "Stopped",
        _ => "Completed"
    };
    public string Added => entry.Additions >= 0 ? $"+{entry.Additions:N0}" : "";
    public string Removed => entry.Deletions >= 0 ? $"−{entry.Deletions:N0}" : "";
    public string Icon => entry.Operation switch
    {
        "read" => "\uE8A5",
        "list" => "\uE8B7",
        "edit" or "create" => "\uE70F",
        "check" => "\uE756",
        _ => "\uE946"
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Chevron))]
    public partial ToolCapture? Capture { get; private set; }

    public string Chevron => Capture == null ? "\uE76C" : "\uE70D";

    public void Close()
    {
        pending?.Cancel();
        pending = null;
        Capture = null;
    }

    private ToolCapture CreateCapture(CodeRunDetail detail)
    {
        // jsdiff's unified patch starts with a separator before the ---/+++ headers.
        // Leave all hunk contents untouched, including separator text inside the file.
        var patch = detail.Patch;
        if (patch?.StartsWith("===================================================================\n--- ", StringComparison.Ordinal) == true ||
            patch?.StartsWith("===================================================================\r\n--- ", StringComparison.Ordinal) == true)
            patch = patch[(patch.IndexOf('\n') + 1)..];
        var change = entry.Operation == "create" ? "A" : "M";
        CodeDiffFile[] files = [];
        if (!string.IsNullOrWhiteSpace(patch))
            files = CodeDiff.Parse(new("", patch, detail.Truncated, null,
                HasPath ? [new(entry.Path!, change)] : null));
        var notice = detail.Truncated ? "Only part of this capture is available." : "";
        if (!detail.Truncated && files.Length == 0 && string.IsNullOrEmpty(detail.Output))
            notice = "No output captured.";
        return new(files, detail.Output, notice, detail.Truncated ? null : patch);
    }

    public async Task ToggleAsync(Func<CodeRunEntry, CancellationToken, Task<CodeRunDetail>> fetch)
    {
        if (!CanExpand || Capture != null)
        {
            Close();
            return;
        }

        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        pending = request;
        Capture = new([], null, "Loading…");
        try
        {
            var detail = await fetch(entry, request.Token);
            if (pending != request) return;
            Capture = CreateCapture(detail);
        }
        catch (Exception error) when (error is HttpRequestException or GaiaApiException or OperationCanceledException
            or ObjectDisposedException or JsonException or InvalidDataException or ArgumentException)
        {
            if (pending == request)
                Capture = new([], null, "Details unavailable. Close and reopen this step to try again.");
        }
        finally
        {
            if (pending == request) pending = null;
        }
    }
}
