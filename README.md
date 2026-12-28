# GAIA Code for Windows

[Architecture and contributor guide](ARCHITECTURE.md)

Native WinUI 3 pilot for x64. Connect to a GAIA backend with Code enabled or open a local review in a separate window.

## Pair your desktop

1. In GAIA Assistant open **Code preview** and choose **Pair GAIA Code**.
2. In the Windows app enter the API endpoint ending in `/api/v1` and the one-time code. Use HTTPS for remote endpoints. Plain HTTP is accepted only on loopback.
3. Choose a session or start one against a repository offered by the server. When multiple models are configured, the model picker starts on the server default. Follow-ups use the session model by default. On servers offering `turnModels` and multiple models, choose a different model beside the next message. Refreshing keeps the draft and model choice. Narrow windows use a collapsible session list.
4. Review the changes and checks. Add a comment, rerun checks or send a follow-up when available. Commit and push require separate confirmations and a server-advertised action. Push also requires a reviewed commit ID and a destination.
5. Choose **Disconnect** to revoke the session. A failed revocation is reported. The app keeps the Code token in memory only. Never enter an Assistant token or a model credential.

The server sets a time limit on each pairing. When renewal is available, the workbench checks on activation, while you are actively working in the foreground and before a message or answer is submitted. A temporary outage delays the next renewal attempt. A poll and a submission share the same pending renewal. The app never replays your message on reconnect. Closing the window ends local access. If access expires, pair again with the same account and server to restore an unsent message, including a new task draft on servers that provide an account scope.

### Listen and work by voice

Open **Settings** with the gear beside the connected server. Check the account and server, choose system, light or dark appearance, and choose a default coding model for new tasks on servers offering several models. Select a provider, model and voice for **Read aloud** and **Voice calls** separately. Switching provider updates the available models and voices. If a saved voice, model or provider disappears, select a replacement before sending new speech requests. Settings stay on this PC, scoped to this account and server. If the server supplies no account identifier, the choices last until disconnect.

Each saved response has **Copy response**, **Read aloud** when available, and **Response options → Inspect run details** when a run is recorded. During work, the information button beside the elapsed time opens run options. Select the stop icon to end reading, including a response split into several clips.

Select the headphones next to the composer to review a call before starting it. For new tasks, choose the repository, model, reasoning effort, project and permissions first. A local repository requires confirmation of the Git base. A one-turn debugger selection does not grant voice debugging. For existing tasks, calls use the permissions already saved for that task.

**Start call** opens the default microphone after the voice provider connects. The chosen provider receives audio, messages and task history. GAIA saves transcripts and assistant audio on the task. A command such as “Code task, run the layout checks” can submit work. Ask “Code status” for progress and use “Code answer, …” for a question. For eligible tool requests, speak the exact phrase requested by the server. Review publishing on screen.

Calls stay in the conversation. Use the bar at the top to mute or end the call. Select its status to jump to the transcript. For models with typed input, **Type in call** opens a separate voice message field without sending or clearing your task draft. You can watch work, answer questions and review tool requests while talking. When voice creates a task, that task opens as soon as the server assigns it.

Brief connection failures can recover within the same call. WinUI resends the identical exchange with the same sequence number at most twice. The server recognizes duplicates. Access failures, rate limits and explicit server refusals end the recovery attempt. If the microphone changes or you mute while receipt of a frame is uncertain, the call ends without resending that audio. Check the transcript before restarting.

While the microphone is on, WinUI keeps up to 20 seconds of pending input in memory to cover a delayed exchange and its retries. It catches up in order, sending at most half a second per exchange. Muting clears the queue. If older input is lost during a longer delay, check the live transcript before repeating an instruction. Playback briefly buffers the start of each reply to smooth irregular network timing.

If Windows changes the default input or output device during a call, **Audio paused** keeps the call connected while you check the new device. You can follow the transcript and continue typing on supported models. Select **Resume** to hear new audio through the current Windows output. Select **Unmute** separately to use the current microphone. Audio missed during the pause is available after hangup if the provider saved a recording.

After hangup, expand **Call history** above the review controls to revisit a call. A single call opens immediately. For multiple calls, choose by date and time. The picker previews the first question while open. Old servers without call groups show one continuous transcript. **Task status** shows an update from the coding agent. **Voice assistant** labels the call model’s own replies. A status and its matching spoken copy share one row, with the original recording available from the speaker icon.

Select the speaker again to stop. Replies without a recording have no speaker. Copy a transcript line or use the pencil to append it to your draft for review. Neither action submits a command. The app stops capture and playback when you leave the call or switch away from the window. Ending a call keeps a submitted coding task running.

### Add images, audio and video

Select **+** in the composer to attach files, or paste an image with **Ctrl+V**.
Add a written instruction and review the attachments before sending. The model
picker shows which kinds of media each model can accept. If you switch to an
incompatible model, your files stay in the draft until you remove them or
select a compatible model. While a run is active, send files as a queued
follow-up. Steering accepts text only.

You can reopen an attachment from the original message. GAIA Code retrieves
the file from the paired server when needed, so the conversation can load
without downloading the contents of every attachment.

### Delegate a task

On servers with delegation enabled, open **Task options** before starting a
task. Choose **Subagents** for independent assignments or **Agent team** for
coordinated work with a shared plan. Delegation starts off and your choice
lasts for that task, including follow-ups. Describe the work to delegate in
your prompt or voice instructions. The lead keeps control of repository
actions and approvals.

When you enable delegation, **Shared workspace** is the default if the server
supports it. Specialists edit the task files with revision checks and tool
approvals. Choose **Separate worktrees** to have the lead review and import
each specialist’s draft. For local repositories, these temporary server
worktrees contain only files the lead reads. **Advice only** keeps all edits
with the lead and is the default on servers without shared editing.

Open the agents summary in the conversation and select a specialist to see
their assignment, model, independent context usage when known, changed files
and import status. Read their public conversation in order and select
**Earlier messages** to load older entries. Older tasks may have just an
assignment and report.

### Choose reasoning effort

Open the model menu under the prompt to choose a model. If the server offers reasoning levels for that model, a **Reasoning effort** section appears in the same menu. **Auto** uses the model default. **Off** is available only for models that accept `none`. Switching models updates the choices and keeps a separate selection for each model while drafting. You can choose the effort for a new session, follow-up, queued message or linked task handoff. Retrying a handoff keeps the original selection.

Type a provider or model name into **Search models**. Matching ignores case and accepts multiple words in any order. Filtering keeps the current model and effort until you choose a result. Press Enter when one result remains to select it. The same search is available in linked task handoffs.

Inspect a completed run to see the model and explicit reasoning effort used for that turn. Reasoning effort and the availability of a public reasoning summary are independent. The count beside **Reasoning** tells you how many summaries the provider shared for that run.

Select **Reasoning** to expand or collapse the summaries in their original positions. When several are available, open the timeline and expand individual numbered summaries. Only the provider’s summaries have an accent stripe and a **Reasoning summary** heading. Each summary stays in sequence with progress messages, tools and compaction markers. A right chevron marks a collapsed section and a down chevron marks an open section. Press Enter or Space on the focused control to toggle it.

