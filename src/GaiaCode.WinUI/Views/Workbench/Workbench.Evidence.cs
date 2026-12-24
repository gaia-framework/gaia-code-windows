using Gaia.Sdk.Code;
using GaiaCode.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private (string, long)? evidenceSession;

    private async void RenderEvidence(CodeSession? task)
    {
        (string, long)? key = task == null ? null : (task.Id, task.Version);
        if (key == evidenceSession)
            return;

        evidenceSession = key;
        DebugEvidence.Children.Clear();
        DebugEvidence.Visibility = Show(task?.DebugEvidence is { Length: > 0 });
        if (task?.DebugEvidence is not { Length: > 0 } captures)
            return;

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
                if (closed || evidenceSession != key)
                    return;

                var image = new Image { Source = source, MaxHeight = 350 };
                AutomationProperties.SetName(image, caption);
                card.Children.Add(image);
            }
            catch (Exception error) when (CaptureImage.IsInvalid(error))
            {
                card.Children.Add(Label("The browser capture could not be displayed."));
            }
        }
    }
}
