using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Code;
using GaiaCode.Services;

namespace GaiaCode.ViewModels;

public sealed record SectionEntry(string Name, string Caption, string Text);

public sealed partial class OfflineReviewViewModel : ObservableObject
{
    [ObservableProperty]
    public partial string Heading { get; private set; } = "";

    [ObservableProperty]
    public partial string Location { get; private set; } = "";

    [ObservableProperty]
    public partial SectionEntry[] Sections { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedText), nameof(SelectedCaption))]
    public partial SectionEntry? SelectedSection { get; set; }

    public string SelectedText => SelectedSection?.Text ?? "";
    public string SelectedCaption => SelectedSection?.Caption ?? "";

    public async Task OpenAsync(Stream stream)
    {
        var session = await SnapshotReader.ReadAsync(stream);
        var review = session.Review;
        var summary = SessionStatus.Message(session, new ReviewChecks(review).Heading);
        var entries = new List<SectionEntry>
        {
            new("Changes", (review?.Truncated is true ? "Partial diff · " : "") + (review?.Revision ?? "No revision"),
                DiffPresentation.FormatSnapshot(review)),
            new("Summary", SessionStatus.Label(session), summary.Length > 0 ? summary : "No summary included.")
        };

        foreach (var check in review?.Checks ?? [])
        {
            if (check is null) continue;
            var status = check.Status is "passed" or "failed" ? check.Status : "unknown";
            entries.Add(new($"Check · {check.Name} · {status}", check.Name, check.Output ?? "No output included."));
        }

        Heading = session.Title;
        Location = $"{session.Repository}  /  {session.Branch}  ·  {session.Host}  ·  Offline snapshot";
        Sections = entries.ToArray();
        SelectedSection = Sections[0];
    }

    [RelayCommand]
    private void Close()
    {
        SelectedSection = null;
        Sections = [];
        Heading = "";
        Location = "";
    }
}
