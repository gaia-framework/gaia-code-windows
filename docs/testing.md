# Native Windows tests

## Failure recovery

Run the [source build](development.md#build-from-source) to execute
`SessionResultsTests`. These tests cover the three-task archive and restore
sequence, reload, overlapping pages, active and outdated markers, search,
project and pin filters, and a new alert on the same revision.

To check the native UI, use a disposable configured checkout and an
incomplete verification fixture with retained changes. In narrow and wide
windows verify the failure summary, accessible action names and a saved
diff. Enter an unsent follow-up and choose Continue. Verify the text
remains unsent. Clear, undo, archive and restore the failure, then refresh
a second Assistant client. Verify the same alert and all matching counts.
Confirm a check-only retry once. Inspect the server operations for a
single additional check on the original revision with no new edit or
model call. A failing verdict in review must offer its normal review
rerun instead.

Set `GAIA_SMOKE_LOCAL_RETRY=1` for a standalone loopback test with the
smoke build below. It checks a changed checkout, an offline Local Agent,
and a fresh retry with no editing permission. After one confirmed check
the recovery panel disappears and the unsent draft remains.

## Trusted-device smoke

Use the matching Windows SDK source in `../gaia-windows`. This check uses
a temporary PC key, isolated protected storage and a loopback test server.
It requires no Assistant credentials or live repository.

```powershell
dotnet build src/GaiaCode.WinUI/GaiaCode.WinUI.csproj -p:UseLocalGaiaSdk=true -p:GaiaSmoke=true --configfile src/NuGet.Config
$build = Resolve-Path 'src/GaiaCode.WinUI/bin/Debug/net10.0-windows10.0.22621.0/win-x64'
$env:GAIA_SMOKE_DEVICE = '1'
try {
    Start-Process -FilePath "$build/GaiaCode.exe" -WorkingDirectory "$build" -WindowStyle Hidden -Wait
    Get-Content "$build/smoke.txt"
} finally {
    Remove-Item Env:GAIA_SMOKE_DEVICE
}
```

Look for a fresh PASS result. The fixture verifies opt-in, pending approval,
wrong-purpose challenge rejection, signing, a second workbench restoring an
unsent draft and a one-minute token surviving repeated active polls. It
also checks concurrent renewal and delayed delivery after offline sign-out.
The two workbenches run in one process. Windows restart and physical unlock
require separate checks.

Set `$env:GAIA_SMOKE_IMPORTS = '1'` on a smoke build to run the offscreen GitHub import fixture. It starts with no targets, filters a simulated GitHub catalog, confirms import and refresh, checks that no target was chosen, then disconnects GitHub. It verifies removal cancellation and explicit removal. It uses a loopback peer and makes no GitHub requests. Clear the variable after the run.

Use the [build guide](development.md) first. The standard helper runs xUnit. To test the native controls, use PowerShell 7 from the repository root and set `$app = 'src/GaiaCode.WinUI/GaiaCode.WinUI.csproj'`. Use one fixture per launch, clear previous environment overrides and keep live credentials out of screenshots.

For the native control smoke test, run `dotnet build $app -p:GaiaSmoke=true`. This restores the smoke-only audio dependency and copies the synthetic calendar snapshot to the debug output. Start `GaiaCode.exe` under `src/GaiaCode.WinUI/bin/Debug/net10.0-windows10.0.22621.0/win-x64` and inspect the freshly written `smoke.txt` there. The test instantiates the actual window without activating it, selects the diff, summary and passing test output and closes the review. Rebuild without that flag for interactive use. Smoke builds cannot be published.

## Local fixtures

For the two-process handoff test, set `$env:GAIA_SMOKE_LINKS = [guid]::NewGuid().ToString('N')` and launch the smoke build with `--open-session gaia-code://session/two`. Use a new GUID each time. The first process pairs with a loopback fixture and rejects an unlisted session. A second process redirects a valid session to the first. The fixture then starts a chat, verifies the request omitted workspace fields and attaches a repository only after explicit selection. This test uses a separate routing key and does not register a protocol. The package check validates the installed command in the MSI database. The lifecycle test checks registration and removal inside Windows Sandbox.

Set `GAIA_SMOKE_PUBLICATION=1` to exercise the new-session branch field and GitHub action confirmations in an offscreen WinUI window. A synthetic loopback peer verifies Local Agent and managed creation requests, then receives the confirmed push, draft and ready requests. The test checks the destination and commit, draft title, exact branch confirmation and cancellation. It never connects to GitHub or sends a merge.

Combine `GAIA_SMOKE_CHECKS=1` and `GAIA_SMOKE_GUTTERS=1` for an isolated WinUI comparison of unified and split diffs. It checks line numbers, selectable indented text, added and removed files, and file navigation.

Set `GAIA_SMOKE_STOP=1` to invoke the native Stop button against the local HTTP fixture. It checks attempt targeting, recovery after a successful stop with a lost response, an interrupted status read, and a replacement run that must stay active. It also checks the chat and workspace at eight window sizes. Use a separate invocation with `GAIA_SMOKE_ENDPOINT`, `GAIA_SMOKE_PIPE` and `GAIA_SMOKE_STOP_SESSION` only to stop a designated disposable loopback task. This mode sends a real stop request and confirms the same attempt with a fresh read. Never supply production data.

Set `GAIA_SMOKE_QUESTIONS=1` to verify the question card in narrow, short and wide WinUI windows with an isolated local fixture. The run checks long prompts, long identifiers and suggestions, reply focus, approval switching and draft handling. It saves `question-layout.txt` and `question-*.png` beside the smoke executable.

Set `GAIA_SMOKE_SCALE=history` with no pairing variables to check a synthetic 100,000-turn session offscreen. It measures paging, checks the scroll anchor and verifies that a new turn preserves overlapping messages. The run also covers call history and workspace tabs. The full `GAIA_SMOKE_SCALE=1` mode additionally exercises the desktop tray.

Set `GAIA_SMOKE_FOLLOWUP=1` to test prompt reuse and reply quotes on earlier and latest messages. It checks the draft, caret, disabled and queued states, length limit and task changes using a local test session. It also sends guidance to an active attempt with a full queue and reuses an undelivered instruction.

Set `GAIA_SMOKE_CHECKS=1` to exercise all four test statuses, failure output navigation and the transition to a new revision without results. A loopback HTTP fixture covers questions, a lost answer receipt, queued follow-ups, stopping, activity, reasoning summaries, current and earlier run details, compaction markers, renaming and moving sessions. A short-lived renewable pairing exercises grouped steps, on-demand diffs and output, copy controls, file navigation and context usage after the original expiry. It also verifies per-model reasoning controls, explicit resets and draft restoration on reconnect. It needs no external credentials or server. This writes `checks-failed.png`, `checks-missing.png`, `question-*.png`, `activity-*.png` and `effort-*.png` beside the smoke executable.

The same test opens, refreshes and collapses a 144-entry activity timeline 16 times. It checks chevrons, accessibility states and row release on collapse. `activity-memory.csv` records process private bytes, managed bytes, handle counts and items still bound to the collapsed timeline every four cycles. Use these samples to investigate changes across comparable runs. They cannot establish that every object was collected.

For the managed workspace smoke test, set `GAIA_SMOKE_WORKSPACE=1` on a smoke build with no pairing variables. The app uses a short-lived loopback fixture, synthetic files and shell responses. It records `workspace-range.png`, `workspace-merge.png`, `workspace-evidence.png`, `workspace-rebase.png`, `workspace-apply.png`, `workspace-debugger.png`, `workspace-narrow.png` and `workspace-local-debugger.png` beside the executable. To verify only read operations against a disposable loopback managed QA workspace, also set `GAIA_SMOKE_API`, `GAIA_SMOKE_PAIR`, `GAIA_SMOKE_ID` and `GAIA_SMOKE_FILE` for a task with two saved revisions, approved extensions and a known conflict. This second mode uses a one-time pairing, checks the merge preview, compares revisions and disconnects.

## Speech, calls and recovery

With a Debug build compiled using `-p:GaiaSmoke=true`, set `GAIA_SMOKE_VOICE=1` to exercise the speech UI against a private loopback fixture. It uses synthetic PCM input and silent WAV clips. No microphone, real account or provider is used. It checks multipart reading and cancellation, account settings, typed input, interruption, clip replay, task creation, reconnect, draft retention and teardown. It simulates device loss while listening and muted, an unavailable output, continued exchanges and explicit resumption. The executable writes `voice-*.png`, `voice-memory.csv` and `smoke.txt` beside the build. The memory file samples repeated calls to help identify regressions.

Use `GAIA_SMOKE_VOICE=simulated` to keep the Windows output device closed too. It reads the duration of each fixture WAV and simulates playback with a cancellable timer. It also interrupts the first read after a voice command creates a task and checks that the task opens once without repeating the command. The voice, history, question and follow-up fixtures keep their drafts and preferences beside the smoke executable.

For a separate provider test, leave `GAIA_SMOKE_VOICE` unset. Use a synthetic task on an isolated loopback server with `GAIA_SMOKE_ENDPOINT`, `GAIA_SMOKE_SESSION` and `GAIA_SMOKE_PIPE` as in the paired smoke test. Set `GAIA_SMOKE_VOICE_PROVIDER` to an advertised call model ID. This sends a fixed phrase as typed input when supported or speech synthesized by Windows for audio-only models. The request may incur provider charges. The test verifies both speakers’ transcripts, received audio, hang-up and WAV replay retrieval without opening the system microphone or speakers.

For an optional hardware check on a quiet test PC, set `GAIA_SMOKE_ACOUSTIC=default-devices` for a single smoke launch. This opens the default microphone and monitors the Windows output mix for about 1.25 seconds while playing one quiet 260 ms sweep. Both signals are measured in memory and discarded. The report distinguishes whether Windows rendered the sweep from whether the microphone picked it up. It never sends audio to a provider or changes volume or mute settings. Leave that variable unset for normal smoke runs.

Set `GAIA_SMOKE_SESSIONS=1` for the native session list check. The loopback peer serves 5, 15 and 20 active tasks. Each task reads the local calendar fixture. The test opens a different task, keeps a draft during overlapping refresh requests, checks request counts and captures wide, compact and short layouts. It also checks the Needs you filter, pinned work, ID and project searches, return to the selected project, and restoring selection after clearing filters. Times in `smoke.txt` measure summary reads and list updates on this machine. No workload goes to a model provider.

Set `GAIA_SMOKE_TIMING=1` for two accelerated hours of PCM packet checks with a virtual clock. This also tests late input, interruption, playback drain, terminal HTTP failures and recovery cancellation. For an uninterrupted real-time loopback run, set `GAIA_SMOKE_ENDURANCE=605` for one launch. The value sets the test duration in seconds (5–1,800). The fixture posts synthetic PCM, simulates lost responses and sends silence to Windows output. Neither test uses a real microphone or a provider account. Check the new `smoke.txt` result and the endurance run's `endurance.txt` progress log.

For the recovery test, set `GAIA_SMOKE_RECOVERY=1` for the smoke process. The loopback fixture applies a debugger step, text and a click before returning HTTP 503. The test checks that reconnect retrieves the latest state and a fresh frame without duplicating input. It also exercises stale gestures and a second outage during recovery.

Set `GAIA_SMOKE_PATHS=1` for the snippet, file and diff clipboard checks. The local fixture intercepts clipboard writes, checks exact paths and content, and simulates a failed write and retry. It exercises multiple snippets, unfinished replies, folded and renamed files, tab switching and narrow layouts without changing your clipboard.

For a paired test on the disposable Field Notes browser fixture, set `GAIA_SMOKE_LIVE_APP=1`, `GAIA_SMOKE_LOST_CLICK=1` and `GAIA_SMOKE_CAPTURE=1`. The guest executes **Add item**. The test discards the result before it reaches the window, reconnects and checks that the same guest advanced exactly one more operation for a new capture. Compare `app-running.png`, `app-lost-reply.png` and `app-recovered.png` to confirm the count advanced from zero to one.

## Live debugger and branch fixtures

Run `./Tests/GaiaCode.Smoke/Debugging/New-DebugSource.ps1` to create a fresh temporary Git repository. It has no remote. The files use stable line numbers for [the WinUI debugger matrix](../Tests/GaiaCode.Smoke/Debugging/Workbench.DebugMatrix.cs). Keep the Java package aligned with its directory and retain the Python test package markers. The optional debugger images run only on the lab backend.

The generator uses the .NET 10 SDK to build a test assembly with portable symbols mapped to the container source path. No precompiled executable is stored in this repository.

Use `GAIA_SMOKE_MATRIX=server/Server.csproj` for .NET Debug and Release on the same ASP.NET project. Both stop in the separate library at `lib/Data.cs:5`, switch between the two frames, continue to server startup, then stop. Release may optimize away locals. The test verifies the stack and checks that an unavailable watch stays distinct from a variable outside the selected scope.

To verify sidebar navigation with a real project, set `GAIA_SMOKE_SIDEBAR=1` alongside the matrix on a fresh, unorganized lab account. The harness creates a temporary Code project, checks the empty and populated states, verifies All sessions and Pinned while Projects is collapsed, scrolls a short sidebar, then removes the project.

For a layout regression check, use the lab setup below with `GAIA_SMOKE_MATRIX=extra/cpp/demo.cc`, `GAIA_SMOKE_RESPONSIVE=1` and `GAIA_SMOKE_CAPTURE=1`. While the debugger is paused, the harness resizes the window, exercises both split limits, opens each tab, checks pointer and keyboard access to Ask, and scrolls to Recent in a short window. Inspect `responsive.txt` and the `layout-*.png` files beside the executable.

Use an isolated Code QA backend at `http://127.0.0.1:24794/api/v1` with that repository registered as `example`, named `Windows smoke fixtures`, on branch `develop`. Enable managed interactive debugging and create an unchanged task with a passing check. The Windows smoke harness takes the loopback endpoint, disposable task ID and a per-run pipe name in `GAIA_SMOKE_ENDPOINT`, `GAIA_SMOKE_SESSION` and `GAIA_SMOKE_PIPE`. Send the one-use pairing code through that current-user pipe after launch. Never put credentials on a command line or in a fixture. Set `GAIA_SMOKE_MATRIX=1` for all cases, or provide comma-separated runtime IDs or exact fixture paths. Inspect the fresh `debug-matrix.txt` and `smoke.txt` beside the executable. Enable `GAIA_SMOKE_CAPTURE=1` for screenshots of synthetic data only.

The separate `GAIA_SMOKE_GITSTRESS=1` case rewrites an unpublished test branch. Use a fresh managed task for `gitqa` named `Git stress` with no destination and no existing commits on its task branch. Begin with `info.md` containing `initial`, a text `asset.bin`, and `docs/source.txt` starting with `First`. The lab fixture renames the file to `docs/task.txt` in the task index and `docs/incoming.txt` upstream. It makes a competing text edit in the task and commits a binary replacement upstream. The test verifies both conflicts, keeps the upstream binary and task path, and checks that a second commit survives replay. Use only a disposable repository for this test.

To verify encrypted drafts across process loss, run `./Tests/GaiaCode.Smoke/Editor/Test-DraftRestart.ps1 -Executable <path-to-smoke-GaiaCode.exe>` from the repository root. The script starts a disposable writer, terminates only that child after all 24 drafts are protected, then starts a reader under the same Windows account. The reader verifies each draft, rejects changed base revisions and removes the fixtures. No pairing or live repository is required.

Run `./Tests/GaiaCode.Smoke/Debugging/New-DebugSource.ps1 -IncludePreviews` for a fresh collection of
example files. Use it as the `example` repository named `Windows smoke fixtures` in the disposable
Windows lab on loopback port 24794. Set `GAIA_SMOKE_PREVIEW=1` on the paired smoke build.
Add `GAIA_SMOKE_DOCUMENTS=1` for twelve simultaneous drafts, search by path, switching between
edited documents, previewing unsaved styling and an independent save and restore of
`docs/testing.md`. Run this check only against the disposable fixture described in
[the native document test](../Tests/GaiaCode.Smoke/Editor/Workbench.Documents.cs).
Add `GAIA_SMOKE_RENDERER=1` to exercise local heading links, cross-file fragments, theme changes
and the large table in the disposable renderer fixture. The test captures the actual WebView2
surface and records file-loading and preview preparation time separately from screen rendering.

The smoke build can also pair with a disposable loopback QA server through `GAIA_SMOKE_ENDPOINT`, `GAIA_SMOKE_SESSION` and a fresh one-time `GAIA_SMOKE_PAIR`. The default live check reads the repository review and files, then disconnects. Separate flags `GAIA_SMOKE_WRITE=1`, `GAIA_SMOKE_COMMAND=1` and `GAIA_SMOKE_RERUN=1` exercise a reversible marker in `docs/testing.md`, `node --version` and a rerun. Only use write mode on an isolated test checkout. `GAIA_SMOKE_CAPTURE=1` writes PNGs of the offscreen window with review and file contents. Use sanitized QA material only. With capture enabled, `GAIA_SMOKE_GUTTERS=1` also displays a synthetic patch with new, deleted and modified files and `GAIA_SMOKE_GRANT_FORM=1` exercises both local access forms without granting access. Selecting a local review as the smoke target also reads the base and agent path. The test neither copies the path nor invokes a command.

On an unstaged local review that added `docs/local-guide.md` and edited `docs/testing.md` in a single turn, set `GAIA_SMOKE_LOCAL_SCOPES=1` to check that every applicable scope shows the expected two files and correct gutter counts. This check reads all six scopes without staging or editing.

For an opt-in layout check, set `GAIA_SMOKE_LAYOUT=1` with capture enabled
on the paired `docs/testing.md` fixture. This opens and dismisses the comment
dialog, resizes the panes and checks full-width and collapsed navigation.
Set `GAIA_SMOKE_GUTTERS=1` to exercise changed-path filtering and inspect
added, removed and mixed line gutters on a synthetic three-file patch.

For Linked tasks, set `GAIA_SMOKE_LINKED=1` on the smoke process. This uses two synthetic reviews, native WinUI controls and an isolated transport. It exercises model selection, summary insertion, editing, explicit submission, independent checks, a lost reply and reopening, resuming and forgetting a saved pair. Look for `linked-compare.png`, `linked-handoff.png`, `linked-recovery.png`, `linked-resume.png` and `linked-narrow.png` beside the executable. For a separate read-only comparison on a disposable paired QA workspace, use `GAIA_SMOKE_LINKED_READ=1` with the live pairing variables. It needs two active reviews.

Set `GAIA_SMOKE_SHELL=1` on the disposable interactive lab to verify directory changes, state across reconnect, interruption and explicit closure.

- Add `GAIA_SMOKE_DAP=1` to test the live Node.js adapter. In the fixture, `src/checkout.js` defines `const subtotal = 30;` and `const discount = 5;` on the first two lines, calculates `const total = subtotal - discount;` on line 3 and logs the total on line 4. The test pauses on line 3, verifies the subtotal, steps to line 4, checks the total and stops the debugger.
- Run `GAIA_SMOKE_MERGESAVE=1` separately on a disposable, remote-free `example` target at `http://127.0.0.1:24794/api/v1`. This test writes a local commit and rebases it. Start with a single uncommitted edit adding a “Verifying acceptance URLs” section immediately before `## Compose configuration` in `docs/testing.md`. Advance the configured source branch by inserting `### Synthetic verification baseline` at the same position. The test opens the merge dialog, checks the save guard, saves the combined file and reruns checks. It then commits, resolves the replay conflict, applies the rebase and verifies both sections and the checks again. It never pushes.

On a disposable review with only an unstaged edit in `docs/testing.md`, set `GAIA_SMOKE_V3=1` to exercise project management, pinning, filters, all six diff scopes, file folding, staging and unstaging and a read of the side discussion. The test restores the assignment and pin and removes its temporary project. Adding `GAIA_SMOKE_SIDE=1` sends one model question, verifies the changed path and checks that the session version is unchanged. The answer remains in the test discussion.

Set `GAIA_SMOKE_ARCHIVE=1` on a disposable, inactive and unarchived review to verify the native archive filter and restore the original state. This option sends no model requests.

## Test the native debugger

Build `Tests/WinUiProbe/WinUiProbe.csproj` in Debug and prepare the smoke build described above. Set `GAIA_SMOKE_WINUI=1` and `GAIA_NETCOREDBG_ZIP` to the downloaded archive path. Run the smoke executable on Windows. Only the fixed WinUiProbe fixture is launched. It renders a real WinUI window off screen with a dispatcher timer, requires no account, and closes automatically after 60 ticks. The smoke test checks cancellation, launch, attach, stepping, the computed value `42`, and the app's lifetime on detach. The output directory contains `native-ready.png`, `native-approval.png`, `native-paused.png`, `native-attach.png` and `smoke.txt`.
