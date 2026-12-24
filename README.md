# GAIA Code for Windows

[Architecture and contributor guide](ARCHITECTURE.md)

Native WinUI 3 pilot for x64. Connect to a GAIA backend with Code enabled or open a local review in a separate window.

## Pair your desktop

1. In GAIA Assistant open **Code preview** and choose **Pair GAIA Code**.
2. In the Windows app enter the API endpoint ending in `/api/v1` and the one-time code. Use HTTPS for remote endpoints. Plain HTTP is accepted only on loopback.
3. Choose a session or start one against a repository offered by the server. When multiple models are configured, the model picker starts on the server default. Follow-ups use the session model by default. On servers offering `turnModels` and multiple models, choose a different model beside the next message. A running task with an available slot can queue one follow-up. Refreshing keeps the draft and model choice. Historical turns display the model when available. Narrow windows use a collapsible session list.
4. Review the changes and checks. Add a comment, rerun checks or send a follow-up when available. Commit and push require separate confirmations and a server-advertised action. Push also requires a reviewed commit ID and a destination.
5. Choose **Disconnect** to revoke the session. A failed revocation is reported. The app keeps the Code token in memory only. Never enter an Assistant token or a model credential.

The navigation pane loads all available pages and groups sessions into Pinned, named projects and Recent. Filter by project, host, branch or repository. When available, **Archive** moves an inactive session into **Archived**. Choose **Restore** to return it to the main list. If the session changes on another device, its new version is active again. The Assistant session picker still includes archived tasks. When the backend offers projects, choose the menu beside the project filter to create, rename, pin or remove a grouping. Use the pin or move icon above the conversation to organize the current session. Removing a project leaves its sessions available.

The workspace panel supports a split or expanded view. In a narrow window, close the panel to return to the conversation and use **Open workspace** to reopen it. The **Review** tab shows old and new line numbers from Git hunks. Completely added or deleted files use a single column. Expand or collapse each file or the whole list. Depending on the server, compare the branch, last turn, uncommitted, unstaged, staged or committed changes. Older sessions can lack a last-turn comparison. On interactive targets the unstaged and staged views allow staging or unstaging a file. For a complete text diff of a modified file, supported servers also offer **Stage hunk** and **Unstage hunk** on each range. The server checks the selected file and range against the exact revisions you viewed. Refresh the comparison after a conflict. Commit applies to the entire reviewed revision. If only some changes are staged, stage the rest or unstage everything before committing. The **Ask** tab opens a separate read-only discussion where supported.

The **Files** and **Terminal** tabs require a reviewable session and an interactive grant. File saves bind the session version and the original file digest. Copy unsaved edits before reloading a conflict. Closing a window leaves background agent tasks running.

On targets advertising `shell`, choose **Terminal → Open shell**. The isolated snapshot has a five-minute lifetime and no network. The shell keeps its working directory and environment across lines. Enter sends one line. Ctrl+C interrupts when there's no selection in the input box. Use **Reconnect** after an interrupted connection. Input is never automatically repeated. **End shell** discards the copy. Use the editor for changes you intend to keep.

Managed targets without interactive shell support retain individually confirmed single commands in isolated containers with no network, bounded output and a 30-second limit.

The native shell panel polls the latest text every second while visible. It uses line input and does not emulate a full-screen terminal. **Check Local Agent status** on the connection screen works with the Windows Local Agent Preview tray. Check the app’s process ID and path in that tray and authorize status checks for five minutes. Enter the tray process ID in the app. This grants no operations on local files. Signed distribution, automatic migration, persistent startup and updates remain separate.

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

Use **Routines** in GAIA Assistant to schedule or cancel future runs. A schedule runs every 60 to 10,080 minutes for up to 30 runs. The paired app shows the next run in local time and the remaining count. Choose a row under **Recent runs** to review up to five previous sessions and their saved checks. Opening a run does not start another one.

For a pushed GitHub session, open **View GitHub checks** to read the checks for that exact commit when available. Reopen to refresh. Partial or unavailable reports do not confirm success. Local test results are shown separately.

## Browse large workspaces

Open **Files** to browse 250 paths at a time. Expand a folder to create its visible rows. Search accepts a case-insensitive substring of the full repository path, up to 512 characters. It searches beyond the current page. Each result shows the filename and parent path. Use the arrows to page through matches. Clearing the search returns to the first page.

Browsing does not replace an open file. Save or discard edits before choosing another file. If a cursor expires when the checkout changes, the list restarts from page one. Refresh and reconnect read the exact open path even when it is outside the first page, and the existing file revision check protects unsaved work. Older servers that return all paths are filtered and paged locally.

## Solution layout

Open [GaiaCode.sln](src/GaiaCode.sln) in Visual Studio and select **GaiaCode.WinUI** as the startup project.