Use **Stop task** to interrupt the active run. **Stopping task…** means the request is in progress. If the connection drops before confirmation, **Checking stop status…** appears while the app reads the latest state. It keeps your draft and never sends another stop automatically. If the run is still active, you can retry. A newer run requires its own decision.

Select the context meter to see how much of the latest request’s usable input window was consumed, the reserved output allowance and whether the count was measured or estimated. The meter disappears when that information is unavailable. Run-wide token totals remain in **Inspect run details**.

The navigation pane loads all available pages and groups sessions into Pinned, named projects and Recent. Filter by project, host, branch or repository. When available, **Archive** moves an inactive session into **Archived**. Choose **Restore** to return it to the main list. If the session changes on another device, its new version is active again. The Assistant session picker still includes archived tasks. When the backend offers Code projects, use **+** next to **Projects**. Select a project and use its pin button or open the menu for rename and removal. The chevron collapses the project list. A new session started with a project selected shows its destination above the repository picker. Creating the session and assigning its project are separate requests. If assignment cannot be confirmed, look in **All sessions** before retrying the move. Right-click a session to pin it or move it, or use the corresponding buttons above its conversation. **Pinned** filters the session list independently of pinned project ordering. Removing a project leaves its sessions available.

The workspace panel supports a split or expanded view. Narrow windows keep the conversation visible until you open a tool. Close the panel to return to the conversation and use **Open workspace** to reopen it. The **Review** tab shows old and new line numbers from Git hunks. Completely added or deleted files use a single column. Expand or collapse each file or the whole list. Depending on the server, compare the branch, last turn, uncommitted, unstaged, staged or committed changes. Older sessions can lack a last-turn comparison. On interactive targets the unstaged and staged views allow staging or unstaging a file. For a complete text diff of a modified file, supported servers also offer **Stage hunk** and **Unstage hunk** on each range. The server checks the selected file and range against the exact revisions you viewed. Refresh the comparison after a conflict. Commit applies to the entire reviewed revision. If only some changes are staged, stage the rest or unstage everything before committing. The **Ask** tab opens a separate read-only discussion where supported.

The **Files** and **Terminal** tabs require a reviewable session and an interactive grant. File saves bind the session version and the original file digest. Copy unsaved edits before reloading a conflict. Closing a window leaves background agent tasks running.

Use **Copy path** beside the open file tabs or on a file header in **Changes** to copy a repository-relative path. A check mark confirms the copy. Renamed files use their new path. The separate **Copy file contents** button includes unsaved changes. Both commands opt out of clipboard history and device sync.

In a reply, **Copy code** copies one complete fenced snippet, preserving indentation and internal line endings. It omits the fences and the line break that introduces the closing fence. **Copy response** still copies the complete Markdown answer. An unfinished snippet remains plain text until its closing fence arrives.

### Share a browser

In a paired task, choose **+** in the workspace pane and select **Browser**. Choose a saved app or a destination offered by your server. **Give control** lets the coding agent inspect and interact with that page. **Take over** returns input to you. See [Browser sharing](docs/shared-browser.md) to set up Chrome without the Store, ask for an open tab in plain English, use `@chrome` or share tabs manually.

### Run a web app

Opening Markdown or HTML in **Files** shows a static preview without running repository scripts. Use **View source** to edit it. JavaScript applications may have little or no visible content until you choose **Run app**. Previews share one private WebView2 within the workspace. Closing the last Markdown or HTML tab releases the renderer.

1. Save edits. Choose **Run app** on an HTML file or open **App** and choose or type a workspace-relative HTML entry path. This requires an interactive shell with the browser adapter.
2. The app runs inside the shell’s isolated Chromium instance without external network access. The view uses its own browser session, with no access to your Windows browser profile. **Entry** identifies the file used to start the app and stays the same as you follow links. Use test data only.
3. Click or scroll the page. Select a field, enter text underneath the view and choose **Send**. Use **Keys** for Enter, Tab and other navigation. Back, forward and reload work within the isolated site. Older adapters may only allow click and capture.
4. **Fit** matches the browser's layout to the pane. Choose a zoom percentage to change the page's effective size. Older browser images retain a fixed 1280 × 720 view. **Live** updates the image every second while the pane is visible. Turn it off and use the camera button for manual updates. Expand the workspace pane for a larger viewport.
5. **Stop** ends the browser and releases a dedicated debugger copy. If an interactive shell was already open or an older host supplied one, **Stop** leaves it running. To pick up newer saved edits in that case, end the shell in **Terminal** and run the app again.

If **Preview paused** appears, the last action might have reached the app. Choose **Reconnect** and check the result before repeating it. GAIA requests the current state and a new frame for a running browser. It never automatically resends a click, keystroke, text submission or debugger step. If the page changes while input is waiting behind a capture, the input is skipped and unsent text stays in the field.

On managed targets advertising `shell`, choose **Terminal → Open shell**. The host manages the lifetime of the isolated snapshot. On renewable hosts, activity keeps it open. **App** checks in while visible even with live updates off. Hidden or minimized previews stop polling and the host can reclaim an idle copy (30 minutes by default). The shell has no external network and keeps its working directory and environment across lines. Enter sends one line. Ctrl+C interrupts when there's no selection in the input box. Use **Reconnect** after an interrupted connection. Input is never automatically repeated. **End shell** discards the copy. Use the editor for changes you intend to keep.

Managed targets without interactive shell support retain individually confirmed single commands in isolated containers with no network, bounded output and a 30-second limit.

The native shell panel polls the latest text every second while visible. It uses line input and does not emulate a full-screen terminal. **Check Local Agent status** on the connection screen works with the Windows Local Agent Preview tray. Check the app’s process ID and path in that tray and authorize status checks for five minutes. Enter the tray process ID in the app. This grants no operations on local files. Signed distribution, automatic migration, persistent startup and updates remain separate.

## Run activity and follow-ups

When the server reports activity, the latest progress appears under **Working for**. Select the elapsed time to show or hide the run’s updates. Consecutive tools share a summary such as **Edited 2 files, read a file, ran 3 commands**. Expand it to see filenames, line counts, commands and status. A single tool appears directly. The final duration uses the server’s start and finish times. **Reasoning** is available only for public summaries provided by the server.

Select an edit or command with a chevron to load its captured diff or output. The inline patch shows that individual edit, even when later changes touched the same file. A separate open-file button opens the current version on interactive targets. Copy controls for commands and output exclude the text from clipboard history and roaming. Closing a detail discards the capture.

Open the **…** menu on any run and choose **Inspect run details** to see the run ID, status, local timestamps, model and token counts when available. Input and output totals belong to the run. Select the small ring in the composer to open **Context window**. It shows the percentage of input capacity used on the last request, the token counts, the output reserve and the time of the snapshot. **≈** marks a server estimate. The ring uses input capacity after reserving output. Screen readers can access the complete reading without opening the panel. The meter disappears when the latest turn has no snapshot. Earlier runs keep their own details and completed compaction markers.

