# Windows architecture

Open [GaiaCode.sln](../src/GaiaCode.sln) with the .NET 10 and WinUI 3 toolchain. The executable and unit tests share one platform-independent library. The Local Agent has its own installation and lifetime.

| Change | Where it belongs |
| --- | --- |
| Startup, window lifetime, keyboard or focus | [WinUI](../src/GaiaCode.WinUI) |
| Live or offline window | [Views](../src/GaiaCode.WinUI/Views) |
| Reusable UI, diff rendering or input | [Controls](../src/GaiaCode.WinUI/Controls) |
| Windows audio device and clip playback | [WindowsVoiceAudio](../src/GaiaCode.WinUI/Services/Audio/WindowsVoiceAudio.cs) |
| Observable state and projections | [Shared view models](../src/GaiaCode.Shared/ViewModels) |
| Snapshot validation, retry or local grants | [Shared services](../src/GaiaCode.Shared/Services) |
| Pure types and source pagination | [Shared models](../src/GaiaCode.Shared/Models) |
| Contract, state and migration tests | [Unit tests](../src/GaiaCode.Tests) |
| Native startup and view tests | [Smoke sources](../Tests/GaiaCode.Smoke) |

## Failure recovery and session counts

The workbench uses Gaia.Sdk 4.13.0. Roll out the additive server contract
first, then its Windows SDK source, then the paired client. No package
publication is needed to build this revision. Older clients can still
derive different attention counts until they upgrade.

The SDK merges session pages by ID. Navigator also resolves duplicates at
the view boundary, preserving first appearance and keeping the newest
version. It applies the current project, pin and search once. A matching
assignment archive marker excludes an inactive session only for the
marked version. The project collection version governs writes independently.
SessionResults supplies nonarchived totals, status filters and a separate
restorable archive before any conversation grouping. An initial read of
the organization must succeed when supported. A transient failure offers
a retry without exposing unverified rows.

With `failureRecovery`, an acknowledgment writes the exact failure ID to
the personal organization. It cannot silence a question, approval or
blocker. Check-only retry binds a request ID to the current task, version,
failure and revision. A lost response requires refresh. The client never
replays a prompt or retries a side effect automatically. Existing review
reruns, local freshness checks and publication gates remain separate.
For a local retry with worktree status available, the client compares the
checkout with the saved revision again before sending the request. The
comparison grants no interactive editing, terminal or publication access.

## Feature boundaries

Keep related controls and their XAML together by feature. The workbench window owns lifecycle and dispatch. Its [partial classes](../src/GaiaCode.WinUI/Views/Workbench) group interaction code by feature and share the window namespace. Folder names follow ownership within each layer. They do not require a new XAML prefix for each control.

In the shared project, use models for data, view models for interactive state and projections, and services for storage or communication with the SDK. Keep the layer namespaces `GaiaCode.Models` and `GaiaCode.ViewModels` stable when splitting a feature into smaller folders. Place a test beside other cases for the same feature in the unit or smoke project.

Group related behavior by feature. For example, [conversation history](../src/GaiaCode.Shared/ViewModels/Conversation/History) owns turn paging and [run activity](../src/GaiaCode.Shared/ViewModels/Conversation/Activity) owns progress, tool details and context display. Small display records stay beside the view model that uses them. A separate `Types` folder adds little when those records have just one consumer.

Shared models and services should be usable without referencing view models. For example, [SteeringRequest](../src/GaiaCode.Shared/Models/Conversation/SteeringRequest.cs) identifies a retry and checks its receipt. [SteeringMessage](../src/GaiaCode.Shared/ViewModels/Conversation/SteeringMessage.cs) turns delivery state into labels and reuse actions.

When moving a XAML control, mirror its compiled XBF path in the [installer](../Installer/Package.wxs). Run [package verification](../eng/Test-PreviewPackage.ps1) against the release build to compare the extracted MSI with the published layout. Smoke builds recursively include [native checks](../Tests/GaiaCode.Smoke) only when `GaiaSmoke=true` and cannot be published.

