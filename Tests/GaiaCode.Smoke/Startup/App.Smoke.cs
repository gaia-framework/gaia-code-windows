using GaiaCode.Views;

namespace GaiaCode;

public partial class App
{
    private const string SmokePipe = "GAIA_SMOKE_PIPE";

    private async Task VerifyAsync(ReviewWindow target)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "smoke.txt");
        try
        {
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_DEVICE") == "1")
            {
                await Workbench.VerifyTrustedDeviceAsync();
                await File.WriteAllTextAsync(path, "PASS opt-in, pending, CNG proof, re-open, encrypted draft, refresh, offline removal");
                return;
            }
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_IMPORTS") == "1")
            {
                var workbench = new Workbench("imports");
                try
                {
                    await workbench.VerifyManagedRepositoriesAsync();
                    await File.WriteAllTextAsync(path, "PASS import, refresh, cancel, disconnect and remove");
                }
                finally { workbench.Close(); }
                return;
            }
            if (Guid.TryParseExact(Environment.GetEnvironmentVariable("GAIA_SMOKE_LINKS"), "N", out var links))
            {
                var workspace = new Workbench("chat");
                try
                {
                    if (await RedirectSessionAsync(workspace, $"Gaia.Code.QA.{links:N}")) return;
                    await workspace.VerifyChatHandoffAsync(RequestedSession);
                    await File.WriteAllTextAsync(path, "PASS cold and warm handoff, account membership, chat and explicit checkout");
                }
                finally { workspace.Close(); }
                return;
            }

            if (int.TryParse(Environment.GetEnvironmentVariable("GAIA_SMOKE_ENDURANCE"), out int seconds))
            {
                await File.WriteAllTextAsync(path, await Workbench.VerifyEnduranceAsync(seconds));
                return;
            }

            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_TIMING") == "1")
            {
                await File.WriteAllTextAsync(path, await Workbench.VerifyVoiceTimingAsync());
                return;
            }

            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_ACOUSTIC") == "default-devices")
            {
                await File.WriteAllTextAsync(path, await Workbench.VerifyAcousticPathAsync());
                return;
            }

            if (Guid.TryParseExact(Environment.GetEnvironmentVariable("GAIA_SMOKE_DRAFT"), "N", out var run))
            {
                await Workbench.TestDraftProcessAsync(run, Environment.GetEnvironmentVariable("GAIA_SMOKE_WRITE") == "1");
                await File.WriteAllTextAsync(path, "PASS recovered protected edits for 24 files after writer termination and rejected stale revisions");
                return;
            }

            await target.VerifyReviewAsync();
            if (await TryShellChecksAsync(path) ||
                await TryConversationChecksAsync(path) ||
                await TryRecoveryChecksAsync(path))
                return;

            await VerifyWorkspaceAsync(path);
        }
        catch (Exception error)
        {
            await File.WriteAllTextAsync(path, "FAIL " + error.GetType().Name + " " + error.StackTrace);
        }
        finally
        {
            target.Close();
            Exit();
        }
    }
    private static async Task<bool> TryShellChecksAsync(string path)
    {
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_SESSIONS") == "1")
        {
            var workspace = new Workbench("sessions");
            try
            {
                await File.WriteAllTextAsync(path, await workspace.VerifyConcurrentSessionsAsync());
            }
            finally { workspace.Close(); }
        }
        else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_STOP") == "1")
        {
            var workspace = new Workbench();
            try
            {
                await workspace.VerifyStopAsync();
                await File.WriteAllTextAsync(path, Environment.GetEnvironmentVariable(SmokePipe) != null
                    ? "PASS WinUI native Stop, terminal state and fresh read with matching attempt on loopback backend"
                    : "PASS WinUI stop, polling, attempt checks, lost responses, " +
                    "offline recovery, replacement run, fresh decisions and draft retention");
            }
            finally { workspace.Close(); }
        }
        else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_SCALE") is "1" or "history")
        {
            var historyOnly = Environment.GetEnvironmentVariable("GAIA_SMOKE_SCALE") == "history";
            var workspace = new Workbench("scale");
            try
            {
                await workspace.VerifyScaleAsync(historyOnly);
                var result = Environment.GetEnvironmentVariable(SmokePipe) switch
                {
                    not null => "PASS WinUI real backend 100,000 turn history and 100,000 voice messages",
                    _ when historyOnly => "PASS WinUI 100,000 turn history, virtualized paging, workspace tabs, call history and live updates",
                    _ => "PASS WinUI 100,000 turn history, virtualized pages, absolute responses, " +
                        "workspace tabs, late calls, tray minimize, restore, controlled close and quit"
                };
                await File.WriteAllTextAsync(path, result);
            }
            finally
            {
                if (!workspace.ScaleClosed)
                    workspace.Close();
            }
        }
        else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_GALLERY") == "1")
        {
            var entry = new Workbench();
            try
            {
                await entry.VerifyEntryAsync();
                await File.WriteAllTextAsync(path, "PASS offline review and connection layouts");
            }
            finally { entry.Close(); }
        }
        else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_WINUI") == "1")
        {
            var debuggerWindow = new WindowsDebugger();
            try
            {
                await debuggerWindow.VerifyNativeDebugAsync().WaitAsync(TimeSpan.FromSeconds(95));
                await File.WriteAllTextAsync(path, "PASS WinUI native launch, attach, approvals, breakpoint, locals, step and detach");
            }
            finally
            {
                debuggerWindow.Close();
            }
        }
        else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_BROWSER") == "1")
        {
            var workspace = new Workbench("browser");
            try
            {
                await workspace.VerifySharedBrowserAsync().WaitAsync(TimeSpan.FromSeconds(125));
                await File.WriteAllTextAsync(path, "PASS WinUI browser, ownership, rendering, input, pause and cleanup");
            }
            finally
            {
                workspace.Close();
            }
        }
        else
        {
            return false;
        }

        return true;
    }

    private static async Task<bool> TryConversationChecksAsync(string path)
    {
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_AGENTS") is { Length: > 0 } mode)
        {
            var workspace = new Workbench("specialists");
            try
            {
                if (Environment.GetEnvironmentVariable(SmokePipe) is { Length: > 0 } pipe)
                {
                    var result = await workspace.VerifyLiveAgentsAsync(pipe, mode).WaitAsync(TimeSpan.FromSeconds(170));
                    await File.WriteAllTextAsync(path, $"PASS WinUI live {mode} delegation. {result}");
                }
                else
                {
                    await workspace.VerifyAgentsAsync();
                    await File.WriteAllTextAsync(path, "PASS WinUI opt-in delegation, shared and isolated edits, paged agent conversation, " +
                        "live status, compact and wide details, independent context, reset and old-server fallback");
                }
            }
            finally
            {
                workspace.Close();
            }
        }
        else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_MEDIA") == "1")
        {
            var workspace = new Workbench("media");
            try
            {
                if (Environment.GetEnvironmentVariable(SmokePipe) is { Length: > 0 } pipe)
                {
                    var result = await workspace.VerifyLiveMediaAsync(pipe).WaitAsync(TimeSpan.FromSeconds(170));
                    await File.WriteAllTextAsync(path, "PASS WinUI live media task, original downloads and restored history. " + result);
                }
                else
                {
                    await workspace.VerifyAttachmentsAsync().WaitAsync(TimeSpan.FromSeconds(48));
                    await File.WriteAllTextAsync(path, "PASS WinUI media paste, file preview, model checks, removal, " +
                        "lost upload, retry, initial send, history reload, follow-up and queue");
                }
            }
            finally
            {
                workspace.Close();
            }
        }
        else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_FOLLOWUP") == "1")
        {
            var workspace = new Workbench("followups");
            try
            {
                await workspace.VerifyFollowUpsAsync();
                await File.WriteAllTextAsync(path, "PASS WinUI prompt reuse and Markdown quotes on earlier and current messages. " +
                    "Draft preservation, caret placement, busy, queue availability, oversize rejection and task changes. " +
                    "Steering with a full queue, pending receipt and undelivered guidance reuse.");
            }
            finally { workspace.Close(); }
        }
        else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_VOICE") is "1" or "simulated")
        {
            var simulated = Environment.GetEnvironmentVariable("GAIA_SMOKE_VOICE") == "simulated";
            var workspace = new Workbench("voice", simulated);
            try
            {
                await workspace.VerifySpeechAsync(simulated);
                await File.WriteAllTextAsync(path, "PASS WinUI speech settings, independent coding model, reply copy and inspection, multipart WAV playback, " +
                    "stop, inline synthetic call, command help, mute, active and muted audio handoff, unavailable output retry, " +
                    "paused exchanges, typed interruption, grouped replies, voice conflict, " +
                    "tool rejection, original clip playback, " +
                    "copy transcript, stop, collapse, release on task switch, reconnect, history retry, separate calls, status receipt, draft, " +
                    "delegated task creation, provider close with audio drain, denied microphone and cleanup. " +
                    (simulated ? "Simulated audio devices." : "Silent PCM playback."));
            }
            finally { workspace.Close(); }
        }
        else
        {
            return false;
        }

        return true;
    }

    private static async Task<bool> TryRecoveryChecksAsync(string path)
    {
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_QUESTIONS") == "1")
        {
            var workspace = new Workbench("questions");
            try
            {
                await workspace.VerifyQuestionLayoutAsync();
                await File.WriteAllTextAsync(path, "PASS WinUI long questions, unbroken suggestions, scrolling, reply access, " +
                    "approval switching, draft retention, new prompt position, resize, grouped keyboard navigation, " +
                    "editable review, dynamic options, five questions and 4,000-character draft, " +
                    "skip and undo, encrypted draft recovery, merged voice drafts and one submission");
            }
            finally { workspace.Close(); }
        }
        else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_LOCAL_RETRY") == "1")
        {
            var workspace = new Workbench("local-retry");
            try
            {
                await workspace.VerifyLocalRetryAsync();
                await File.WriteAllTextAsync(path, "PASS WinUI local retry blocked on changed and offline worktrees, " +
                    "fresh check ran once, failure panel cleared, draft preserved");
            }
            finally { workspace.Close(); }
        }
        else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_PUBLICATION") == "1")
        {
            var workspace = new Workbench("publication");
            try
            {
                await workspace.VerifyPublicationAsync();
                await File.WriteAllTextAsync(path, "PASS WinUI named branch, hosted permissions, publication dialogs and cancellation");
            }
            finally { workspace.Close(); }
        }
        else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_CHECKS") == "1")
        {
            var status = new Workbench();
            try
            {
                await status.VerifyCheckStatesAsync();
                await File.WriteAllTextAsync(path, "PASS WinUI checks, questions, queued effort, inline diffs, command output, " +
                    "copy actions, file links, context, chronological reasoning disclosures, run inspection, " +
                    "compaction, rename, project move, model search, per-model effort, explicit reset, " +
                    "pairing renewal, new draft reconnection, one-turn and session debugging, " +
                    "eligible Auto, in-run revocation, tool approval, rejection and conflict reconciliation");
            }
            finally { status.Close(); }
        }
        else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_RECOVERY") == "1")
        {
            var workspace = new Workbench();
            try
            {
                await workspace.VerifyInputRecoveryAsync().WaitAsync(TimeSpan.FromSeconds(28));
                await File.WriteAllTextAsync(path, "PASS WinUI lost replies, fresh frames, stale click rejection, single input and debugger recovery");
            }
            finally { workspace.Close(); }
        }
        else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_PATHS") == "1")
        {
            var workspace = new Workbench();
            try
            {
                await workspace.VerifyCopyPathsAsync().WaitAsync(TimeSpan.FromSeconds(35));
                await File.WriteAllTextAsync(path, "PASS WinUI code snippets, incomplete fences, whole response, " +
                    "repository paths in open documents and diff headers. " +
                    "Rename, Unicode, missing metadata, folded headers, dirty editor, copy contents, " +
                    "private clipboard options, retry, reset, repeated names and compact layout.");
            }
            finally
            {
                workspace.Close();
            }
        }
        else
        {
            return false;
        }

        return true;
    }

    private static async Task VerifyWorkspaceAsync(string path)
    {
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_WORKSPACE") == "1")
        {
            var workspace = new Workbench();
            try
            {
                if (Environment.GetEnvironmentVariable("GAIA_SMOKE_PAIR") is { Length: > 0 } pair)
                {
                    await workspace.VerifyManagedReadAsync(pair).WaitAsync(TimeSpan.FromSeconds(28));
                    await File.WriteAllTextAsync(path, "PASS WinUI managed read-only pairing, matching revision range, merge conflict and extension catalog");
                }
                else
                {
                    await workspace.VerifyToolsAsync().WaitAsync(TimeSpan.FromSeconds(28));
                    await File.WriteAllTextAsync(path, "PASS WinUI isolated HTTP fixture, range, merge, extension evidence, cumulative rebase choices, explicit apply, per-turn consent, DAP steps, conditional breakpoints, watches, thread, frame, restart and shell close");
                }
            }
            finally { workspace.Close(); }
        }
        else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_LINKED") == "1")
        {
            var linked = new Workbench();
            try
            {
                await linked.VerifyLinkedAsync();
                await File.WriteAllTextAsync(path, "PASS WinUI Linked tasks with isolated reviews, project filter, editable summary, model selection, both checks, single retry, reopen, resume unchanged only and forget pair");
            }
            finally { linked.Close(); }
        }
        else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_PAIR") != null ||
                 Environment.GetEnvironmentVariable(SmokePipe) != null)
        {
            var client = new Workbench();
            try
            {
                var proof = await client.VerifyLiveAsync();
                await File.WriteAllTextAsync(path, "PASS offline and live WinUI " + proof);
            }
            finally
            {
                client.Close();
            }
        }
        else
            await File.WriteAllTextAsync(path, "PASS offline WinUI changes, summary, test evidence and close");
    }
}
