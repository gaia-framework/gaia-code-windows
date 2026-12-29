using System.Net;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using Microsoft.UI.Xaml;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private CodeToolApproval? displayedApproval;
    private string? approvalOwner;

    private static bool SameApproval(CodeToolApproval? first, CodeToolApproval? second) =>
        ReferenceEquals(first, second) || first != null && second != null && first.Id == second.Id &&
        first.CreatedAt == second.CreatedAt && first.Summary == second.Summary &&
        (first.Tools ?? []).SequenceEqual(second.Tools ?? []);

    private void RenderApproval()
    {
        var request = detail is { State: "running" } ? detail.Approval : null;
        if (approvalOwner != detail?.Id || !SameApproval(displayedApproval, request))
            ApprovalReview.IsExpanded = false;

        displayedApproval = request;
        approvalOwner = detail?.Id;
        ApprovalCard.Visibility = Show(request != null && QuestionCard.Visibility != Visibility.Visible);
        if (ApprovalCard.Visibility == Visibility.Collapsed)
            ApprovalReview.IsExpanded = false;
        ApprovalSummary.Text = request?.Summary ?? "";
        if (request is not { Complete: true })
        {
            ApprovalReview.Visibility = Visibility.Collapsed;
            ProposedTools.ItemsSource = null;
            if (request != null) ApprovalSummary.Text = "Incomplete tool request. Refresh to review it.";
            return;
        }

        ApprovalReview.Visibility = Visibility.Visible;
        ApprovalReview.Header = request.Tools.Length == 1 ? "Review tool" : $"Review all {request.Tools.Length} tools";
        ApprovalInfo.Text = $"Requested {request.CreatedAt.ToLocalTime():g} · Applies only to the actions shown here.";
        ProposedTools.ItemsSource = request.Tools;
        UpdateApprovalControls();
    }

    private void UpdateApprovalControls()
    {
        var allowed = access is { CanCreate: true, ToolApprovals: true } && displayedApproval?.Complete is true &&
            ApprovalCard.Visibility == Visibility.Visible;
        RejectTools.Visibility = ApproveTools.Visibility = Show(allowed);
        RejectTools.IsEnabled = allowed && !busy && !requiresRefresh && !dirty && pendingStop == null;
        ApproveTools.IsEnabled = RejectTools.IsEnabled && !stale;
    }

    private async void DecideApproval(object sender, RoutedEventArgs args)
    {
        bool allow = ReferenceEquals(sender, ApproveTools);
        if ((!allow && !ReferenceEquals(sender, RejectTools)) ||
            ApprovalCard.Visibility != Visibility.Visible || !ApprovalReview.IsExpanded ||
            !(allow ? ApproveTools : RejectTools).IsEnabled ||
            access is not { CanCreate: true, ToolApprovals: true } || connection is not { } peer ||
            detail is not { State: "running", Approval: { Complete: true } request } session ||
            !ReferenceEquals(request, displayedApproval) || session.Id != approvalOwner) return;

        ApprovalReview.IsExpanded = false;
        await GuardedAsync(() => ConfirmApprovalAsync(peer, session, allow), submitting: true);
    }

    private async Task ConfirmApprovalAsync(CodeConnection peer, CodeSession session, bool allow)
    {
        if (connection != peer || !ReferenceEquals(detail, session)) return;
        try
        {
            var next = await peer.Sessions.DecideToolApprovalAsync(session, allow);
            if (!closed && connection == peer && detail?.Id == session.Id) Accept(next);
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Conflict)
        {
            // A second device may have responded already. Never replay a permission decision.
            var fresh = await peer.Sessions.GetAsync(session.Id);
            if (closed || peer != connection || detail?.Id != session.Id) return;
            Accept(fresh);
            Warn("This request changed. The latest task is shown.");
        }
    }
}
