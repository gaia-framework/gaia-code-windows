using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

internal static class SessionStatus
{
    // Review is the server state that unlocks review actions after an agent finishes.
    internal static bool FailedReview(CodeSession session) => session.State == "review" &&
        (session.Attention() == "failure" || session.Failure?.Outcome == "failed" ||
            session.Review?.Checks is { } checks && checks.Any(check => check?.Status == "failed"));

    internal static string Label(CodeSession session) => session.State switch
    {
        _ when FailedReview(session) => "Checks failed",
        "review" => "Completed",
        _ => session.StateLabel
    };

    internal static string Message(CodeSession? session, string checks)
    {
        var message = session?.Message ?? "";
        if (session?.State != "review") return message;

        // Only hide redundant status messages. The assistant's summary is a separate field.
        var status = message.Trim().TrimEnd('.');
        return status.Equals(session.StateLabel, StringComparison.OrdinalIgnoreCase) ||
               status.Equals(Label(session), StringComparison.OrdinalIgnoreCase) ||
               status.Equals(checks, StringComparison.OrdinalIgnoreCase) ? "" : message;
    }
}
