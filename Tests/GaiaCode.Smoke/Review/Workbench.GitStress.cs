#if GAIA_SMOKE
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    // Disposable managed fixture only. The original branch and task each renamed the same
    // source to different paths. A text edit also conflicts with a binary replacement upstream.
    private async Task VerifyBranchReplayAsync()
    {
        Ensure(pairedEndpoint == "http://127.0.0.1:24794/api/v1");
        Ensure(detail is
        {
            TargetId: "gitqa", Repository: "Git stress", CommitSha: null, Pushed: null, Destination: null
        });
        Ensure(detail!.Branch == "gaia/" + detail.Id && CanUseTerminal);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1190, 820));
        AppWindow.Show(false);
        var api = connection!.Sessions;

        async Task CheckAsync()
        {
            await ActAsync("rerun");
            for (var i = 0; i < 80 && detail!.InProgress; i++)
            {
                await Task.Delay(500);
                Accept(await api.GetAsync(detail.Id));
            }
            Ensure(detail!.ReadyToPublish);
        }

        async Task InspectAsync(ContentDialog dialog, string name, ElementTheme theme)
        {
            var pending = dialog.ShowAsync();
            try { await CaptureAsync(name, theme, dialog); }
            finally
            {
                dialog.Hide();
                await pending;
            }
        }

        await CheckAsync();
        Ensure(detail!.Review?.Files?.Any(f => f.Path == "docs/task.txt") == true);
        Ensure(detail.Review?.Files?.Any(f => f.Path == "asset.bin") == true);
        Accept(await api.ActAsync(Guid.NewGuid(), detail, "commit", "First synthetic conflict"));
        Ensure(detail.CommitSha != null);
        var first = detail.CommitSha;
        await ReadFileAsync("info.md");
        Ensure(opened?.Content.Trim() == "initial");
        Source.Text = "Retain the second change.\n";
        MeasureEdit();
        Ensure(dirty);
        await SaveFileAsync();
        Ensure(!dirty);
        await CheckAsync();
        Accept(await api.ActAsync(Guid.NewGuid(), detail!, "commit", "Second synthetic change"));
        var current = detail!;
        Ensure(access?.CanRebase(current) == true && current.CommitSha != first);
        var preview = await api.PreviewRebaseAsync(access!, current);
        Ensure(preview.Commits == 2 && preview.Base != preview.Target && !preview.Ready);
        Ensure(preview.Conflicts.Select(c => c.Kind).Order().SequenceEqual(new[] { "binary", "rename" }));
        var model = new RebaseViewModel(preview);
        await InspectAsync(RebaseDialog(current, model), "replay-choices", ElementTheme.Dark);
        foreach (var conflict in preview.Conflicts)
            model.Choose(conflict.Id, conflict.Kind == "rename" ? "task" : "target");

        model.Advance(await api.ResolveRebaseAsync(access!, current, Guid.NewGuid(), preview, model.Choices));
        Ensure(model.Preview.Ready);
        await InspectAsync(RebaseDialog(current, model), "replay-review", ElementTheme.Light);
        var result = await api.ApplyRebaseAsync(access!, current, Guid.NewGuid(), model.Preview, model.Choices);
        Ensure(result.CommitSha != null && result.CommitSha != current.CommitSha && result.Pushed == null);
        ResetFiles();
        Accept(result);
        await CheckAsync();
        await ReadFileAsync("info.md");
        Ensure(opened?.Content.Trim() == "Retain the second change.");
        await ReadFileAsync("docs/task.txt");
        Ensure(opened?.Content.StartsWith("First", StringComparison.Ordinal) == true);
    }
}
#endif