Use **Steer** or **Ctrl+Shift+Enter** to guide the running task at its next model request. Steering uses the current model and permissions. It never grants an approval or interrupts a command. If work finishes before delivery, **Reuse** restores the instruction to the editor.

Use the clock button or **Ctrl+Enter** to queue a separate follow-up. You can still steer the current task when a follow-up is queued. On servers without steering the queued message temporarily replaces the editor. The square button stops the current task.

Use **Reuse prompt** beside a task instruction or **Quote reply** under a completed answer to append it to your follow-up. Quotes keep the original Markdown and leave a blank line for your reply. These actions never send or queue anything. If the result exceeds 4,000 characters, your draft stays unchanged.

## Questions and session names

Long questions and suggested replies wrap within the conversation. Scroll to read the full question or use **Go to reply** (the down arrow) to reach the answer field. If a different question arrives, the card starts at the first line.

When the agent asks several questions together, use the arrows beside **1 of 3** to review each one. Every question keeps its own draft. **Next** finds the next unanswered question. **Skip** applies to just that question and **Undo skip** restores its text. Once each item has an answer or an explicit skip, choose **Review**. Select any row to revise the reply or undo a skip. **Submit all** sends the group together.

With the question focused, use **Ctrl+Page Up** or **Ctrl+Page Down** to move between questions. In a reply, **Ctrl+Enter** advances to the next unanswered question or opens the review. **Escape** returns from review to the editor. None of these shortcuts submits a group.

During a call, open **Voice commands** in the call bar. Say “Code answer” followed by a reply, or “Code skip question” to move on. Say “Code previous question” or “Code next question” to navigate. Use “Code review answers” before “Code submit answers”. When you have also edited a reply on this PC, the microphone row lets you choose the voice draft instead. Review on screen and use **Submit all** to include your local edits. A spoken submission only sends drafts held by the server.

Select the call status at the top to read the transcript. On short windows, this folds the question into a button so you have room to read. Select the question or **Review answers** to return to the same draft. A pending tool decision still has its own **View approval** button.

On servers with an account scope, Windows encrypts unsent group replies on this PC and restores them when you reopen the same pending group. Submission and disconnection clear these drafts. They expire after seven days. Servers without an account scope keep local edits only in the paired window.

When both a question and a tool request are pending, use **View question** and **View approval** to switch between them. Answering a question leaves the tool decision to you. Returning to the approval always requires opening the review again.

On supported servers the sidebar marks sessions with an open question. GAIA can keep working while you reply. Pick a suggestion or type your own answer, then choose **Send reply** or press **Ctrl+Enter**. Picking a suggestion only fills the reply box. An answer can start a follow-up if the current task finishes first. **Skip** dismisses the question without starting another turn. A reply is tied to one session and question, so status changes leave your draft intact. After an interrupted submission, refresh to check whether it went through before trying again.

The conversation displays the latest context compaction status reported by the server. The time shown for completed compaction uses your local clock.

Select the session name in the conversation header or right-click a session in the sidebar to rename, pin or move it. Right-click a project to rename or pin it. Session renames change the display name and preserve conversation history.

## Arrange the workspace

The bottom of the session sidebar identifies the connected server. Hover over
the address to see the full host and port. Select it to open workspace tools.
Disconnect is a separate action. The conversation shows an abbreviated
generated branch name. Hover over the session title for the complete branch.
In narrow conversations, select the title to pin or move the session.

Select **+** in the workspace pane to open Changes, Files, Checks, Terminal,
Side chat or App. Available tools depend on your server and the current
session. Selecting an open tool switches to its tab. Close one tab with its
**×** or close the last tab to hide the pane. Closing a tab leaves file
drafts intact. Use **End shell** to end a running terminal.

Conversations open at the latest message. Scroll up to load earlier messages
and back down to return to recent activity. If a connection drops, use the
retry button at the edge of the conversation. New work can continue while
you read older messages. In **Call history**, use **Older messages**
and **Newer messages** to browse sections of a long transcript. The same
call remains selected when it continues on the next page.

Drag the divider to resize the conversation and review. With keyboard focus
on the divider, use the left and right arrow keys. Double-click or press Home
to restore the default split. A compact window displays one pane at a time.

Use **Changes → Diff options** for side-by-side or unified changes, word
wrap, highlighting and filters. Filters affect presentation only. The totals
still include every reported change. Clear filters before staging a file or
hunk. Large generated lines omit token highlighting to keep review responsive.

In **Changes**, choose the file list to jump to a changed file. With several
files, filter the list by path. Selecting a folded file opens it. The file
header's comment button offers the whole file and numbered lines on the new
side of an eligible current review. Historical comparisons are read-only.
A new review invalidates an open comment target.

### System tray

Left-click the GAIA Code tray icon to bring the window back. Right-click it
to open, hide or quit GAIA Code. Windows may put the icon under **Show hidden
icons**. Hiding ends calls and stops playback. It keeps the workspace open
and does not change your session's sign-in requirements.

**Settings → System tray on this PC** defaults to **Show icon only**. The
window minimizes and closes normally until you choose to send it to the tray
on minimize, close or both. Choose **Off** to remove the icon. To exit even
with close-to-tray enabled, choose **Quit GAIA Code** from the tray menu.
This preference applies to the current Windows account on this PC.

## Local Agent repositories

1. Open **Local repositories** on the connection screen or below the sessions list. Select **Grant access** and choose a trusted GAIA Local Agent executable that supports Code. The preview app can detect a per-user installation. Verify the path and publisher before confirming.
2. Choose a private configuration folder. The agent can create `gaia-code.json` in it. Enter an opaque repository handle and an existing base branch. Choose the Git root and a separate private worktree folder. Keep the executable and configuration outside both folders. Restrict the configuration folder and generated key files to the agent's account.
3. Optionally configure a check and an image pinned by SHA-256. Keep secrets out of check commands. Review the paths and permissions before granting access. Granting gives the configured agent access to source and isolated worktrees. Source excerpts and check output can reach the selected model.
4. The administrator must register the device, handle, revision and key file securely with GAIA. Do not paste keys into chat or the app. Start the dedicated paired agent using its regular pairing configuration plus `--code-config <absolute-config-path> --allow-root <repository> --allow-root <worktrees>`. This mode offers signed Code operations only. Alternatively choose **Connect device → Choose grant file** from the Windows Local Agent preview tray. Check the displayed repository, branch, worktrees and Docker access. The tray needs one grant per file and a compatible bundled agent. The tray uses a dedicated device key. Keep that key separate from the Code app’s one-time pairing code.
5. Refresh GAIA Code and choose the approved repository under **New session**. Check the Local Agent name, branch and model. On **Start**, review the base commit, original checkout changes and availability of a check. The new worktree is pinned to that commit. Uncommitted changes stay in the original checkout. Availability of file edits depends on the grant. Only the configured check can run, so the terminal is hidden. During review choose **Worktree location** on an interactive grant to see the path on the agent’s computer. Copying is explicit and never launches a process. Where the server advertises `worktreeStatus`, opening or refreshing a local review compares the current tree against the review. A stale or offline warning blocks editing and approval. Reconnect the agent or rerun checks as appropriate and verify again. No recurring filesystem scan runs while idle.
6. To remove a grant, select **Revoke** and specify the same configuration and handle. Review active work first. Remove the matching backend target as well. Revocation does not erase prior worktrees, previously generated keys or conversation history.