| Location | Responsibility |
| --- | --- |
| [GaiaCode.WinUI](src/GaiaCode.WinUI) | App startup, window lifetime, WinUI resources, keyboard and pointer input, file pickers and dialogs. [Workbench](src/GaiaCode.WinUI/Views/Workbench) groups the live view with its feature handlers. [Offline](src/GaiaCode.WinUI/Views/Offline) holds the snapshot window. [Controls](src/GaiaCode.WinUI/Controls) contains the diff, line gutter and repository access controls. |
| [GaiaCode.Shared](src/GaiaCode.Shared) | Platform-independent models, snapshot validation, grant and retry logic, observable workbench and offline review view models. The views use compiled bindings to display conversation state, checks and snapshot sections. |
| [GaiaCode.Tests](src/GaiaCode.Tests) | xUnit tests against the same shared assembly used by WinUI. |
| [GaiaCode.Smoke](Tests/GaiaCode.Smoke) | Opt-in native smoke checks and a synthetic calendar fixture. The app links the smoke partial classes only when `GaiaSmoke=true`. |
| [Installer](Installer) | WiX packaging, extracted startup checks and the disposable guest lifecycle test. Build this after publishing the app. |

## Linked tasks

Choose **Linked tasks** in the sidebar of a paired workspace with project support. Select two active tasks, optionally in the same Code project. An archived task becomes eligible when a newer session version appears. Each card shows the task, repository, host, branch, model and saved review. Expand the last agent summary, changed files or individual check output. For long output, the card shows the last 8,000 characters. Narrow windows stack the two cards.

Choose **Rerun checks** on either eligible review or **Rerun both checks** to submit two independent requests. A declined or stale task does not cancel a successful peer. If the server reply is lost, **Retry request** reuses only that task’s original request ID and inputs. **Refresh** rereads both tasks without running anything. Leaving the comparison discards unconfirmed retry requests after a warning.

When the workspace supports saved checks, **Rerun both checks** saves the latest pair on the server before sending either request. **Open last check pair** loads the reviews without running them. **Resume pending checks** reuses the saved request IDs for reviews that still match the saved versions and revisions. **Forget pair** removes the saved pairing without cancelling runs or changing tasks. Handoff drafts are never saved with the pair.

Choose **Prepare handoff here** on the destination. Instructions start blank. You can insert the other reviewed task’s last summary, edit it and select an allowed model. Check for private details before choosing **Send handoff**. Only your approved instructions go to the destination agent. A new turn can edit files and run checks. Local destinations require a current worktree check. Automated routines, interrupted tasks and tasks with a queued prompt cannot receive a handoff. Save or discard unsaved file edits before opening the comparison.

## Local build

Build with the .NET 10 Windows toolchain and the local NuGet feed containing Gaia.Sdk 4.12.0-pilot.3. This prerelease is local and unpublished. The app uses no project references to Assistant.

```powershell
$app = 'src/GaiaCode.WinUI/GaiaCode.WinUI.csproj'
dotnet build src/GaiaCode.sln -p:RestoreAdditionalProjectSources=C:\path\to\local-feed
dotnet test src/GaiaCode.Tests/GaiaCode.Tests.csproj --no-build
dotnet run --project $app --no-build
```

For the native control smoke test, run `dotnet build $app --no-restore -p:GaiaSmoke=true`. This copies the synthetic calendar snapshot to the debug output. Start `GaiaCode.exe` under `src/GaiaCode.WinUI/bin/Debug/net10.0-windows10.0.22621.0/win-x64` and inspect the freshly written `smoke.txt` there. The test instantiates the actual window without activating it, selects the diff, summary and passing test output and closes the review. Rebuild without that flag for interactive use. Smoke builds cannot be published.

The smoke build can also pair with a disposable loopback QA server through `GAIA_SMOKE_ENDPOINT`, `GAIA_SMOKE_SESSION` and a fresh one-time `GAIA_SMOKE_PAIR`. The default live check reads the repository review and files, then disconnects. Separate flags `GAIA_SMOKE_WRITE=1`, `GAIA_SMOKE_COMMAND=1` and `GAIA_SMOKE_RERUN=1` exercise a reversible marker in `docs/testing.md`, `node --version` and a rerun. Only use write mode on an isolated test checkout. `GAIA_SMOKE_CAPTURE=1` writes PNGs of the offscreen window with review and file contents. Use sanitized QA material only. With capture enabled, `GAIA_SMOKE_GUTTERS=1` also displays a synthetic patch with new, deleted and modified files and `GAIA_SMOKE_GRANT_FORM=1` exercises both local access forms without granting access. Selecting a local review as the smoke target also reads the base and agent path. The test neither copies the path nor invokes a command.

