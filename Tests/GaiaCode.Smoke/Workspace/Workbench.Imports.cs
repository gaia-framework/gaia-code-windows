using System.Text.Json;
using Gaia.Sdk.Code;
using GaiaCode.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private sealed partial class ToolsFixture
    {
        public bool WithImports { get; init; }
        public bool GitHubOffline { get; set; }
        public List<string> ImportActions { get; } = [];
        private CodeManagedRepository? imported;

        private object ManagedReply(string method, string route, JsonElement body)
        {
            const string path = "/api/v1/code/github/repositories";
            const string repository = "team/calendar";
            const string targetId = "managed-calendar";
            if (route == "/api/v1/code/sessions") return new CodeSessionList([]);
            if (route == "/api/v1/code/capabilities")
                return CapabilitiesReply() with
                {
                    ManagedRepositories = true, RepositoryOptional = true,
                    Targets = imported == null ? [] : [new(targetId, "Calendar", "main", "Managed Docker")]
                };

            if (method == "GET")
            {
                CodeGitHubRepository[] available =
                [
                    new(repository, "321", "main", true), new("team/agenda", "432", "develop", false),
                    new("team/notifications", "543", "main", true)
                ];
                if (route.Contains("q=cal", StringComparison.Ordinal)) available = [available[0]];
                return new CodeRepositoryCatalog(!GitHubOffline, imported == null ? [] : [imported],
                    GitHubOffline ? [] : available, 1, false, 8);
            }

            Ensure(method == "POST" && route == path);
            var action = body.GetProperty("action").GetString()!;
            if (action == "import")
                Ensure(body.GetProperty("repository").GetString() == repository && body.GetProperty("repositoryId").GetString() == "321");
            else
                Ensure(body.GetProperty("targetId").GetString() == targetId &&
                    body.GetProperty("revision").GetString() == imported?.Revision);
            Ensure(!GitHubOffline || action == "remove");
            ImportActions.Add(action);
            imported = action == "remove" ? null : new(repository, "321", "main", true, targetId,
                action == "import" ? "58ab567491456914f3194b147ffdb52c120ffebb" : "23ea567491456914f3194b147ffdb52c120ffebb", DateTimeOffset.UtcNow);
            return new { ok = true };
        }
    }

    internal async Task VerifyManagedRepositoriesAsync()
    {
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1360, 879));
        AppWindow.Show(false);
        await AwaitVoiceAsync(() => Frame.IsLoaded, "Load repositories");
        using var fixture = new ToolsFixture { WithImports = true, WithChat = true };
        await GuardedAsync(() => ConnectAsync(fixture.Start(), FixtureToken));
        await Task.Delay(450);
        Ensure(ImportGitHub.Visibility == Visibility.Visible && UseRepository.Visibility == Visibility.Collapsed);
        InvokeButton(ImportGitHub);
        var run = Task.Delay(TimeSpan.FromSeconds(50));
        var dialog = await WaitForWorkflowDialogAsync(run);

        async Task<RepositoryCatalogPanel> CatalogAsync(string name)
        {
            var panel = (RepositoryCatalogPanel)dialog.Content;
            await AwaitVoiceAsync(() => ((StackPanel)panel.FindName("Rows")).Children.Count > 0, "Load import choices");
            await Task.Delay(200);
            if (SmokeCapture) await RenderProofAsync(name, dialog, true);
            return panel;
        }

        async Task ChangeAsync(string action, bool cancel = false)
        {
            var button = LinkedButtons(dialog).First(item => item.Content?.ToString() == action);
            InvokeButton(button);
            var confirm = await WaitForWorkflowDialogAsync(run, dialog);
            Ensure(confirm.DefaultButton == ContentDialogButton.Close && confirm.PrimaryButtonText == action);
            if (SmokeCapture && !cancel) await RenderProofAsync("confirm-" + action, confirm, true);
            if (cancel) confirm.Hide();
            else InvokeButton(LinkedButtons(confirm).Single(item => item.Name == WorkflowPrimary));
            dialog = await WaitForWorkflowDialogAsync(run, confirm);
        }

        var browser = await CatalogAsync("available");
        Ensure(((StackPanel)browser.FindName("Rows")).Children.Count == 3 && ((HyperlinkButton)browser.FindName("GitHub")).NavigateUri?.AbsolutePath == "/integrations/github");
        ((TextBox)browser.FindName("Search")).Text = "cal";
        await AwaitVoiceAsync(() => ((StackPanel)browser.FindName("Rows")).Children.Count == 1, "Filtered GitHub list");
        await ChangeAsync("Import");
        await CatalogAsync("imported");
        Ensure(access?.Targets?.Length == 1 && Target.SelectedItem == null && !useRepository);
        await ChangeAsync("Refresh");
        var updated = await CatalogAsync("refreshed");
        fixture.GitHubOffline = true;
        InvokeButton(((Button)updated.FindName("Reload")));
        await AwaitVoiceAsync(() => ((TextBlock)updated.FindName("Status")).Text.Contains("disconnected", StringComparison.Ordinal), "GitHub disconnected");
        Ensure(!LinkedButtons(updated).Any(button => button.Content?.ToString() == "Refresh"));
        await ChangeAsync("Remove", true);
        Ensure(fixture.ImportActions.SequenceEqual(["import", "refresh"]));
        await CatalogAsync("disconnected");
        await ChangeAsync("Remove");
        Ensure(fixture.ImportActions.SequenceEqual(["import", "refresh", "remove"]));
        dialog.Hide();
        await AwaitVoiceAsync(() => !busy, "Close imports");
        Ensure(access?.Targets?.Length == 0 && !useRepository && UseRepository.Visibility == Visibility.Collapsed);
        await VerifyImportsInSettingsAsync(run);
        timer.Stop();
        connection?.Dispose();
        connection = null;
    }

    private async Task VerifyImportsInSettingsAsync(Task run)
    {
        Frame.RequestedTheme = ElementTheme.Light;
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 550, 680));
        await Task.Delay(300);
        InvokeButton(SettingsButton);
        var settings = await WaitForWorkflowDialogAsync(run);
        Ensure(settings.SecondaryButtonText == "Repositories…");
        if (SmokeCapture) await RenderProofAsync("import-settings", settings, true);
        InvokeButton(LinkedButtons(settings).Single(button => button.Name == "SecondaryButton"));
        var imports = await WaitForWorkflowDialogAsync(run, settings);
        Ensure(imports.Content is RepositoryCatalogPanel);
        if (SmokeCapture) await RenderProofAsync("import-offline", imports, true);
        imports.Hide();
        var restored = await WaitForWorkflowDialogAsync(run, imports);
        Ensure(restored == settings);
        restored.Hide();
        await AwaitVoiceAsync(() => settingsDialog == null, "Close settings");
    }
}
