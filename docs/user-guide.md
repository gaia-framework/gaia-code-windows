# Using GAIA Code for Windows

Start with [desktop pairing](#pair-your-desktop), [browser sharing](shared-browser.md) or [offline review](#offline-review). For account and connection issues, see [Interrupted connections and work](#interrupted-connections-and-work).

## Pair your desktop

1. On the web, open GAIA Assistant and choose **Code → Devices → Pair GAIA Code**. In Windows Assistant, choose **Code → Pair GAIA Code**.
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

### Find a session

**All sessions** shows one **Recent** list across projects. Pinned sessions stay in that list with a pin beside their title. Choose **Pinned** to see just pinned sessions, or choose a project to see its sessions. The selected project name stays visible when you collapse **Projects**.

Search within the current view by title, project, repository, branch, host, model or status. Search for **Completed** to find finished tasks. For similar titles in one repository, a short branch or session reference replaces the time. Hover over a row for its full details. Type `#` followed by part of a session ID to find it. Clearing search restores the current project and status filter without closing the conversation.

- **Active** shows queued, running and stopping tasks.
- **Needs you** shows questions, approvals and blocked tasks. A session with multiple requests appears once.
- Select the same filter again to clear it. **Archived** clears both filters. Choose **Restore** to return an archived session to the main list. A new version on another device also brings it back. The Assistant session picker still includes archived tasks.

While the pane is open and the window has focus, GAIA Code checks the status of other running tasks without opening their conversations. Rows stay in place during background updates. Choose **Refresh** to restore recent order or discover sessions started elsewhere.

### Organize projects

Use **+** next to **Projects** to create a project. Select a project to pin, rename or remove it. Pinning a project moves it up the project list. It leaves the pins on individual sessions unchanged. Right-click a session to pin or move it, or use the buttons above its conversation. Removing a project keeps its sessions available.

When you start a session with a project selected, its destination appears above the repository picker. Starting a session and assigning its project are separate requests. If the assignment cannot be confirmed, look in **All sessions** before retrying the move.

The workspace panel supports a split or expanded view. Narrow windows keep the conversation visible until you open a tool. Close the panel to return to the conversation and use **Open workspace** to reopen it.

The **Changes** tab shows a single line number for each row in a unified diff. Removed lines (−) use the old number. Added (+) and unchanged lines use the new number. Switch to a split comparison to see both sides of a modified file. Expand or collapse each file or the whole list. Depending on the server, compare the branch, last turn, uncommitted, unstaged, staged or committed changes. Older sessions can lack a last-turn comparison.

On interactive targets the unstaged and staged views allow staging or unstaging a file. For a complete text diff of a modified file, supported servers also offer **Stage hunk** and **Unstage hunk** on each range. The server checks the selected file and range against the exact revisions you viewed. Refresh the comparison after a conflict. Commit applies to the entire reviewed revision. If only some changes are staged, stage the rest or unstage everything before committing. The **Ask** tab opens a separate read-only discussion where supported.

The **Files** and **Terminal** tabs require a reviewable session and an interactive grant. File saves bind the session version and the original file digest. Copy unsaved edits before reloading a conflict. Closing a window leaves background agent tasks running.

Use **Copy path** beside the open file tabs or on a file header in **Changes** to copy a repository-relative path. A check mark confirms the copy. Renamed files use their new path. The separate **Copy file contents** button includes unsaved changes. Both commands opt out of clipboard history and device sync.

In a reply, **Copy code** copies one complete fenced snippet, preserving indentation and internal line endings. It omits the fences and the line break that introduces the closing fence. **Copy response** still copies the complete Markdown answer. An unfinished snippet remains plain text until its closing fence arrives.

### Share a browser

In a paired task, choose **+** in the workspace pane and select **Browser**. Choose a saved app or a destination offered by your server. **Give control** lets the coding agent inspect and interact with that page. **Take over** returns input to you. See [Browser sharing](shared-browser.md) to set up Chrome without the Store, ask for an open tab in plain English, use `@chrome` or share tabs manually.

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

On supported servers the sidebar marks sessions with an open question. Long questions and suggestions wrap within the conversation. Scroll to read the full question or use **Go to reply** (the down arrow) to reach the answer field. Each new question opens at the first line.

For a single question, **Skip** and **Send reply** sit at the right end of the full-width reply field. Select a suggestion to fill the field or type your own answer. Choose **Send reply** or press **Ctrl+Enter** to send it. The note below the field explains when your answer starts a follow-up. **Skip** dismisses the question without starting another turn.

GAIA can keep working while you reply. Your draft stays with the same session and question through status updates. After an interrupted submission, refresh to check whether it went through before trying again.

When the agent asks several questions together, use the arrows beside **1 of 3** to review each one. Every question keeps its own draft. **Next** finds the next unanswered question. **Skip** applies to just that question and **Undo skip** restores its text. Once each item has an answer or an explicit skip, choose **Review**. Select any row to revise the reply or undo a skip. **Submit all** sends the group together.

With the question focused, use **Ctrl+Page Up** or **Ctrl+Page Down** to move between questions. In a reply, **Ctrl+Enter** advances to the next unanswered question or opens the review. **Escape** returns from review to the editor. None of these shortcuts submits a group.

During a call, open **Voice commands** in the call bar. Say “Code answer” followed by a reply, or “Code skip question” to move on. Say “Code previous question” or “Code next question” to navigate. Use “Code review answers” before “Code submit answers”. When you have also edited a reply on this PC, the microphone row lets you choose the voice draft instead. Review on screen and use **Submit all** to include your local edits. A spoken submission only sends drafts held by the server.

Select the call status at the top to read the transcript. On short windows, this folds the question into a button so you have room to read. Select the question or **Review answers** to return to the same draft. A pending tool decision still has its own **View approval** button.

On servers with an account scope, Windows encrypts unsent group replies on this PC and restores them when you reopen the same pending group. Submission and disconnection clear these drafts. They expire after seven days. Servers without an account scope keep local edits only in the paired window.

When both a question and a tool request are pending, use **View question** and **View approval** to switch between them. Answering a question leaves the tool decision to you. Returning to the approval always requires opening the review again.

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

To check for a Local Agent update, allow status access in the tray, open **Local Agent** in the client and enter the tray process ID. **Check for updates** appears only for authorized clients on a pinned build with a configured release folder. The tray owns verification, confirmation and installation.

## Offline review

Choose **Review a snapshot** on the connection screen or **Review a snapshot offline** in workspace tools. You can inspect a previously saved session without pairing.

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

## Interrupted connections and work

The workbench retries read-only status checks with backoff while a task runs or the paired Local Agent is offline. A changed worktree still needs a new review. It never automatically repeats a command or publication action. Choose **Reconnect** and enter a fresh code for the same server. If another outage interrupts the read, repeat pairing. GAIA rechecks access to the task and file before showing saved edits.

### Recovering file edits on this PC

When the server supplies `draftScope`, the editor saves an encrypted local draft after a 300 ms pause in typing. Windows Data Protection binds the draft to the current Windows user. The hashed folder and file names under `%LOCALAPPDATA%\GAIA Code\Drafts` separate each server, account, task, repository target and file. Pairing credentials, terminal commands, messages and unsent new tasks are excluded. Keep your own copy of any unsent prompts before closing the window.

1. Choose **Keep draft** when closing an edited file with the workbench. After a restart, pair again and reopen that file in the original task.
2. Choose **Restore** to review changes in the editor, **Discard** to delete the local copy or **Later** to leave it for another visit. Saving to the repository always requires a separate action.
3. If the file revision, contents or source branch for a merge changed, you can copy the draft into a separate document for comparison. The editor will not apply it to the changed version.

Saving or discarding removes that draft. **Disconnect**, **Forget workspace** and a confirmed workspace access denial clear encrypted drafts for that account on this server. Drafts expire after seven days and are deleted when next read. Servers without an account scope do not support recovery after re-pairing or restart.

For an interrupted run on an authorized interactive host, choose **Inspect retained changes**. Review the diff and choose **Verify retained checkout**. This compares retained files against the review. Run checks again before approving a commit. If those actions are unavailable, verify the task with the host administrator. A previous publication outcome cannot be inferred from the files.