On an unstaged local review that added `docs/local-guide.md` and edited `docs/testing.md` in a single turn, set `GAIA_SMOKE_LOCAL_SCOPES=1` to check that every applicable scope shows the expected two files and correct gutter counts. This check reads all six scopes without staging or editing.

For Linked tasks, set `GAIA_SMOKE_LINKED=1` on the smoke process. This uses two synthetic reviews, native WinUI controls and an isolated transport. It exercises model selection, summary insertion, editing, explicit submission, independent checks, a lost reply and reopening, resuming and forgetting a saved pair. Look for `linked-compare.png`, `linked-handoff.png`, `linked-recovery.png`, `linked-resume.png` and `linked-narrow.png` beside the executable. For a separate read-only comparison on a disposable paired QA workspace, use `GAIA_SMOKE_LINKED_READ=1` with the live pairing variables. It needs two active reviews.

Set `GAIA_SMOKE_SHELL=1` on the disposable interactive lab to verify directory changes, state across reconnect, interruption and explicit closure.

On a disposable review with only an unstaged edit in `docs/testing.md`, set `GAIA_SMOKE_V3=1` to exercise project management, pinning, filters, all six diff scopes, file folding, staging and unstaging and a read of the side discussion. The test restores the assignment and pin and removes its temporary project. Adding `GAIA_SMOKE_SIDE=1` sends one model question, verifies the changed path and checks that the session version is unchanged. The answer remains in the test discussion.

Set `GAIA_SMOKE_ARCHIVE=1` on a disposable, inactive and unarchived review to verify the native archive filter and restore the original state. This option sends no model requests.

To check for a Local Agent update, allow status access in the tray, open **Local Agent** in the client and enter the tray process ID. **Check for updates** appears only for authorized clients on a pinned build with a configured release folder. The tray owns verification, confirmation and installation.

## Separate Windows installer

The x64 per-user **GAIA Code Preview** MSI uses its own upgrade code, installed-app record, installation directory and Start menu entry. Its allowlist excludes the Assistant, Local Agent and private settings. The MSI includes .NET 10, the Windows App SDK and localized WinUI resources. Use PowerShell 7 and the .NET 10 Windows SDK on the build computer. For local verification, publish to a fresh directory outside the source tree.

```powershell
$dir = [IO.Directory]::CreateTempSubdirectory('GAIA-Code-Publish-').FullName
dotnet publish src/GaiaCode.WinUI/GaiaCode.WinUI.csproj -c Release -p:RestoreAdditionalProjectSources=C:\path\to\local-feed -o $dir
dotnet build Installer/GaiaCode.wixproj -t:Rebuild -c Release -p:CodeDirectory="$dir"
./Installer/Test-Package.ps1 -Published $dir
```

The script extracts the MSI without installing it, compares every shipped file to the publish directory, and opens both WinUI views without activating a window or connecting to a server. The install health check starts the WinUI views and verifies the assembly version before the Windows Installer transaction commits. Match the project Version and MSI ProductVersion. The package test checks the compiled per-user identity, version ranges, downgrade and rollback conditions, and health check sequence.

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

Open the generated `Code.wsb` once on the same host. Networking and clipboard sharing are disabled. Only the dedicated results folder is writable from the guest. The test installs the baseline, upgrades, attempts a downgrade, exercises rollback after a failed health check and removes Code. It checks registration, the Start menu entry, installed file hashes, native startup and synthetic sibling files. The English installer log must identify the expected failure for both negative steps. Look for `PASS` in `results\result.txt` before closing Sandbox. An absent result or preparation alone leaves the installed lifecycle unverified. Keep the local MSI logs private. A separate test with the real Assistant and Local Agent installed is still needed to establish coexistence.

## Interrupted connections and work

The workbench retries read-only status checks with backoff while a task runs or the paired Local Agent is offline. A changed worktree still needs a new review. It never automatically repeats a command or publication action. Use **Pair again** when the access warning appears. To restore an existing session, use a fresh code on the same server. The server must still authorize that exact session. Unsaved edits can only return to the same file version. If it changed, copy your edits before closing the comparison prompt. Drafts remain in memory. Closing the window or choosing **Forget workspace** clears them. Save drafts for new tasks before reconnecting.

If the connection drops again while the editor is restoring, use another fresh pairing code. The workbench keeps the original draft in memory through the interrupted read. If the server denies access to the workspace during restoration, the workbench disconnects and clears the draft.

For an interrupted run on an authorized interactive host, choose **Inspect retained changes**. Review the diff and choose **Verify retained checkout**. This compares retained files against the review. Run checks again before approving a commit. If those actions are unavailable, verify the task with the host administrator. A previous publication outcome cannot be inferred from the files.
