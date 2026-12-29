#if GAIA_SMOKE
using Gaia.Sdk.Code;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private sealed partial class ToolsFixture
    {
        public bool WithApprovals { get; init; }
        public bool Conflict { get; set; }
        public List<string> Decisions { get; } = [];

        public CodeSession AskPermission(string id)
        {
            var request = new CodeToolApproval(id, "Read the layout and run the calendar checks?", DateTimeOffset.UtcNow,
            [
                new("Read file", "Review the calendar component.", "src/main.js"),
                new("Run checks", "Verify the narrow layout.", "npm test -- layout.test.js")
            ]);
            return Update = CurrentSession with
            {
                Version = CurrentSession.Version + 1,
                State = "running",
                Attempt = "approval-attempt",
                Approval = request,
                Review = null,
                Message = null
            };
        }

        private CodeSession ApprovalReply(JsonElement body)
        {
            Ensure(body.GetProperty("approvalId").GetString() == CurrentSession.Approval!.Id);
            Decisions.Add(body.GetProperty("decision").GetString()!);
            if (Conflict) return AskPermission("replacement");
            return Update = CurrentSession with { Approval = null, Version = CurrentSession.Version + 1 };
        }
    }

    private async Task VerifyApprovalAsync()
    {
        using var fixture = new ToolsFixture { WithApprovals = true };
        var endpoint = fixture.Start();
        await GuardedAsync(() => ConnectAsync(endpoint, "fixture"));
        timer.Stop();
        try
        {
            Accept(fixture.AskPermission("first"));
            UpdateControls();
            Ensure(ApprovalCard.Visibility == Visibility.Visible && QuestionCard.Visibility == Visibility.Collapsed);
            Ensure(Permissions.Visibility == Visibility.Collapsed && !ApprovalReview.IsExpanded);
            DecideApproval(ApproveTools, null!);
            Ensure(fixture.Decisions.Count == 0);
            ApprovalReview.IsExpanded = true;
            await CaptureAsync("approval-tools", ElementTheme.Dark);
            Ensure(ProposedTools.Items.Count == 2);
            fixture.Conflict = true;
            await Decide(ApproveTools, 1);
            Ensure(detail?.Approval?.Id == "replacement" && !ApprovalReview.IsExpanded);
            ApprovalReview.IsExpanded = true;
            await Decide(RejectTools, 2);
            Ensure(detail?.Approval == null && ApprovalCard.Visibility == Visibility.Collapsed);
            Accept(fixture.AskPermission("third"));
            UpdateControls();
            ApprovalReview.IsExpanded = true;
            await Decide(ApproveTools, 3);
            Ensure(detail?.Approval == null && fixture.Decisions is ["approve", "reject", "approve"]);
        }
        finally { await DisconnectAsync(); }

        async Task Decide(Button button, int total)
        {
            await Task.Delay(300);
            InvokeButton(button);
            for (var attempt = 0; attempt < 50 && (busy || fixture.Decisions.Count < total); attempt++)
                await Task.Delay(60);
            Ensure(!busy && !requiresRefresh && fixture.Decisions.Count == total);
        }
    }

    // Opt-in smoke on a disposable loopback server. Never accept a different tool or file.
    private async Task VerifyHelloApprovalAsync()
    {
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-27000, -27000, 1330, 940));
        AppWindow.Show(false);
        const string prompt = "WinUI QA. Call code_workspace read on hello.js then report what it prints in one sentence. Do not edit or publish.";
        Ensure(access?.ToolApprovals == true && detail is { State: "running", ReasoningEffort: "low", TargetId: "interactive" });
        Ensure(detail!.History?.FirstOrDefault()?.Prompt == prompt);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var reported = false;
        for (var index = 0; index < 65 && detail.State != "review"; index++)
        {
            if (!busy && detail.Approval != null)
                reported = await ApproveHelloToolAsync(detail, seen, reported);
            await Task.Delay(1000);
            if (busy) continue;
            Ensure(!requiresRefresh);
            await ReadStatusAsync(connection!, detail);
        }
        await CaptureAsync("approval-live-result", ElementTheme.Dark);
        Ensure(detail is { State: "review", Approval: null } &&
            detail.History?.LastOrDefault()?.Summary.Contains("ready", StringComparison.OrdinalIgnoreCase) == true);
    }

    private async Task<bool> ApproveHelloToolAsync(CodeSession pending, HashSet<string> seen, bool reported)
    {
        const string read = "action: \"read\"\npath: \"hello.js\"";
        const string report = "action: \"report\"";
        var approval = pending.Approval!;
        Ensure(approval.Tools is [{ Name: "code_workspace", Detail: read or report }]);
        bool isRead = approval.Tools[0].Detail == read;
        Ensure(!reported && seen.Add(approval.Id) && (!isRead || seen.Count == 1));
        UpdateControls();
        ApprovalReview.IsExpanded = true;
        await CaptureAsync(isRead ? "approval-live-read" : "approval-live-report", ElementTheme.Dark);
        Ensure(ApproveTools.IsEnabled && ReferenceEquals(pending, detail));
        InvokeButton(ApproveTools);
        return !isRead;
    }
}
#endif
