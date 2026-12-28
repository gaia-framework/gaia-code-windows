#if GAIA_SMOKE
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    // The disposable Example App fixture has no remote. Start a task at the synthetic checkout,
    // then advance develop with a conflicting insertion before "## Compose configuration".
    private async Task VerifyFixtureMergeAsync()
    {
        const string path = "docs/testing.md";
        const string incoming = "### Synthetic verification baseline";
        const string original = "Verifying acceptance URLs";
        Ensure(pairedEndpoint == "http://127.0.0.1:24794/api/v1");
        Ensure(detail is { TargetId: "example", CommitSha: null, Pushed: null, Destination: null });
        Ensure(opened?.Path == path && !dirty && detail?.Review?.Files?.Length == 1);
        var api = connection!.Sessions;

        async Task InspectDialogAsync(ContentDialog dialog, string name)
        {
            var pending = dialog.ShowAsync();
            try { await CaptureAsync(name, ElementTheme.Dark, dialog); }
            finally
            {
                dialog.Hide();
                await pending;
            }
        }

        async Task CheckAsync()
        {
            await ActAsync("rerun");
            for (var i = 0; i < 60 && detail!.InProgress; i++)
            {
                await Task.Delay(500);
                Accept(await api.GetAsync(detail.Id));
            }
            Ensure(detail!.ReadyToPublish);
        }

        var merge = await api.PreviewMergeAsync(access!, detail!, opened!);
        Ensure(merge.Conflicts == 1 && merge.Ours.Contains(original) && merge.Theirs.Contains(incoming));
        await InspectDialogAsync(MergeDialog(merge, _ => { }), "windows-merge");
        UseMergeDraft(merge, merge.Merged);
        Ensure(!Save.IsEnabled);
        Source.Text = merge.Ours.Replace("## Compose configuration", incoming + "\n\n## Compose configuration");
        MeasureEdit();
        Ensure(dirty);
        await SaveFileAsync();
        Ensure(opened!.Content.Contains(incoming) && opened.Content.Contains(original));
        await CheckAsync();

        var committed = await api.ActAsync(Guid.NewGuid(), detail!, "commit", "Synthetic Windows merge");
        Ensure(committed.CommitSha != null && committed.Pushed == null);
        Accept(committed);
        var first = await api.PreviewRebaseAsync(access!, committed);
        Ensure(first.Base != first.Target && !first.Ready && first.Conflicts.Length == 1);
        var model = new RebaseViewModel(first);
        await InspectDialogAsync(RebaseDialog(committed, model), "windows-conflict");
        model.Choose(first.Conflicts.Single().Id, "task");
        var resolved = await api.ResolveRebaseAsync(access!, committed, Guid.NewGuid(), first, model.Choices);
        model.Advance(resolved);
        Ensure(model.Preview.Ready);
        await InspectDialogAsync(RebaseDialog(committed, model), "windows-apply");
        var result = await api.ApplyRebaseAsync(access!, committed, Guid.NewGuid(), model.Preview, model.Choices);
        Ensure(result.CommitSha != null && result.CommitSha != committed.CommitSha && result.Pushed == null);
        ResetFiles();
        Accept(result);
        await CheckAsync();
        await ReadFileAsync(path);
        Ensure(opened!.Content.Contains(incoming) && opened.Content.Contains(original));
    }
}
#endif
