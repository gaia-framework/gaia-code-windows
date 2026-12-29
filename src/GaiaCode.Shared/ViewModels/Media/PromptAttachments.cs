using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Code;
using GaiaCode.Models;

namespace GaiaCode.ViewModels;

public sealed partial class PromptAttachments : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItems))]
    public partial PromptAttachment[] Items { get; private set; } = [];

    public bool HasItems => Items.Length > 0;

    public string? Unsupported(CodeCapabilities? capabilities, string? model)
        => Unsupported(capabilities?.MediaFor(model) ?? []);

    public string? Unsupported(string[] allowed)
    {
        if (!HasItems) return null;

        var unsupported = Items.Select(item => item.File.Kind)
            .Where(kind => !allowed.Contains(kind, StringComparer.Ordinal)).ToArray();
        return unsupported.Length switch
        {
            0 => null,
            1 => $"Switch models or remove the unsupported {unsupported[0]} file.",
            _ => $"Switch models or remove the {unsupported.Length} marked files."
        };
    }

    public void Add(IReadOnlyList<PromptAttachment> selected)
    {
        if (selected.Count == 0) return;
        if (selected.Count > CodeAttachment.CountLimit - Items.Length)
            throw new InvalidDataException($"Attach up to {CodeAttachment.CountLimit} files per message.");

        foreach (var file in selected.Select(item => item.File))
        {
            if (file.Kind == null)
                throw new InvalidDataException(PromptAttachment.SupportedFormats);
            if (file.Size > file.ByteLimit)
                throw new InvalidDataException($"Choose a smaller {file.Kind} file, up to {file.ByteLimit / 1024 / 1024} MB.");
            if (!file.Valid)
                throw new InvalidDataException("Choose nonempty files with names up to 180 characters.");
        }

        var next = Items.Concat(selected).ToArray();
        if (next.Sum(item => (long)item.File.Size) > CodeAttachment.TotalByteLimit)
            throw new InvalidDataException("Keep the combined attachments under 128 MB.");
        if (next.DistinctBy(item => item.File.Id).Count() != next.Length)
            throw new InvalidDataException("This attachment is already in the draft.");

        Items = next;
    }

    public void Remove(Guid id) => Items = Items.Where(item => item.File.Id != id).ToArray();

    public void Clear() => Items = [];

    public async Task UploadAsync(CodeSessionsClient client, IProgress<int> progress, CancellationToken cancellationToken)
    {
        int total = Items.Sum(item => item.File.Size);
        int sent = 0;
        foreach (var item in Items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var stream = await item.OpenRead(cancellationToken).ConfigureAwait(false);
            await client.UploadAttachmentAsync(item.File, stream, new FileProgress(progress, sent, total), cancellationToken)
                .ConfigureAwait(false);
            sent += item.File.Size;
        }
    }

    private sealed class FileProgress(IProgress<int> progress, int before, int total) : IProgress<int>
    {
        public void Report(int value) => progress.Report((int)(100L * (before + value) / total));
    }
}