## Offline review

Open a session detail JSON file up to 2 MiB and switch between changes, summary and individual checks. Snapshots are unverified local text. The offline window cannot execute actions.

## Approved routines and GitHub checks

When the server offers **Routines**, select an approved task in the sidebar. Review its prompt, repository, host, branch and model before choosing **Run once**. Checks run without a model. A run opens a new session and never publishes automatically.

Choose **Routines → Workflows** to combine 2–8 approved routines. Add steps in order. A routine with a required prerequisite appears after you add that prerequisite. You can require other earlier steps to pass as well. Expand a step to review its approved instructions, or use **Remove last** to revise the plan. Choose **Start workflow** to run up to two independent steps concurrently. A failed check blocks dependent steps.

Close the dialog to continue other work while the server coordinates the steps under your current grant. Reopen **Workflows** and choose **Refresh** to inspect progress or **Open task** to review the output. **Cancel pending** asks for confirmation and leaves tasks already running alone. A revoked or expired grant can block further steps. Check the latest workflow before starting a new one after an interrupted request.

Use **Routines** in GAIA Assistant to schedule or cancel future runs. A schedule runs every 60 to 10,080 minutes for up to 30 runs. The paired app shows the next run in local time and the remaining count. Choose a row under **Recent runs** to review up to five previous sessions and their saved checks. Opening a run does not start another one.

For a pushed GitHub session, open **View GitHub checks** to read the checks for that exact commit when available. Reopen to refresh. Partial or unavailable reports do not confirm success. Local test results are shown separately.

## Browse large workspaces

Open **Files** to browse 250 paths at a time. Expand a folder to create its visible rows. Search accepts a case-insensitive substring of the full repository path, up to 512 characters. It searches beyond the current page. Each result shows the filename and parent path. Use the arrows to page through matches. Clearing the search returns to the first page.

Browsing does not replace an open file. Open tabs stay available as you page through the repository.
If a cursor expires when the checkout changes, the list restarts from page one. Refresh and reconnect
read the exact open path even when it is outside the first page. Older servers that return all paths
are filtered and paged locally.

## Solution layout

Open [GaiaCode.sln](src/GaiaCode.sln) in Visual Studio and select **GaiaCode.WinUI** as the startup project.

| Location | Responsibility |
| --- | --- |
| [GaiaCode.WinUI](src/GaiaCode.WinUI) | App startup, window lifetime, WinUI resources, keyboard and pointer input, file pickers and dialogs. [Workbench](src/GaiaCode.WinUI/Views/Workbench) groups the live view with its feature handlers. [Offline](src/GaiaCode.WinUI/Views/Offline) holds the snapshot window. [Controls](src/GaiaCode.WinUI/Controls) contains the diff, line gutter and repository access controls. |
| [GaiaCode.Shared](src/GaiaCode.Shared) | Platform-independent models, snapshot validation, grant and retry logic, observable workbench and offline review view models. The views use compiled bindings to display conversation state, checks and snapshot sections. |
| [GaiaCode.Tests](src/GaiaCode.Tests) | xUnit tests against the same shared assembly used by WinUI. |
| [GaiaCode.Smoke](Tests/GaiaCode.Smoke) | Opt-in native smoke checks and a synthetic calendar fixture. The app links the smoke partial classes only when `GaiaSmoke=true`. |
| [Installer](Installer) | WiX packaging, extracted startup checks and the disposable guest lifecycle test. Build this after publishing the app. |

## Repository documents

In **Files**, choose a Markdown or HTML file to preview it. **View source** opens the editor.
**Preview** includes unsaved edits. **Copy file contents** copies the source with its original
line-ending convention. For files in the active comparison, **Show file changes** opens the
corresponding review. Switch files using the tabs above the path. With two or more tabs, the
**Find open files** button lists all open files and searches the full paths, with unsaved files first.
Press Enter to open a single matching result.
Each tab remembers whether you were looking at its preview or source.

You can edit multiple files independently. There is no fixed limit on the number of tabs or drafts.
Windows protects an edited file before you leave its tab. GAIA checks the file again when you return.
Saving one file leaves the others untouched. A changed revision requires a manual decision.
Resolve or discard an active merge before switching files. If the server does not support protected
drafts, the checkout is stale or Windows cannot protect a draft, save or discard the edit first.
Disconnecting clears drafts for every task under the same server and account.

The shared document service converts Markdown with Markdig and parses static HTML with AngleSharp.
It recognizes `.md`, `.markdown`, `.mdown`, `.mkd` and `.mdx` files. MDX previews show the Markdown
content with JSX as plain text. Components, imports and expressions do not run.
The viewer reuses one private WebView2 within the workspace. Switching files cancels pending
preview work. Leaving the workspace releases the viewer. Markdown follows the app theme,
with keyboard-scrollable tables and code blocks. Follow a heading or HTML fragment in place
or select a relative link such as `report.html#results` to open that section in a workspace tab.
Script execution, network resources, external navigation, forms, permissions and host access are
disabled. HTML can include inline styles and up to four relative CSS files totaling 256 KiB from
the same checkout. A relative file link requests a new authorized file read. Interactive applications
need a separate approved browser session. If WebView2 is unavailable, choose **View source**.

## Check status

The task shows results for its saved revision. **Checks passed** means every recorded check passed. **Checks failed** means at least one recorded check failed. Choose **View check output** to see failures first. **Checks incomplete** means at least one check lacks a final result and none reported failure. **No test results** means the revision has no recorded checks. Choose **Run checks** when available. GitHub checks for a pushed commit and an incomplete diff are reported separately.

## Managed workspaces

The following tools appear for paired, interactive managed reviews when the server grants the corresponding capability.

- In **Review**, choose **Revision range** to compare the base, checkpoints, commit or current review. Pick different **From** and **To** revisions and choose **Compare**. The comparison is read-only.
- In **Files**, open a text file and choose **Merge…**. For a conflict, the preview starts with the conflicting sections and their line numbers. Choose **Auto merge · Full file** for context or inspect the current file, incoming file or common base. **Use in editor** opens the whole selected version without writing to the server. Resolve the marked conflicts, review the result and choose **Save merge**. Saving checks the task version, current file revision and source branch tip. If the source changes, copy your draft before refreshing and comparing again.
- In **Terminal**, choose **Extensions…** and inspect the approved image and command before choosing **Run extension**. The result belongs to that snapshot. Browser reports can include the viewport, content width, horizontal overflow, missing alt text and a JPEG capture. Treat output as untrusted.
- For supported runtimes, open **Debugger** in the terminal. Local Agent targets can offer a **Debugger** tab with no shell input. See the isolated debugging instructions below.
- On a clean, unpublished managed task branch, choose **Preview rebase**. Check the current head, old base and source tip. For each conflict, **Task** keeps the replayed commit and **Target** keeps the upstream version so far. One choice covers all paths in that conflict and may remove files. **Check choices** carries your decisions through additional conflict rounds. Review the complete list before choosing **Apply rebase**. Cancel to leave the task branch untouched. Verify the new revision and rerun checks before publishing.

