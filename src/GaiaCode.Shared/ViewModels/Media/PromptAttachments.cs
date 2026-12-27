using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

/// <summary>Owns a local source until its turn is accepted. Uploads start only on Send or Queue.</summary>
public sealed record PromptAttachment(CodeAttachment File, Func<CancellationToken, Task<Stream>> OpenRead);

public sealed partial class PromptAttachments : ObservableObject
{
    public const string SupportedFormats =
        "Choose a JPEG, PNG or WebP image, MP3, WAV, M4A, Ogg or WebM audio file, or MP4 video.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItems))]
    public partial PromptAttachment[] Items { get; private set; } = [];

    public bool HasItems => Items.Length > 0;

    public string? Unsupported(CodeCapabilities? capabilities, string? model)
        => Unsupported(capabilities?.MediaFor(model) ?? []);

    public string? Unsupported(string[] allowed)
    {
        if (!HasItems) return null;

        var incompatible = Items.FirstOrDefault(item => !allowed.Contains(item.File.Kind, StringComparer.Ordinal));
        return incompatible == null ? null :
            $"Choose a model that accepts {incompatible.File.Kind} files or remove {incompatible.File.Name}.";
    }

    public void Add(IReadOnlyList<PromptAttachment> selected)
    {
        if (selected.Count == 0) return;
        if (selected.Count > CodeAttachment.CountLimit - Items.Length)
            throw new InvalidDataException($"Attach up to {CodeAttachment.CountLimit} files per message.");

        foreach (var item in selected)
        {
            if (item.File.Kind == null)
                throw new InvalidDataException(SupportedFormats);
            if (item.File.Size > item.File.ByteLimit)
                throw new InvalidDataException($"Choose a smaller {item.File.Kind} file, up to {item.File.ByteLimit / 1024 / 1024} MB.");
            if (!item.File.Valid)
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
