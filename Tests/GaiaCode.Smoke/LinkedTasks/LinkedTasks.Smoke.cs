using Gaia.Sdk.Code;
using GaiaCode.Controls;
using GaiaCode.Services;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string LinkedModel = "Reasoning";

    private async Task VerifyLinkedReadAsync(string current)
    {
        Ensure(LinkedButton.Visibility == Visibility.Visible && connection != null && access != null);
        var model = new LinkedTasksViewModel(new LinkedTasksClient(connection!.Sessions), access!,
            await connection.ProjectsAsync(), sessions);
        var other = model.Candidates(null, current).First(item =>
            sessions.Any(session => session.Id == item.Id && session.State == "review"));
        model.Select(null, current, other.Id);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await model.LoadAsync(timeout.Token);
        Ensure(model.Side(0).Session?.Id == current && model.Side(1).Session?.Id == other.Id);
        Ensure(!model.NeedsRefresh && !model.HasPending && !model.Expired);
        Ensure(new LinkedTaskCard(model, 0).ShowReview && new LinkedTaskCard(model, 1).ShowReview);
    }

    private sealed class LinkedFixture : ILinkedTasksClient
    {
        public List<LinkedOperation> Sent { get; } = [];
        public CodeProjects Organization { get; private set; } = new([new("pair", "Workspace status", false)],
            [new("api", false, "pair"), new("ui", false, "pair")], 1);

        public Task<CodeProjects> ProjectsAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(Organization);
        }

        public Task<CodeProjects> LinkAsync(long version, string first, string second, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Ensure(version == Organization.Version && first == "api" && second == "ui");
            Organization = Organization with
            {
                Version = version + 1,
                LinkedChecks = Rows.Select(row => new CodeLinkedCheck(row.Id, row.Version, row.Review!.Revision, Guid.NewGuid())).ToArray()
            };
            return Task.FromResult(Organization);
        }

        public Task<CodeProjects> UnlinkAsync(long version, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Ensure(version == Organization.Version);
            Organization = Organization with { Version = version + 1, LinkedChecks = null };
            return Task.FromResult(Organization);
        }
        public CodeSession[] Rows { get; } =
        [
            new("api", "Return the workspace status with each task", "Workspace API", "feature/status", "Local Agent",
                LinkedModel, "review", 4, DateTimeOffset.UnixEpoch, "Added an optional status field. Existing clients can ignore it.",
                new("2ea983a43ce8", "", false, [new("Contract tests", "passed", "24 passed")],
                    [new("src/session.ts", "M"), new("tests/status.ts", "A")]), TargetId: "local",
                History: [new("Update the API", "The status field is optional. Handle missing values.")]),
            new("ui", "Show the latest check in the task list", "Windows client", "feature/checks", "Managed",
                "General", "review", 2, DateTimeOffset.UnixEpoch, "The list now shows the last check. One accessibility test needs attention.",
                new("cd5a384b7c00", "", false, [new("Keyboard navigation", "failed", "Missing automation name.")],
                    [new("Views/Tasks.xaml", "M")]), TargetId: "managed",
                History: [new("Update the task list", "A fallback is needed for tasks without a status.")])
        ];

        public Task<CodeSession> ReadAsync(string id, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(Rows.Single(session => session.Id == id));
        }

        public Task<bool> IsCurrentAsync(CodeSession session, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(Rows.Any(row => row.Id == session.Id && row.Version == session.Version));
        }

        public Task<CodeSession> SendAsync(LinkedOperation operation, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Sent.Add(operation);
            if (operation.Instructions == null && operation.Destination.Id == "ui" && Sent.Count == 3)
                throw new HttpRequestException("Simulated lost reply.");
            var index = Array.FindIndex(Rows, row => row.Id == operation.Destination.Id);
            Rows[index] = operation.Destination with { Version = operation.Destination.Version + 1 };
            return Task.FromResult(Rows[index]);
        }
    }

    private static IEnumerable<Button> LinkedButtons(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Button button && button.IsEnabled && button.Visibility == Visibility.Visible)
                yield return button;
            foreach (var item in LinkedButtons(child)) yield return item;
        }
    }

    internal async Task VerifyLinkedAsync()
    {
        var fixture = new LinkedFixture();
        var capabilities = new CodeCapabilities(true, 1, true, true,
            [new("local", "API", "main", "Local", Local: true), new("managed", "Client", "main", "Managed")],
            ["rerun"], Projects: true, Models: [LinkedModel, "General"], TurnModels: true, WorktreeStatus: true)
        { LinkedChecks = true, ReasoningEfforts = new() { [LinkedModel] = ["low", "high"] } };
        var model = new LinkedTasksViewModel(fixture, capabilities, fixture.Organization, fixture.Rows);
        var view = new LinkedTasksView(model, "api");
        Grid.SetRowSpan(view, 3);
        Frame.Children.Add(view);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1180, 900));
        AppWindow.Show(false);
        await Task.Delay(450);
        ComboBox Picker(string name) => (ComboBox)view.FindName(name);
        async Task Click(string label, int index = 0)
        {
            var button = LinkedButtons(view).Where(item => item.Content as string == label).ElementAt(index);
            var peer = new ButtonAutomationPeer(button);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(240);
        }

        Ensure(Picker("Two").Items.Count == 1);
        Picker("Project").SelectedIndex = 1;
        Picker("One").SelectedIndex = 0;
        Picker("Two").SelectedIndex = 0;
        await Task.Delay(350);
        Ensure(model.CanCheck(0) && model.CanCheck(1));
        await CaptureAsync("linked-compare", ElementTheme.Light, view);
        await Click("Prepare handoff here", 1);
        var prompt = (TextBox)view.FindName("Instructions");
        Ensure(prompt.Text == "" && fixture.Sent.Count == 0);
        await Click("Insert other task’s summary");
        Ensure(prompt.Text == model.PeerSummary(1));
        prompt.Text += " Keep the existing keyboard shortcut.";
        var generation = (ModelMenu)view.FindName("Generation");
        Ensure(generation.EffortList.Visibility == Visibility.Collapsed);
        var trigger = (Button)generation.FindName("Picker");
        InvokeButton(trigger);
        await Task.Delay(300);
        var search = generation.Filter;
        Ensure(search.IsLoaded);
        search.Text = "REASON";
        await Task.Delay(200);
        Ensure(generation.ModelList.Items.Count == 1);
        await RenderProofAsync("linked-search", (FrameworkElement)((Flyout)trigger.Flyout).Content, true);
        generation.ModelList.SelectedIndex = 0;
        trigger.Flyout.Hide();
        await Task.Delay(150);
        Ensure(generation.EffortList.Visibility == Visibility.Visible && generation.EffortList.Items.Count == 3);
        generation.EffortList.SelectedIndex = 2;
        await CaptureAsync("linked-handoff", ElementTheme.Dark, view);
        await Click("Send handoff");
        Ensure(fixture.Sent is [{ Destination.Id: "ui", Model: LinkedModel, Reasoning.Level: "high", Instructions: not null }]);
        await Click("Rerun both checks");
        Ensure(fixture.Sent.Count == 3 && model.Side(1).Retry != null && model.Side(0).Retry == null);
        await CaptureAsync("linked-recovery", ElementTheme.Dark, view);
        await Click("Retry request");
        Ensure(fixture.Sent.Count == 4 && fixture.Sent[2] == fixture.Sent[3] && !model.HasPending);
        var saved = await fixture.LinkAsync(fixture.Organization.Version, "api", "ui", default);
        fixture.Rows[0] = fixture.Rows[0] with { Version = fixture.Rows[0].Version + 1 };
        await Click("Done");
        Ensure(view.Completion.IsCompleted);
        Frame.Children.Remove(view);
        model = new LinkedTasksViewModel(fixture, capabilities, saved, fixture.Rows);
        view = new LinkedTasksView(model, null);
        Grid.SetRowSpan(view, 3);
        Frame.Children.Add(view);
        await Task.Delay(300);
        await Click("Open last check pair");
        Ensure(model.PendingCount == 1 && fixture.Sent.Count == 4);
        await CaptureAsync("linked-resume", ElementTheme.Light, view);
        await Click("Resume pending checks (1)");
        Ensure(fixture.Sent.Count == 5 && fixture.Sent[4].RequestId == saved.LinkedChecks![1].RequestId);
        await Click("Forget pair");
        Ensure(fixture.Sent.Count == 5 && model.SavedPair == null && fixture.Organization.LinkedChecks == null);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 560, 900));
        await CaptureAsync("linked-narrow", ElementTheme.Light, view);
        Ensure(Grid.GetRow((Border)view.FindName("Second")) == 1);
        await Click("Done");
        Ensure(view.Completion.IsCompleted);
    }
}
