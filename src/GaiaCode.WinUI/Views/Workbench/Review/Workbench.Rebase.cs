using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Net;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private async void RebaseClick(object sender, RoutedEventArgs args)
    {
        RevisionFlyout.Hide();
        if (dirty || stale || requiresRefresh || sending || connection == null ||
            detail is not { } session || access?.CanRebase(session) is not true)
            return;

        await GuardedAsync(() => ReviewRebaseAsync(connection, access, session));
    }

    private async Task ReviewRebaseAsync(CodeConnection peer, CodeCapabilities capabilities, CodeSession session)
    {
        try
        {
            var first = await peer.Sessions.PreviewRebaseAsync(capabilities, session);
            if (first.Base == first.Target)
            {
                await ReadDialog("Already up to date", Label("The task already starts from the latest source tip.")).ShowAsync();
                return;
            }

            var model = new RebaseViewModel(first);
            await ResolveRebaseAsync(peer, capabilities, session, model);
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Conflict)
        {
            requiresRefresh = true;
            Warn("The rebase could not be confirmed. Refresh and review the branch and source before trying again.");
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.UnprocessableEntity)
        {
            Warn("This history or conflict needs a local Git checkout. No rebase was confirmed.");
        }
    }

    private async Task ResolveRebaseAsync(CodeConnection peer, CodeCapabilities capabilities, CodeSession session,
        RebaseViewModel model)
    {
        while (!closed && peer == connection && detail == session)
        {
            var dialog = RebaseDialog(session, model);
            var decision = await dialog.ShowAsync();
            if (decision != ContentDialogResult.Primary || closed || !model.Complete ||
                peer != connection || detail != session)
                return;

            if (peer.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                await ExpireAsync();
                return;
            }

            var choices = model.CollectChoices();
            if (model.Preview.Ready)
            {
                await ApplyRebaseAsync(peer, capabilities, session, model, choices);
                return;
            }

            var next = await peer.Sessions.ResolveRebaseAsync(
                capabilities, session, Guid.NewGuid(), model.Preview, choices);
            model.Advance(next);
        }
    }

    private async Task ApplyRebaseAsync(CodeConnection peer, CodeCapabilities capabilities, CodeSession session,
        RebaseViewModel model, CodeRebaseChoice[] choices)
    {
        var result = await peer.Sessions.ApplyRebaseAsync(
            capabilities, session, Guid.NewGuid(), model.Preview, choices);
        if (closed)
            return;

        await ReleaseShellAsync();
        ResetFiles();
        Accept(result);
        View.SelectedItem = View.Items[0];
        DisplayPanel();
    }

    private ContentDialog RebaseDialog(CodeSession session, RebaseViewModel model)
    {
        var preview = model.Preview;
        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(Label($"{session.Repository}  /  {session.Branch}\n{model.Summary}"));
        body.Children.Add(CodeBlock($"Task head   {preview.Head}\nOld base    {preview.Base}\nSource tip  {preview.Target}"));
        var dialog = ReadDialog(preview.Ready ? "Apply rebase?" : "Resolve rebase conflicts", body);
        dialog.DefaultButton = ContentDialogButton.Close;
        dialog.CloseButtonText = "Cancel";

        if (preview.Ready)
        {
            foreach (var choice in model.Choices)
                body.Children.Add(Label(model.Describe(choice)));

            body.Children.Add(Label("Applying rewrites this unpublished branch on the source tip. Any open shell will close. Review the result and rerun checks before publishing."));
            dialog.PrimaryButtonText = "Apply rebase";
            return dialog;
        }

        body.Children.Add(Label("Choose one version per conflict. A choice covers every listed path and can remove files. Check choices previews the next step without rewriting the branch."));
        dialog.PrimaryButtonText = "Check choices";
        dialog.IsPrimaryButtonEnabled = false;

        foreach (var conflict in preview.Conflicts)
        {
            body.Children.Add(Label($"{conflict.Kind} conflict\n{string.Join("\n", conflict.Paths)}"));
            var choice = new ComboBox
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                PlaceholderText = "Choose which version to keep",
                ItemsSource = new[] { "Task · Replayed commit", "Target · Upstream so far" }
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(choice,
                $"Keep a version for {string.Join(", ", conflict.Paths)}");

            choice.SelectionChanged += (_, _) =>
            {
                if (choice.SelectedIndex < 0)
                    return;

                model.Choose(conflict.Id, choice.SelectedIndex == 0 ? "task" : "target");
                dialog.IsPrimaryButtonEnabled = model.Complete;
            };
            body.Children.Add(choice);
        }

        return dialog;
    }
}
