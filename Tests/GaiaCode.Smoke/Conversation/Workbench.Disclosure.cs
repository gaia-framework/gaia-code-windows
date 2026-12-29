#if GAIA_SMOKE
using System.Diagnostics;
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private async Task VerifyReasoningLifetimeAsync(CodeSession task)
    {
        var now = DateTimeOffset.UtcNow.AddMinutes(-6);
        var entries = Enumerable.Range(0, 144).Select(index =>
            index % 6 == 2
                ? new CodeRunEntry("reasoning", $"The layout must still fit the narrower viewport at step {index}.", now.AddSeconds(index))
                : new CodeRunEntry("progress", $"Checking calendar layout at {320 + index * 4} pixels.", now.AddSeconds(index))).ToArray();
        var run = new CodeRunActivity("long-run", now, "completed", entries, now.AddSeconds(entries.Length));
        var turn = new CodeTurn("Check the calendar at different window sizes.", "The calendar fits.") { Activity = run };
        var current = task with { Version = task.Version + 1, History = [turn] };
        paneOpen = false;
        Accept(current);
        await Task.Delay(250);

        var overview = (Button)CurrentRun.FindName("ReasoningButton");
        var updates = (ItemsControl)CurrentRun.FindName("Updates");
        var toggle = (Button)CurrentRun.FindName("ActivityButton");
        var chevron = (FontIcon)CurrentRun.FindName("ReasoningChevron");
        var path = Path.Combine(AppContext.BaseDirectory, "activity-memory.csv");
        await File.WriteAllTextAsync(path, "cycle,privateBytes,managedBytes,handles,retainedRows\n");

        for (int round = 1; round <= 16; round++)
        {
            Ensure(overview.IsTabStop && chevron.Glyph == "\uE76C" && updates.Items.Count == 0);
            Ensure(AutomationProperties.GetItemStatus(overview) == "Collapsed");
            InvokeButton(overview);
            await Task.Delay(70);
            Ensure(chevron.Glyph == "\uE70D" && updates.Items.Count == entries.Length);
            Ensure(AutomationProperties.GetItemStatus(overview) == "Expanded");
            var previous = CurrentRun.DataContext;
            Accept(current with { History = [turn with { Activity = run with { Entries = [.. entries] } }] });
            Ensure(ReferenceEquals(previous, CurrentRun.DataContext));
            if (round == 1)
            {
                Conversation.ChangeView(null, 0, null, true);
                await CaptureAsync("activity-long", ElementTheme.Light);
                Ensure(Conversation.ScrollableWidth == 0);
            }

            InvokeButton(toggle);
            await Task.Delay(70);
            Ensure(updates.Items.Count == 0 && updates.ItemsSource == null);
            if (round % 4 == 0)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                await Task.Delay(120);
                using var process = Process.GetCurrentProcess();
                await File.AppendAllTextAsync(path, $"{round},{process.PrivateMemorySize64},{GC.GetTotalMemory(false)}," +
                    $"{process.HandleCount},{updates.Items.Count}\n");
            }
        }
    }
}
#endif