## Trusted device lifetime

The local SDK build uses one WinUI activation owner. Later launches bring that
window forward. If Windows cannot coordinate activation, a separate window
offers temporary access only. The app stores one registration per Windows
user and checks its exact endpoint, registration ID, server-provided draft
scope and current task membership before restoring saved content.

`WindowsDeviceKey` creates a non-exportable user key with the platform
provider first, falling back to Windows software key storage. `DeviceStore`
writes protected registration metadata and an independent revocation receipt
using the local Windows user's data protection provider. A pending request
requires a matching code in Assistant. A fresh challenge signs the exact
server request before each new in-memory bearer. Closing disposes interactive
resources. Explicit sign-out deletes the key and sends the removal receipt.
Recovery reads snapshots and leaves pending workspace operations untouched.

## Conversation and workspace lifetime

`ConversationWindow` keeps the active turn separate from up to three pages of
earlier turns. Session responses carry a tail with an absolute offset and total.
`Workbench.History` requests adjacent 40-turn pages or seeks directly to an
absolute turn. Older servers supply their complete history, which is sliced
before building row models. A virtualizing WinUI `ItemsRepeater` anchors the
visible messages while rows enter and leave the window. Incoming turns retain
unchanged rows by absolute position, including their expanded run details. Reads are cancelled
on session changes. Reply playback always uses the absolute turn index.

`WorkspaceTabs` owns one header per available tool. Adding a tab selects an
existing instance when possible. Closing a tab does not own the lifetime of
the underlying terminal, editor or previews. Capabilities are rechecked when
the workbench renders. Saved call history is grouped behind a single expander.
The server's previous-page cursor loads up to 80 messages. Forward navigation
keeps cursors instead of retaining every transcript.

`Workbench.Tray` creates the native tray host only after the window is ready.
Normal close behavior is the default. Hiding requires a live icon and ends
speech immediately. Explicit quit follows the regular draft and connection
cleanup path, disposes an open debugger and removes the icon. The tray choice
is stored separately from account-specific audio preferences.

## Grouped clarifications

[QuestionGroup](../src/GaiaCode.Shared/ViewModels/Conversation/QuestionGroup.cs) keeps each local edit and skip distinct from a draft returned during a call. The workbench compares voice drafts even at the same task version. It follows the first unresolved item until the user navigates or edits. Review shows all replies and lets the user edit each row. An explicit **Submit all** sends the complete ordered group in a single SDK request. After spoken submission, the workbench reconciles the original turn's new clarification records even when a different tool request is pending. The single-question path and the tool approval path remain independent.

[Workbench.QuestionDrafts](../src/GaiaCode.WinUI/Views/Workbench/Requests/Workbench.QuestionDrafts.cs) uses the account-scoped Windows draft store. It saves the selected position alongside local edits, and restores them only after an authorized task read and an exact match on the pending group ID and the ordered question IDs and text. Voice-only drafts stay with the server. Older servers without a scope use the paired window's memory.

## Speech and calls

`ReplyText` renders assistant paragraphs, inline emphasis, inline code and fenced code as selectable WinUI text using the existing Markdig parser. Large or complex replies fall back to selectable source. Simple lists and inline links use native text elements. A canonical GitHub pull request opens directly only when its label matches the repository and number. Other supported HTTPS links use [ReplyLink](../src/GaiaCode.Shared/Services/Conversation/ReplyLink.cs) and require confirmation of the destination. Unverified pull requests, unsupported URLs, images and HTML stay inert. This view never creates a WebView or supplies its formatted text to the server. Copy uses the original answer and read aloud identifies the original saved turn.

`Workbench.Speech` scopes UI state and preferences to one pairing. The optional speech catalog loads independently of session history. `SpeechSettings` resolves model and voice choices against that catalog. The preference store uses a hashed server and account key and writes only theme and selection IDs. `ReplyActions` identifies the original history index for each saved answer, and `ClipPlayback` owns one cancellable stream at a time. The SDK reads a single audio part from the server on demand.