**Routines** shows the prerequisite ID and latest passing status. You can inspect recent runs while waiting for a prerequisite to pass. Reopen the dialog to fetch updated status.

## Debug a Windows app on this PC

Open **Debug a local Windows app** on the connection screen or choose the play icon on the title bar. Pairing is optional. This window runs independently from the managed workspace. It never sends its source, local values or output to a coding agent.

1. Build a trusted unpackaged WinUI 3 application for x64. Use Debug for predictable stepping. Release builds can optimize lines or variables away. The project directory must contain a single C# project with `UseWinUI` enabled, the build under `bin`, matching portable symbols with SHA-256 source checksums, and the original source files.
2. Download [Samsung NetCoreDbg 3.2.0-1092](https://github.com/Samsung/netcoredbg/releases/tag/3.2.0-1092) and keep the Windows x64 ZIP intact. Choose **Adapter ZIP**. GAIA checks the entire archive against the pinned release digest before each use. The adapter is optional and is not bundled or placed on PATH.
3. Choose the app's compiled `.exe`. Choose a C# file and click executable lines to request breakpoints. The marker indicates a request. The debugger reports where it actually paused. The source must still match the build.
4. Choose **Start debugging** and verify the path before approving. Alternatively choose **Run first**, approve launching the app, and later choose **Attach debugger**. Only that running instance can be attached. No process browser, external PID, remote attach, or shell input is provided.
5. Inspect frames, local values and expandable objects. Continue or step through the code. **Stop** ends an app launched under the debugger. **Detach** leaves an independently started app running.

**Trust boundary.** Local apps run with your Windows account's file and network access. Only run a build and dependencies you trust. The local debugger uses private standard streams. A managed workspace and an approved Local Agent debugger still use isolated snapshots.

## Isolated debugging

1. Open a managed shell, then choose **Debugger**. On approved Local Agent targets with debugger access, open **Debugger → Open debugger** instead. A local debugger lease grants no terminal input. The adapter list and run or test modes come from the host. A server advertising only the original debugger flag offers Python and Node.js.
2. Choose an available adapter and enter the relative path of its entry point. Examples include `demo.py`, `Program.cs` and `App.tsx`. Enter up to 64 distinct breakpoint lines separated by commas. Use **Breakpoint file** to set initial breakpoints in a different file, such as launching `index.html` and pausing in `src/App.tsx`. Conditional adapters accept simple comparisons such as `count > 2`. Separate comparisons with semicolons, leaving an empty item for an unconditional line.
3. **Save setup** remembers the runtime, mode, entry point and lines for this server and task. The app protects this file with Windows user data protection. It never automatically executes a saved setup. Select **Start debugging** to run it.
4. Inspect **Variables** and **Call stack** while paused. Choose an object to expand it, switch frames and threads, and watch variable paths such as `user.name`. Enter a watched path again to remove it. Use **Breakpoints** to update or clear points in a selected file, or enable pausing on exceptions when available.
5. For Chromium, capture the current frame. Continue execution to enable clicks, then select a point in the preview. The client translates it to the isolated browser viewport. All controls depend on advertised capabilities.
6. **Stop** ends the program. Ending the lease discards the isolated snapshot. Reconnect to inspect state after a lost response. The app never resends an uncertain debugger operation.

The shield beside the model menu opens **Permissions**. Isolated debugging shares variables, output and page text with the model. It starts off. **This turn** clears after sending, changing repositories or receiving a new task version. Paired servers can also offer **Session**. Browser evidence returned by the server appears beneath the summary with its revision.

**Ask when required** is the default. The server lists the specific tools covered by **Auto** for the selected target. If the list includes `code_workspace`, Auto allows file edits and checks in this task’s checkout without asking again. Auto cannot skip mandatory approvals or authorize publishing.

A session grant applies when you send your next manual message. Queued messages use saved session permissions. A linked handoff sends no grants. A colored dot on the shield indicates a saved or selected grant. Choose **Revoke session permissions** to clear both grants immediately, including during a run. Existing approval requests still require a decision.

When the server requires a tool decision, expand **Review tool** or **Review all tools**. Read the proposed actions, then choose **Approve once** or **Reject**. The decision applies to that specific request. Questions and debugger permission are independent. If a different device already responded, the app reloads the task. A lost response requires a refresh before any further action.

## Linked tasks

Choose **Linked tasks** in the sidebar of a paired workspace with project support. Select two active tasks, optionally in the same Code project. An archived task becomes eligible when a newer session version appears. Each card shows the task, repository, host, branch, model and saved review. Expand the last agent summary, changed files or individual check output. For long output, the card shows the last 8,000 characters. Narrow windows stack the two cards.

Choose **Rerun checks** on either eligible review or **Rerun both checks** to submit two independent requests. A declined or stale task does not cancel a successful peer. If the server reply is lost, **Retry request** reuses only that task’s original request ID and inputs. **Refresh** rereads both tasks without running anything. Leaving the comparison discards unconfirmed retry requests after a warning.

When the workspace supports saved checks, **Rerun both checks** saves the latest pair on the server before sending either request. **Open last check pair** loads the reviews without running them. **Resume pending checks** reuses the saved request IDs for reviews that still match the saved versions and revisions. **Forget pair** removes the saved pairing without cancelling runs or changing tasks. Handoff drafts are never saved with the pair.

For a larger set, expand **Check a group of tasks** and select 2–8 active reviews. **Run selected checks** saves a separate group on the server before sending requests two at a time. **Refresh results** only reads the latest reviews. **Resume unchanged checks** reuses the original request IDs for matching versions and revisions. **Forget group** clears the saved references and leaves running tasks alone. An accepted request means GAIA received it. Open the task or refresh results to find out whether its tests passed.

Choose **Prepare handoff here** on the destination. Instructions start blank. You can insert the other reviewed task’s last summary, edit it and select an allowed model. Check for private details before choosing **Send handoff**. Only your approved instructions go to the destination agent. A new turn can edit files and run checks. Local destinations require a current worktree check. Automated routines, interrupted tasks and tasks with a queued prompt cannot receive a handoff. Save or discard unsaved file edits before opening the comparison.

## Local build

Set `GAIA_SMOKE_STOP=1` to invoke the native Stop button against the local HTTP fixture. It checks attempt targeting, recovery after a successful stop with a lost response, an interrupted status read, and a replacement run that must stay active. It also checks the chat and workspace at eight window sizes. Use a separate invocation with `GAIA_SMOKE_ENDPOINT`, `GAIA_SMOKE_PIPE` and `GAIA_SMOKE_STOP_SESSION` only to stop a designated disposable loopback task. This mode sends a real stop request and confirms the same attempt with a fresh read. Never supply production data.

Set `GAIA_SMOKE_QUESTIONS=1` to verify the question card in narrow, short and wide WinUI windows with an isolated local fixture. The run checks long prompts, long identifiers and suggestions, reply focus, approval switching and draft handling. It saves `question-layout.txt` and `question-*.png` beside the smoke executable.

Set `GAIA_SMOKE_SCALE=history` with no pairing variables to check a synthetic 100,000-turn session offscreen. It measures paging, checks the scroll anchor and verifies that a new turn preserves overlapping messages. The run also covers call history and workspace tabs. The full `GAIA_SMOKE_SCALE=1` mode additionally exercises the desktop tray.

Set `GAIA_SMOKE_FOLLOWUP=1` to test prompt reuse and reply quotes on earlier and latest messages. It checks the draft, caret, disabled and queued states, length limit and task changes using a local test session. It also sends guidance to an active attempt with a full queue and reuses an undelivered instruction.

Set `GAIA_SMOKE_CHECKS=1` to exercise all four test statuses, failure output navigation and the transition to a new revision without results. A loopback HTTP fixture covers questions, a lost answer receipt, queued follow-ups, stopping, activity, reasoning summaries, current and earlier run details, compaction markers, renaming and moving sessions. A short-lived renewable pairing exercises grouped steps, on-demand diffs and output, copy controls, file navigation and context usage after the original expiry. It also verifies per-model reasoning controls, explicit resets and draft restoration on reconnect. It needs no external credentials or server. This writes `checks-failed.png`, `checks-missing.png`, `question-*.png`, `activity-*.png` and `effort-*.png` beside the smoke executable.

The same test opens, refreshes and collapses a 144-entry activity timeline 16 times. It checks chevrons, accessibility states and row release on collapse. `activity-memory.csv` records process private bytes, managed bytes, handle counts and items still bound to the collapsed timeline every four cycles. Use these samples to investigate changes across comparable runs. They cannot establish that every object was collected.

For the managed workspace smoke test, set `GAIA_SMOKE_WORKSPACE=1` on a smoke build with no pairing variables. The app uses a short-lived loopback fixture, synthetic files and shell responses. It records `workspace-range.png`, `workspace-merge.png`, `workspace-evidence.png`, `workspace-rebase.png`, `workspace-apply.png`, `workspace-debugger.png`, `workspace-narrow.png` and `workspace-local-debugger.png` beside the executable. To verify only read operations against a disposable loopback managed QA workspace, also set `GAIA_SMOKE_API`, `GAIA_SMOKE_PAIR`, `GAIA_SMOKE_ID` and `GAIA_SMOKE_FILE` for a task with two saved revisions, approved extensions and a known conflict. This second mode uses a one-time pairing, checks the merge preview, compares revisions and disconnects.

### Build from a fresh checkout

Install the .NET 10 Windows toolchain and PowerShell 7. Use the matching source from the companion `gaia-windows` branch `feature/gaia-code-pilot`. Run the following from the Code repository, adjusting the sibling checkout path. The helper packs the unpublished SDK, restores the solution, verifies the SDK used by the app and runs the tests. No Assistant installation or project reference is required.

```powershell
$app = 'src/GaiaCode.WinUI/GaiaCode.WinUI.csproj'
./eng/Build-Preview.ps1 -WindowsRepository ../gaia-windows
dotnet run --project $app --no-build
```

The app maps only `Gaia.Sdk` to the local `artifacts/sdk-feed` and uses NuGet.org for public dependencies. The default cache is under `artifacts/nuget-packages`. If you already have the exact trusted `4.12.0-pilot.42` package, put it in the local feed before opening `src/GaiaCode.sln`. Never replace the local package with a published Assistant SDK lacking the pilot contracts.

With a Debug build compiled using `-p:GaiaSmoke=true`, set `GAIA_SMOKE_VOICE=1` to exercise the speech UI against a private loopback fixture. It uses synthetic PCM input and silent WAV clips. No microphone, real account or provider is used. It checks multipart reading and cancellation, account settings, typed input, interruption, clip replay, task creation, reconnect, draft retention and teardown. It simulates device loss while listening and muted, an unavailable output, continued exchanges and explicit resumption. The executable writes `voice-*.png`, `voice-memory.csv` and `smoke.txt` beside the build. The memory file samples repeated calls to help identify regressions.

Use `GAIA_SMOKE_VOICE=simulated` to keep the Windows output device closed too. It reads the duration of each fixture WAV and simulates playback with a cancellable timer. It also interrupts the first read after a voice command creates a task and checks that the task opens once without repeating the command. The voice, history, question and follow-up fixtures keep their drafts and preferences beside the smoke executable.

For a separate provider test, leave `GAIA_SMOKE_VOICE` unset. Use a synthetic task on an isolated loopback server with `GAIA_SMOKE_ENDPOINT`, `GAIA_SMOKE_SESSION` and `GAIA_SMOKE_PIPE` as in the paired smoke test. Set `GAIA_SMOKE_VOICE_PROVIDER` to an advertised call model ID. This sends a fixed phrase as typed input when supported or speech synthesized by Windows for audio-only models. The request may incur provider charges. The test verifies both speakers’ transcripts, received audio, hang-up and WAV replay retrieval without opening the system microphone or speakers.

For the native control smoke test, run `dotnet build $app -p:GaiaSmoke=true`. This restores the smoke-only audio dependency and copies the synthetic calendar snapshot to the debug output. Start `GaiaCode.exe` under `src/GaiaCode.WinUI/bin/Debug/net10.0-windows10.0.22621.0/win-x64` and inspect the freshly written `smoke.txt` there. The test instantiates the actual window without activating it, selects the diff, summary and passing test output and closes the review. Rebuild without that flag for interactive use. Smoke builds cannot be published.

For an optional hardware check on a quiet test PC, set `GAIA_SMOKE_ACOUSTIC=default-devices` for a single smoke launch. This opens the default microphone and monitors the Windows output mix for about 1.25 seconds while playing one quiet 260 ms sweep. Both signals are measured in memory and discarded. The report distinguishes whether Windows rendered the sweep from whether the microphone picked it up. It never sends audio to a provider or changes volume or mute settings. Leave that variable unset for normal smoke runs.

Set `GAIA_SMOKE_TIMING=1` for two accelerated hours of PCM packet checks with a virtual clock. This also tests late input, interruption, playback drain, terminal HTTP failures and recovery cancellation. For an uninterrupted real-time loopback run, set `GAIA_SMOKE_ENDURANCE=605` for one launch. The value sets the test duration in seconds (5–1,800). The fixture posts synthetic PCM, simulates lost responses and sends silence to Windows output. Neither test uses a real microphone or a provider account. Check the new `smoke.txt` result and the endurance run's `endurance.txt` progress log.

For the recovery test, set `GAIA_SMOKE_RECOVERY=1` for the smoke process. The loopback fixture applies a debugger step, text and a click before returning HTTP 503. The test checks that reconnect retrieves the latest state and a fresh frame without duplicating input. It also exercises stale gestures and a second outage during recovery.

Set `GAIA_SMOKE_PATHS=1` for the snippet, file and diff clipboard checks. The local fixture intercepts clipboard writes, checks exact paths and content, and simulates a failed write and retry. It exercises multiple snippets, unfinished replies, folded and renamed files, tab switching and narrow layouts without changing your clipboard.

For a paired test on the disposable Field Notes browser fixture, set `GAIA_SMOKE_LIVE_APP=1`, `GAIA_SMOKE_LOST_CLICK=1` and `GAIA_SMOKE_CAPTURE=1`. The guest executes **Add item**. The test discards the result before it reaches the window, reconnects and checks that the same guest advanced exactly one more operation for a new capture. Compare `app-running.png`, `app-lost-reply.png` and `app-recovered.png` to confirm the count advanced from zero to one.

### Live debugger and branch fixtures

Run `./Tests/GaiaCode.Smoke/New-DebugSource.ps1` to create a fresh temporary Git repository. It has no remote. The files use stable line numbers for [the WinUI debugger matrix](Tests/GaiaCode.Smoke/Workbench.DebugMatrix.cs). Keep the Java package aligned with its directory and retain the Python test package markers. The optional debugger images run only on the lab backend.

The generator uses the .NET 10 SDK to build a test assembly with portable symbols mapped to the container source path. No precompiled executable is stored in this repository.

Use `GAIA_SMOKE_MATRIX=server/Server.csproj` for .NET Debug and Release on the same ASP.NET project. Both stop in the separate library at `lib/Data.cs:5`, switch between the two frames, continue to server startup, then stop. Release may optimize away locals. The test verifies the stack and checks that an unavailable watch stays distinct from a variable outside the selected scope.

To verify sidebar navigation with a real project, set `GAIA_SMOKE_SIDEBAR=1` alongside the matrix on a fresh, unorganized lab account. The harness creates a temporary Code project, checks the empty and populated states, verifies All sessions and Pinned while Projects is collapsed, scrolls a short sidebar, then removes the project.

For a layout regression check, use the lab setup below with `GAIA_SMOKE_MATRIX=extra/cpp/demo.cc`, `GAIA_SMOKE_RESPONSIVE=1` and `GAIA_SMOKE_CAPTURE=1`. While the debugger is paused, the harness resizes the window, exercises both split limits, opens each tab, checks pointer and keyboard access to Ask, and scrolls to Recent in a short window. Inspect `responsive.txt` and the `layout-*.png` files beside the executable.

Use an isolated Code QA backend at `http://127.0.0.1:24794/api/v1` with that repository registered as `example`, named `Windows smoke fixtures`, on branch `develop`. Enable managed interactive debugging and create an unchanged task with a passing check. The Windows smoke harness takes the loopback endpoint, disposable task ID and a per-run pipe name in `GAIA_SMOKE_ENDPOINT`, `GAIA_SMOKE_SESSION` and `GAIA_SMOKE_PIPE`. Send the one-use pairing code through that current-user pipe after launch. Never put credentials on a command line or in a fixture. Set `GAIA_SMOKE_MATRIX=1` for all cases, or provide comma-separated runtime IDs or exact fixture paths. Inspect the fresh `debug-matrix.txt` and `smoke.txt` beside the executable. Enable `GAIA_SMOKE_CAPTURE=1` for screenshots of synthetic data only.

The separate `GAIA_SMOKE_GITSTRESS=1` case rewrites an unpublished test branch. Use a fresh managed task for `gitqa` named `Git stress` with no destination and no existing commits on its task branch. Begin with `info.md` containing `initial`, a text `asset.bin`, and `docs/source.txt` starting with `First`. The lab fixture renames the file to `docs/task.txt` in the task index and `docs/incoming.txt` upstream. It makes a competing text edit in the task and commits a binary replacement upstream. The test verifies both conflicts, keeps the upstream binary and task path, and checks that a second commit survives replay. Use only a disposable repository for this test.

To verify encrypted drafts across process loss, run `./Tests/GaiaCode.Smoke/Test-DraftRestart.ps1 -Executable <path-to-smoke-GaiaCode.exe>` from the repository root. The script starts a disposable writer, terminates only that child after all 24 drafts are protected, then starts a reader under the same Windows account. The reader verifies each draft, rejects changed base revisions and removes the fixtures. No pairing or live repository is required.

Run `./Tests/GaiaCode.Smoke/New-DebugSource.ps1 -IncludePreviews` for a fresh collection of
example files. Use it as the `example` repository named `Windows smoke fixtures` in the disposable
Windows lab on loopback port 24794. Set `GAIA_SMOKE_PREVIEW=1` on the paired smoke build.
Add `GAIA_SMOKE_DOCUMENTS=1` for twelve simultaneous drafts, search by path, switching between
edited documents, previewing unsaved styling and an independent save and restore of
`docs/testing.md`. Run this check only against the disposable fixture described in
[the native document test](Tests/GaiaCode.Smoke/Workbench.Documents.cs).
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

To check for a Local Agent update, allow status access in the tray, open **Local Agent** in the client and enter the tray process ID. **Check for updates** appears only for authorized clients on a pinned build with a configured release folder. The tray owns verification, confirmation and installation.

### Test the native debugger

Build `Tests/WinUiProbe/WinUiProbe.csproj` in Debug and prepare the smoke build described above. Set `GAIA_SMOKE_WINUI=1` and `GAIA_NETCOREDBG_ZIP` to the downloaded archive path. Run the smoke executable on Windows. Only the fixed WinUiProbe fixture is launched. It renders a real WinUI window off screen with a dispatcher timer, requires no account, and closes automatically after 60 ticks. The smoke test checks cancellation, launch, attach, stepping, the computed value `42`, and the app's lifetime on detach. The output directory contains `native-ready.png`, `native-approval.png`, `native-paused.png`, `native-attach.png` and `smoke.txt`.

## Separate Windows installer

The x64 per-user **GAIA Code Preview** MSI uses its own upgrade code, installed-app record, installation directory and Start menu entry. Its allowlist excludes the Assistant, Local Agent and private settings. The MSI includes .NET 10, the Windows App SDK and localized WinUI resources. Use PowerShell 7 and the .NET 10 Windows SDK on the build computer. For local verification, publish to a fresh directory outside the source tree.

```powershell
$dir = [IO.Directory]::CreateTempSubdirectory('GAIA-Code-Publish-').FullName
dotnet publish src/GaiaCode.WinUI/GaiaCode.WinUI.csproj -c Release -o $dir
dotnet build Installer/GaiaCode.wixproj -t:Rebuild -c Release -p:CodeDirectory="$dir"
./Installer/Test-Package.ps1 -Published $dir
```

The script extracts the MSI without installing it, compares every shipped file to the publish directory, and opens all three WinUI windows without activating a window or connecting to a server. The install health check starts the WinUI views and verifies the assembly version before the Windows Installer transaction commits. Match the project Version and MSI ProductVersion. The package test checks the compiled per-user identity, version ranges, downgrade and rollback conditions, and health check sequence.

To compare two builds, preserve the earlier MSI and publish the candidate to a fresh directory. Use the same three-part candidate version for `dotnet publish -p:Version=...` and `dotnet build -p:ProductVersion=...`. Then run `./Installer/Test-Package.ps1 -Published $dir -PreviousPackage $earlierMsi` against the new package. The comparison requires an older baseline, a matching upgrade family and a distinct product code. It also verifies that the new executable rejects the old version at startup.

Before shipping, test an actual install, failed upgrade, rollback and removal on a clean disposable VM. WiX may report ICE91 because this package supports per-user installation only. Sign the executable before packaging and sign the final MSI before distribution. The local preview is unsigned.

Review Installer/Payload.wxi and Languages.wxi after dependency updates. WinUI ships two multilingual DLLs with long language lists and several modern language IDs that exceed the legacy MSI language table. Normalize-WinUI.ps1 marks those entries language-neutral in the unsigned installer before WiX validation. Every localized resource remains in its own Windows locale directory.

Use Windows Installed apps to remove **GAIA Code Preview** separately. This leaves the Local Agent, Assistant, repositories, grants and remote sessions in place. Disconnect and revoke any unwanted access first.

### Disposable installed lifecycle test

Use a Windows Sandbox host for this unsigned local preview. The preparation script only extracts packages, checks the executable probes and prepares a sandbox configuration. The installed test refuses to run outside a fresh Sandbox with its dedicated mappings. Do not run the intentionally invalid fixture as a standalone MSI.

Build separate baseline and candidate publish directories and MSIs as above, for example `0.2.0` and `0.2.1`. Use `-p:OutputPath` to keep the WiX builds separate. Create one additional test MSI with a higher installer version and the **baseline** publish directory. This forces the installed startup check to return 41 during the failed upgrade. For this example, set `$lab` to a local test folder containing the two earlier builds under `0.2.0` and `0.2.1`, each with `publish` and `msi` subdirectories.

```powershell
dotnet build Installer/GaiaCode.wixproj -c Release -t:Rebuild -p:ProductVersion=0.2.2 -p:CodeDirectory="$lab\0.2.0\publish" -p:OutputPath="$lab\rollback-fixture\msi"
./Installer/Test-LifecycleGuards.ps1
$msi = 'msi\GaiaCode-preview-x64.msi'
./Installer/New-LifecycleSandbox.ps1 -Destination $lab -Baseline "$lab\0.2.0\$msi" -BaselinePublished "$lab\0.2.0\publish" -Candidate "$lab\0.2.1\$msi" -CandidatePublished "$lab\0.2.1\publish" -RollbackFixture "$lab\rollback-fixture\$msi"
```

Open the generated `Code.wsb` once on the same host. Networking, clipboard sharing and GPU virtualization are disabled. Only the dedicated results folder is writable from the guest. The test installs the baseline, upgrades, attempts a downgrade, exercises rollback after a failed health check and removes Code. It checks registration, the Start menu entry, installed file hashes, native startup and synthetic sibling files. The English installer log must identify the expected failure for both negative steps. Look for `PASS` in `results\result.txt` before closing Sandbox. An absent result or preparation alone leaves the installed lifecycle unverified. Keep the local MSI logs private. The companion Local Agent lifecycle suite tests independent removal with the Code MSI installed. This separate Code test uses synthetic sibling files and does not certify a simultaneous Assistant install.

## Interrupted connections and work

The workbench retries read-only status checks with backoff while a task runs or the paired Local Agent is offline. A changed worktree still needs a new review. It never automatically repeats a command or publication action. Choose **Reconnect** and enter a fresh code for the same server. If another outage interrupts the read, repeat pairing. GAIA rechecks access to the task and file before showing saved edits.

### Recovering file edits on this PC

When the server supplies `draftScope`, the editor saves an encrypted local draft after a 300 ms pause in typing. Windows Data Protection binds the draft to the current Windows user. The hashed folder and file names under `%LOCALAPPDATA%\GAIA Code\Drafts` separate each server, account, task, repository target and file. Pairing credentials, terminal commands, messages and unsent new tasks are excluded. Keep your own copy of any unsent prompts before closing the window.

1. Choose **Keep draft** when closing an edited file with the workbench. After a restart, pair again and reopen that file in the original task.
2. Choose **Restore** to review changes in the editor, **Discard** to delete the local copy or **Later** to leave it for another visit. Saving to the repository always requires a separate action.
3. If the file revision, contents or source branch for a merge changed, you can copy the draft into a separate document for comparison. The editor will not apply it to the changed version.

Saving or discarding removes that draft. **Disconnect**, **Forget workspace** and a confirmed workspace access denial clear encrypted drafts for that account on this server. Drafts expire after seven days and are deleted when next read. Servers without an account scope do not support recovery after re-pairing or restart.

For an interrupted run on an authorized interactive host, choose **Inspect retained changes**. Review the diff and choose **Verify retained checkout**. This compares retained files against the review. Run checks again before approving a commit. If those actions are unavailable, verify the task with the host administrator. A previous publication outcome cannot be inferred from the files.

## Trusted distribution

For the protected Actions builds, approval steps and signing receipts see the
[Windows release runbook](eng/Signing/README.md).

Use the Framework release helper at
`apps/local-agent/installers/windows/Invoke-ArtifactSigning.ps1` and its
adjacent signing guide. For Public Trust, use the privacy settings in
`PublicTrustProfile.json`. Inspect the profile preview and run
`Test-SigningPrivacy.ps1` before signing. The helper rejects certificates that
contain a street address or postal code.
Before requesting a signature, run the guide's read-only
`Test-ArtifactSigningAccess.ps1` check with the release identity and
`-RequireReady`. It checks the profile privacy settings and signing permission
without changing Azure roles.
For release batches use the adjacent `Invoke-WindowsReleaseSigning.ps1`
with `-Product Code`, the staging directory and a reviewed SHA-256 manifest.
Use the Payload stage before packaging and the Installer stage after WiX.
Both default to a dry run. Keep the release login isolated from the build.
Sign the final unsigned first-party files in the
publish directory, including GaiaCode.exe, before WiX reads them. Keep
third-party signatures intact. Sign and verify the resulting MSI separately,
then calculate the distribution hash. Repeat install, upgrade and removal
tests on the signed package. Ordinary local builds stay unsigned.

Before the Sandbox rehearsal, run the Framework helper
`apps/local-agent/installers/windows/Test-SignedInstaller.ps1` with
`-Product Code -Package $msi -Publisher $publisher` for both versions.
It checks the MSI and the embedded GaiaCode.exe, GaiaCode.dll,
GaiaCode.Shared.dll and Gaia.Sdk.dll. Compare against the signed publish
directories. Never sign or distribute the intentionally broken rollback MSI.
