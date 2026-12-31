# Browser sharing on Windows

Open a paired task, then choose **+ → Browser** in the workspace pane. An active browser also appears in the conversation with its destination, owner and latest action. Select the card to return to the page.

## Local Chrome checklist

The Windows app, the extension and the desktop bridge have separate roles. Install the extension in the Chrome profile with the tabs you want to share. Register the bridge on that same computer, even if the Code server runs elsewhere. The Windows MSI installs only the Code client.

1. Choose the [Store extension](#install-from-the-store) or a [local unpacked build](#load-an-unpacked-build).
2. [Register the bridge](#register-and-connect-the-desktop) using the ID from that installation. In Chrome, enable **Toolbar sharing** or **Connect from chat** under **Chrome access**.
3. For a first check, use a nonsensitive tab on an approved site. Share it from the toolbar, open **+ → Browser** and choose **Refresh destinations**. Verify the site and tab title before handing over control.
4. Choose **Stop** to end the session. **Pause viewing** only hides the local view.

If a tab is missing, check the Chrome profile, the extension ID in the bridge configuration and the approved sites on both the desktop and server. For chat-only setup, [request a particular tab](#choose-a-tab-in-chat) instead of starting a toolbar share.

## Choose a destination

The server decides which destinations are available. Each task can have one active shared browser.

| Destination | Starting point |
| --- | --- |
| Workspace preview | Wait for the turn to finish with a review snapshot, then enter a saved file such as `index.html` or `src/main.tsx`. Starting another turn leaves an open browser available. Reopen the snapshot after editing files. |
| Private browser | Select an approved site and enter its HTTPS address. Other sites are unavailable. |
| Connected Chrome | Check every shared tab and signed-in account before connecting. Approved tabs from one site stay shared in the background, even when you switch tabs or apps. Choose **Stop** in GAIA Code or end sharing from Chrome. |
| Connected computer | Include the Computer when pairing from an authorized Assistant session. **Take desktop control** pauses the original run’s input. Only manual control is available. **Return control** gives it back. |

**Files** still offers static file previews. The existing **App** tab runs saved HTML in an interactive shell and has separate controls. Closing a shared browser leaves that shell alone.

## Share a tab that is already open

In **Browser**, expand **Install Chrome extension** even when the desktop isn't listed. Choose **Open Chrome Web Store** or copy the link to the Chrome profile with your tabs. Choose **Add to Chrome** and review the permissions before confirming. In local setup mode the copy button copies `chrome://extensions`.

The client uses the GAIA listing by default. Override the MSBuild property `GAIA_CODE_CHROME_EXTENSION_ID` to use a different listing. Use `-p:GAIA_CODE_CHROME_EXTENSION_ID=unpacked` for local setup. An override must contain exactly 32 lowercase letters from a through p to enable the Store action. Other values show local setup.

### Install from the Store

Open [GAIA Code · Connect from chat](https://chromewebstore.google.com/detail/gdmfihlgaffpcdicfglppceflbikpmhg) in the desktop Chrome profile that contains your tabs. The extension is unlisted. Check that **Johnson Tech LLC** is the publisher and confirm installation in Chrome. Leave sharing off until the bridge is ready.

### Load an unpacked build

1. From a matching [GAIA Framework checkout](https://github.com/gaia-framework/gaia-framework), follow the [desktop installation guide](https://github.com/gaia-framework/gaia-framework/blob/5710658e4a13532d3ffc037fb7f55c4bfdc62503/apps/local-agent/docs/chrome.md).
2. After `yarn install --immutable` on Node.js 24, prepare a new destination folder with the following command from the Framework root. For toolbar sharing alone, run `yarn workspace @gaia-framework/local-agent-app browser:build` instead and use `apps/local-agent/dist/browser/extension`.

   ```powershell
   node apps/local-agent/browser/native/prepare.ts "$env:LOCALAPPDATA\GAIA-Code-Chrome"
   ```

3. In `chrome://extensions`, enable **Developer mode**, choose **Load unpacked** and select the folder containing `manifest.json`. Keep it in place. Copy the extension ID shown by Chrome. An unpacked installation can have a different ID from the Store build.

### Register and connect the desktop

Follow the [Framework configuration guide](https://github.com/gaia-framework/gaia-framework/blob/5710658e4a13532d3ffc037fb7f55c4bfdc62503/apps/local-agent/docs/chrome.md#configure-the-server-and-desktop) to approve the desktop, account and sites and create a private `bridge.json` for that computer. The Windows client MSI does not install the desktop bridge.

- For one combined build, set both `extensionId` and `chatExtensionId` to its ID. The Store ID is `gdmfihlgaffpcdicfglppceflbikpmhg`. Enable `allowTaskRequests` on both the server and the desktop for chat.
- To keep an existing unpacked setup alongside the Store version, preserve its IDs and set `"allowStoreExtension": true` in the bridge configuration. Enable **Connect from chat** in only one build and profile per desktop.

From the Framework root, check the configuration, then use the registration command for your situation.

```powershell
$bridge = "$env:LOCALAPPDATA\GAIA-Code-Bridge\bridge.json"
node apps/local-agent/browser/native/register.ts "$bridge" --check
```

After a successful check, run **one** command in the same terminal.

- For a first installation, run `node apps/local-agent/browser/native/register.ts "$bridge"`.
- To update an existing registration after changing extension IDs, run `node apps/local-agent/browser/native/register.ts "$bridge" --update`.

Pair the Windows client with the configured desktop in GAIA Assistant. Open **Chrome access** in the extension options and enable only the sharing methods you need. Pinning is optional.

For the store or chat build, enable **Toolbar sharing** in **Chrome access** before sharing tabs manually. Sharing sends sites, tab titles, screenshots, controls and page text, including off-screen text, to GAIA Code. Your model may receive this data and it may be saved with the run. Avoid sharing sensitive pages.

### Choose a tab in chat

If your server supports it, enable **Connect from chat** in the Chrome extension on your paired desktop. Start a new task or send a direct follow-up when the task is idle. Chrome can stay in the background. You do not need to click the toolbar button.

| What you want | Example request |
| --- | --- |
| An existing tab on a site | `Use my open YouTube tab and summarize it` |
| Tab with a specific title | `Use my "Field notes" tab and read the heading` |
| Active tab in the last focused Chrome window | `Check my active Chrome tab` |
| List eligible tabs | `List my open Chrome tabs` |
| Let the agent choose | `Search my open Chrome tabs for the supplies page and select it` |

**Choosing one tab** keeps matching on your desktop. If more than one tab matches, GAIA stops and you can retry with a more specific quoted title. Once approved, the agent can control that tab for one turn. Review the page for sensitive information first. Use toolbar sharing to choose several tabs manually.

**Listing or searching tabs** requires [tab discovery](https://github.com/gaia-framework/gaia-framework/blob/5710658e4a13532d3ffc037fb7f55c4bfdc62503/apps/local-agent/docs/chrome.md#connect-from-a-task-message) and shares eligible tab titles and site names with the model. A list request alone does not grant control of any tab.

You can also start a message with `@chrome youtube.com`, `@chrome "Field notes"`, `@chrome active` or `@chrome tabs` followed by your instructions.

The desktop extension controls website permissions for every paired client. New setups ask before using an unapproved site. **Allow once** authorizes this request. **Allow for this site** remembers the exact origin on that Chrome profile. **Allow for all sites** also allows future tab lists without prompting, within the desktop and server policies. Manage saved sites in the extension options. A prompt for the tab directory covers titles and sites only.

### Choose tabs in Chrome

1. In Chrome, select a tab and click **GAIA Code** in the toolbar or use Ctrl+Shift+Y on Windows (Command+Shift+Y on Mac) if available. Repeat on each tab you want to include from the same approved site in one window. Choose all the tabs before connecting. Dragging another tab into a Chrome group does not share it.
2. In the WinUI setup panel choose **Refresh destinations**. When only one Chrome desktop is available the app selects it. If more than one is available, choose the one you want. Verify the site, then choose **Connect to Chrome**.
3. You own input initially. Check the shared tabs before giving the agent access. The handoff confirmation lists the titles of all tabs in a multi-tab share. **Pause viewing** hides the view locally. **Take over** reclaims input. **Stop** ends the whole share and leaves the pages open on your desktop.
4. To share a different set, stop first and repeat the selection in Chrome. The old destination is removed on Stop. Refresh to discover the new share.

Refresh only checks availability. It never grants the agent access. If the desktop is missing, check that Chrome is still sharing, the site is approved and the desktop bridge can reach the server. Automatic approvals for workspace operations do not authorize a Chrome tab.

## Work with the agent

1. Start the browser. You own input initially. Click a field, type below the page and use **Send text**. The keyboard menu sends individual keys such as **Tab** or **Enter**. Use the wheel to scroll.
2. Where supported, type an address and choose **Go**, or select **+** beside the tab selector to open it in a new tab. Choose a tab by title and use **×** to close it.
3. To share, choose **Give control** and confirm. Screenshots and page content may be sent to the model and stored with the run. Avoid sharing accounts or sensitive information. Ask the agent to inspect or use the page in your next prompt. Input controls reflect the current owner.
4. Use the history icon to see recent actions. **Take over** returns control to you. The service may also return control when an agent turn ends. Check the ownership label before entering text.

For a connected Chrome group, the tab selector lists only tabs you explicitly shared. Select a title to switch tabs. Create and close tabs from Chrome. Giving control applies to the whole approved group. Check the tab count in the confirmation before sharing with the agent.

**Pause viewing** removes the image and stops updates. The browser stays open and the agent can continue if it has control. Hiding the pane, changing tasks or minimizing the window cancels client updates. Open the tab again to check the latest page and owner. Choose **Stop** inside Browser to end this browser session.

If a connection drops, refresh the session and verify the last action before repeating it. GAIA never automatically repeats a click, text entry or other input after a failure. When ownership changes, the app checks the new state and discards stale input.

When a vision-capable model takes a screenshot of a saved project, the workbench shows the latest workspace capture and its revision. Stopping the browser preserves the capture until your next prompt. Chrome and private-site screenshots stay out of this section but can still be saved with the model run.

## Availability and diagnostics

Browser requires a paired Code connection, the server's `browserSessions` capability, and an interactive target. An administrator may restrict private sites, connected destinations or agent control. The Windows client sends operations to the paired Code server and displays returned frames. It does not connect directly to a Chrome debugging port.

The optional smoke build runs a loopback fixture with `GAIA_SMOKE_BROWSER=1`. It exercises all four destination types, tabs, handoff, pause, activity-card restore and cleanup. Live checks require a dedicated loopback lab, ephemeral QA pairing, a disposable task and synthetic sample data. Native frame recording is opt-in for these checks and is excluded from production builds.