`VoiceCallViewModel` controls a single sequential stream of 24 kHz mono PCM, typed input, polls and transcript updates. A transport interruption can retry the same exchange with its original sequence number. The UI does not retry task commands as new requests. New calls bind to their first assigned task ID. A changed ID ends the call.

The Windows adapter drains pending input up to the SDK limit of 24,000 bytes per exchange. [MicrophoneBuffer](../src/GaiaCode.WinUI/Services/Audio/MicrophoneBuffer.cs) holds up to 20 seconds during stalls and sends at most half a second at a time. Muting releases capture and clears unsent samples. Playback buffers the start of each reply and restarts that delay after an underrun. Interrupted output is discarded. On a normal remote close, the adapter lets the last queued samples play before releasing the device.

The call strip stays above the conversation or expanded workspace. `VoicePanel` lives between conversation output and review controls, leaving activity, questions, approvals and drafts available. As soon as a spoken request creates a session, the workbench opens that session and follows its task updates. If the first read is interrupted, the regular poll retries the read for the assigned session ID. Leaving the panel clears the pending read.

`CallTranscript` groups saved entries by opaque call ID. A recording can arrive after other task updates. Within the same call and user turn, matching speech within 30 seconds shares the exact status text, original timestamp and playback ID. Unrelated speech ends the search. For older servers without call IDs only adjacent entries can match. The original messages are kept so late user transcripts can split a previously matched pair.

Both conversation answers and saved call lines use `ReplyActions`. Copy is available throughout the call. Once the call ends, the speaker plays the original clip by session and message ID. It never requests generated speech for a transcript. Rebinding a row, collapsing the transcript, leaving a task and starting a call stop active playback. A failed history read offers a retry without reopening the microphone.

## Following an operation

1. A window receives a user action. Its partial classes split one WinUI window by feature. Keep view events, file pickers and dispatch to the UI thread in the window.
2. Use the shared library for decisions that can run without a window. Bind view state to the workbench or offline review model. Avoid duplicating session state across controls.
3. Use the Code operations in Gaia.Sdk for authenticated server traffic. Keep the SDK independent of WinUI. Local grants require separate host approval. An offline review never acquires a writer.
4. Reconcile a server response against its task and revision before showing results. Read recovery may retry a fetch. Never silently repeat a terminal command, push or other write after a lost reply.

## Task branches and GitHub publication

[CheckoutSettings](../src/GaiaCode.Shared/ViewModels/Composer/CheckoutSettings.cs) validates each new task against the selected target’s advertised permission modes, starting branches and related repositories. An omitted `additionalTargetIds` uses the eligible group, while an explicit empty list selects only the primary repository. Reconnecting a draft clears full access. The Local Agent and backend independently enforce host grants.

The sidebar groups items by `parentTaskId` only when the visible result set contains the parent. The workspace panel reads `relatedTasks` from the current session and revalidates child links against a fresh authorized child session. Conversation Markdown only makes a GitHub PR URL clickable when the entire visible label matches its owner, repository and PR number. The GitHub settings link is derived from the trusted Assistant origin and never forwards a token.

The new-session composer reads `customBranches` from the server. It sends a nonempty `branchName` only on creation, including under `newTask` for voice. Local Agent requests also carry the approved `expectedBase`. The selected name participates in the text submission’s retry identity and the in-memory reconnect draft. After creation the server’s session branch is authoritative.

[PublicationAction](../src/GaiaCode.Shared/ViewModels/Review/PublicationAction.cs) derives one next operation from the global actions, the paired session’s `githubActions`, saved checks and publication state. The SDK rejects operations against an incomplete or mismatched review. A successful push must match `commitSha` before a draft can be created. Each action has its own confirmation and sends the session version, review revision and request ID. Merge also sends the task branch typed by the user. Refresh after uncertain outcomes. The client does not store GitHub credentials.

## Model choice, permissions and run history

