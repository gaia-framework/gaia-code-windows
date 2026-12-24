using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;
using Windows.Storage.Pickers;

namespace GaiaCode;

public sealed partial class ReviewWindow : Window
{
    private const int MaxBytes = 2 * 1024 * 1024;

    private sealed record SectionEntry(string Name, string Caption, string Text);

    private bool choosing;

    public ReviewWindow() => InitializeComponent();

    private async void OpenReview(object sender, RoutedEventArgs args)
    {
        if (choosing) return;

        choosing = true;
        Problem.IsOpen = false;
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".json");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;

            await using var stream = await file.OpenStreamForReadAsync();
            await ReadReviewAsync(stream);
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidDataException
            or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Problem.Message = "Open a valid Code session JSON snapshot up to 2 MiB.";
            Problem.IsOpen = true;
        }
        finally
        {
            choosing = false;
        }
    }

    private async Task ReadReviewAsync(Stream stream)
    {
        if (stream.Length > MaxBytes)
            throw new InvalidDataException();

        var bytes = new byte[(int)stream.Length];
        await stream.ReadExactlyAsync(bytes);
        var session = JsonSerializer.Deserialize<CodeSession>(bytes, GaiaJson.Options);
        if (session is not { Version: > 0 } || string.IsNullOrWhiteSpace(session.Repository)
            || string.IsNullOrWhiteSpace(session.Title) || session.Review?.Checks?.Length > 200)
            throw new InvalidDataException();

        ShowReview(session);
    }

    private void ShowReview(CodeSession session)
    {
        var review = session.Review;
        var entries = new List<SectionEntry>
        {
            new("Changes", (review?.Truncated == true ? "Partial diff · " : "") + (review?.Revision ?? "No revision"),
                CodeDiff.Format(review, "No changes included in this snapshot.")),
            new("Summary", session.State, session.Message ?? "No summary included.")
        };

        foreach (var check in review?.Checks ?? [])
        {
            if (check is null) continue;
            var status = check.Status is "passed" or "failed" ? check.Status : "unknown";
            entries.Add(new($"Check · {check.Name} · {status}", check.Name, check.Output ?? "No output included."));
        }

        Heading.Text = session.Title;
        Location.Text = $"{session.Repository}  /  {session.Branch}  ·  {session.Host}  ·  Offline snapshot";
        Section.DisplayMemberPath = nameof(SectionEntry.Name);
        Section.ItemsSource = entries;
        Section.SelectedIndex = 0;
        Welcome.Visibility = Visibility.Collapsed;
        Workspace.Visibility = Visibility.Visible;
    }

    private void OnSectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (Section.SelectedItem is not SectionEntry entry) return;
        Description.Text = entry.Caption;
        ContentText.Text = entry.Text;
        Viewer.ChangeView(0, 0, null, true);
    }

    private void CloseReview(object sender, RoutedEventArgs args)
    {
        Section.ItemsSource = null;
        Heading.Text = Location.Text = Description.Text = ContentText.Text = string.Empty;
        Workspace.Visibility = Visibility.Collapsed;
        Welcome.Visibility = Visibility.Visible;
    }
}
