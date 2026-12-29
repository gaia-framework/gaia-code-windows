using Gaia.Sdk.Code;
using GaiaCode.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private (string, long)? evidenceSession;
    private long evidenceGeneration;

    private async Task RenderEvidenceAsync(CodeSession? task)
    {
        (string, long)? key = task == null ? null : (task.Id, task.Version);
        if (key == evidenceSession)
            return;

        evidenceSession = key;
        var generation = ++evidenceGeneration;
        DebugEvidence.Children.Clear();
        DebugEvidence.Visibility = Show(task?.DebugEvidence is { Length: > 0 });
        if (task?.DebugEvidence is not { Length: > 0 } captures)
            return;

        await DisplayCapturesAsync(captures, generation);
    }

    private async Task DisplayCapturesAsync(CodeDebugEvidence[] captures, long generation)
    {
        foreach (var item in captures.Take(8))
        {
            if (item == null || string.IsNullOrEmpty(item.Revision))
                continue;

            var caption = $"{item.Label}  ·  Revision {item.Revision[..Math.Min(item.Revision.Length, 10)]}";
            var card = new StackPanel { Spacing = 6 };
            card.Children.Add(Label(caption));
            DebugEvidence.Children.Add(card);

            try
            {
                var source = await CaptureImage.DecodeAsync(item.Jpeg);
                if (closed || generation != evidenceGeneration)
                    return;

                var image = new Image { Source = source, MaxHeight = 350 };
                AutomationProperties.SetName(image, caption);
                card.Children.Add(image);
            }
            catch (Exception error) when (CaptureImage.IsInvalid(error))
            {
                if (closed || generation != evidenceGeneration)
                    return;

                card.Children.Add(Label("The browser capture could not be displayed."));
            }
        }
    }
}