For a direct typed follow-up to a reviewed GitHub task, `githubHead` identifies the exact pushed commit when it still matches `commitSha`. This also works before creating a pull request. Queued messages, voice, delegated work and side chat omit this field. A matching commit is context for the server’s tools and does not authorize an operation.

[ModelMenu](../src/GaiaCode.WinUI/Controls/Composer/ModelMenu.xaml.cs) serves both the composer and linked handoffs. Its search narrows the displayed catalog independently of the chosen model. [ReasoningChoice](../src/GaiaCode.Shared/ViewModels/Composer/ReasoningChoice.cs) resolves the selected effort against the exact model’s supported levels.

[Workbench permissions](../src/GaiaCode.WinUI/Views/Workbench/Access/Workbench.Permissions.cs) uses paired capabilities and the current target to offer isolated debugging or eligible automatic tool approval. Stored permissions belong to the session. A changed target, session, version or tool list resets the editor to server state. Manual submits include the selected permissions in their retry identity. Queue requests and handoffs omit permission fields. Revoke submits only the displayed session version and both flags set to false. Pending tool approval remains a separate decision.

[RunActivityViewModel](../src/GaiaCode.Shared/ViewModels/Conversation/Activity/RunActivityViewModel.cs) keeps the server’s event order and groups consecutive tools. Public reasoning summaries remain collapsed unless opened. A refresh preserves disclosure only for the same run, sequence, time and text. The latest activity preview excludes summaries and compaction notices. Context percentages use the last request’s usable input capacity. Unknown or inconsistent budgets remain hidden.

## Managed review tools

[WorkspaceReview](../src/GaiaCode.Shared/Models/Review/WorkspaceReview.cs) builds ordered revision choices and recognizes the server’s conflict markers. [Workbench.ReviewTools](../src/GaiaCode.WinUI/Views/Workbench/Review/Workbench.ReviewTools.cs) reads previews and sends the chosen text to the existing editor. EditorDraftStore encrypts file drafts with Windows user protection and binds them to the server, account, repository target, task and path. Restore requires an authorized read, matching revision, content hash and unchanged source tip for merges. The SDK validates range endpoints, preview identity and the approved extension recipe for the paired target.

[BrowserEvidence](../src/GaiaCode.Shared/Models/Browser/BrowserEvidence.cs) interprets bounded reports for isolated guest files. The UI decodes embedded JPEGs in memory without navigating to the reported URL.

[DebuggerView](../src/GaiaCode.WinUI/Controls/Debugging/DebuggerView.xaml) consumes [DebuggerViewModel](../src/GaiaCode.Shared/ViewModels/Debugging/DebuggerViewModel.cs) on an active, DAP-enabled shell lease. The SDK sends typed debugger actions with the current sequence. Reads update the debugger snapshot without executing actions. The UI reads the reported state, frames and variables independently of the shell transcript. A lost reply disables input until the user reconnects.

Launch descriptors come from the current lease. The view model filters modes, paths and actions by adapter, and the SDK separately validates each typed request. The debugger-only Local Agent grant does not enable commands, managed Git operations or extensions. Debugger preferences are scoped to the paired endpoint and task. They are encrypted for the current user and restored without starting the program.

The composer requires explicit permission for model access to debugging. The choice can apply to one turn or, where supported, to the session. An opt-in is part of the retry identity and is excluded from queued request payloads. The [capture decoder](../src/GaiaCode.WinUI/Controls/Media/CaptureImage.cs) checks JPEG dimensions before decoding. The debugger, task evidence and browser extension share that decoder. A new session or revision clears previous evidence before new captures render.

[RebaseViewModel](../src/GaiaCode.Shared/ViewModels/Review/RebaseViewModel.cs) accumulates conflict decisions against one head, base and source tip. [Workbench.Rebase](../src/GaiaCode.WinUI/Views/Workbench/Review/Workbench.Rebase.cs) shows those decisions and asks for approval only after the server reports a ready preview. The SDK exposes separate preview, resolution and application operations.

## Build and test

