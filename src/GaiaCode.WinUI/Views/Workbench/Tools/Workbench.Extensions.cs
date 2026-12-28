using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using GaiaCode.Controls;
using System.Net;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private ContentDialog ExtensionChooser(CodeExtension[] options, Action<CodeExtension> select)
    {
        var body = new StackPanel { Spacing = 12 };
        var picker = new ComboBox
        {
            Header = "Approved extension",
            PlaceholderText = "Choose an extension",
            ItemsSource = options,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            DisplayMemberPath = nameof(CodeExtension.Name)
        };
        var details = CodeBlock("");
        body.Children.Add(picker);
        body.Children.Add(Label("Runs once in an isolated snapshot without network access. Review the image and command before running."));
        body.Children.Add(details);
        var dialog = ReadDialog("Workspace extensions", body);
        dialog.PrimaryButtonText = "Run extension";
        dialog.CloseButtonText = "Cancel";
        dialog.IsPrimaryButtonEnabled = false;
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is not CodeExtension selected) return;
            select(selected);
            details.Text = $"Image\n{selected.Image}\n\nCommand\n{selected.Command}";
            dialog.IsPrimaryButtonEnabled = true;
        };
        return dialog;
    }

    private async void ChooseExtension(object sender, RoutedEventArgs args) => await GuardedAsync(async () =>
    {
        if (dirty || requiresRefresh || sending || connection == null || detail?.Review == null || access == null)
            return;

        var options = access.AvailableExtensions(detail);
        if (options.Length == 0)
            return;

        CodeExtension? choice = null;
        var dialog = ExtensionChooser(options, item => choice = item);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || choice == null || closed)
            return;

        var revision = detail.Review.Revision;
        CodeCommandResult result;
        try
        {
            result = await connection.Sessions.RunExtensionAsync(access, detail, Guid.NewGuid(), choice);
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Forbidden)
        {
            requiresRefresh = true;
            Warn("Extension access changed. Refresh the workspace before running another command.");
            return;
        }

        if (closed)
            return;

        if (result.Session.Version != detail.Version)
        {
            ResetFiles();
            Accept(result.Session);
        }

        var report = await ExtensionReportAsync(result, revision);
        if (!closed)
            await ReadDialog(choice.Name, report).ShowAsync();
    });

    private static async Task<StackPanel> ExtensionReportAsync(CodeCommandResult result, string revision)
    {
        var report = new StackPanel { Spacing = 12 };
        report.Children.Add(Label($"Snapshot {revision[..Math.Min(10, revision.Length)]}   ·   Exit {result.ExitCode}   ·   Untrusted output"));
        if (BrowserEvidence.Parse(result.Output) is not { } capture)
        {
            report.Children.Add(CodeBlock(result.Output));
            return report;
        }
        report.Children.Add(new TextBlock
        {
            Text = $"{capture.Title} · {capture.Viewport}",
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"]
        });
        report.Children.Add(Label($"{capture.Width}px viewport   ·   {capture.Content}px content\nImages missing alt text · {capture.MissingAlt}"));
        if (capture.Content > capture.Width)
            report.Children.Add(Label($"Content exceeds the viewport by {capture.Content - capture.Width}px."));
        if (capture.Jpeg == null) return report;
        try
        {
            var source = await CaptureImage.DecodeAsync(capture.Jpeg);
            var image = new Image { Source = source, MaxHeight = 350 };
            AutomationProperties.SetName(image, $"Isolated {capture.Viewport} capture · {capture.Title}");
            report.Children.Add(image);
        }
        catch (Exception error) when (CaptureImage.IsInvalid(error))
        {
            report.Children.Add(Label("The capture was unavailable. The reported metrics are shown above."));
        }
        return report;
    }
}