The client pins the Gaia.Sdk release and its exact source commit. Use [Build-Preview.ps1](../eng/Build-Preview.ps1) with the matching checkout. It packs the stable version referenced by the shared library, then verifies that the binary used by the app matches the fresh SDK build. The [NuGet configuration](../src/NuGet.Config) scopes the local feed to that package ID. Use the [build commands](development.md) to restore with this feed and run both test layers. The smoke sources are conditional. A smoke build cannot be published.

## Linked tasks and workflows

[LinkedTasksViewModel](../src/GaiaCode.Shared/ViewModels/LinkedTasks/LinkedTasksViewModel.cs) owns the active pair, access checks and one pending request per task. [LinkedTasksClient](../src/GaiaCode.Shared/Services/LinkedTasks/LinkedTasksClient.cs) sends each request through the existing SDK action or follow-up operation. The SDK exposes optional routine metadata so the view model can reject automated destinations. [LinkedTasksView](../src/GaiaCode.WinUI/Controls/LinkedTasks/LinkedTasksView.xaml) owns responsive layout, focus and draft input. The host workbench suspends its normal polling while this comparison is active, enforces pairing expiry and refreshes after a write.

With `linkedChecks`, paired reruns first save both task IDs against the current organization version. Both returned snapshots must match the reviewed task versions and revisions before either action is sent. Resume rereads the saved pair and both tasks, reusing the original server request IDs only for matching reviews. Forget clears the pair using optimistic concurrency. Older peers keep independent in-memory request IDs.

With `checkBatches`, [check groups](../src/GaiaCode.Shared/ViewModels/LinkedTasks/LinkedTasksViewModel.CheckGroups.cs) save 2–8 task IDs, versions and revisions before sending checks. The SDK validates ordered receipts and distinct server-generated request IDs. The view model rechecks capabilities, target access and the saved group before dispatching each pair. Denial stops later pairs. Results refresh never sends a command. The two-task comparison and the saved group have separate request sets.

With `workflows`, [WorkflowPlan](../src/GaiaCode.Shared/ViewModels/Automation/WorkflowPlan.cs) restricts choices to approved catalog entries and earlier dependencies. [WorkflowView](../src/GaiaCode.WinUI/Controls/Automation/WorkflowView.xaml) lets the user review dependencies, start a plan, inspect tasks and cancel pending work. Only routine IDs, revisions and dependency IDs accompany the workflow request ID. The server owns execution and recovery. The WinUI app never queues offline launches or replays a start when reading status.

Keep MSI and updater qualification separate from application tests. Test both removal orders with the Agent and check that approved folders and retained work survive.

## Windows desktop debugging

[WindowsDebugger](../src/GaiaCode.WinUI/Views/WindowsDebug/WindowsDebugger.xaml) is a separate, unpaired native window. Its explicit confirmation is required for each launch and attach. [WindowsDebugViewModel](../src/GaiaCode.Shared/ViewModels/Debugging/WindowsDebugViewModel.cs) tracks source, breakpoints and the selected frame. [WindowsDebug services](../src/GaiaCode.Shared/Services/WindowsDebug) verify the optional archive, project ownership, PE and portable PDB identity, and each displayed source checksum. This identifies build artifacts and does not establish publisher trust.

At approval time the debugger reopens the executable, application DLL, portable symbols, runtime configuration, dependency manifest and compiled App.xaml. It holds these six inputs read-only, recomputes the selected fingerprint, and keeps the handles open through process creation or debugger configuration. The application and its other dependencies still require the user's trust.

The adapter runs from a fresh temporary directory with a limited inherited environment and uses the Debug Adapter Protocol over private standard streams. Disconnect waits for process exit and retries directory removal while Windows releases the executable. Event-driven shutdown and window closure await the same cleanup task. The window holds a process handle for the single app it starts in advance. Attach checks that handle, its liveness and the selected executable path. The UI exposes no PID input. The managed SDK, backend and model cannot issue desktop debugger commands. Installer payloads include the debugger window and omit the optional adapter, probe app and QA automation.
