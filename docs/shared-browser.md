# Browser sharing on Windows

Open a paired task, then choose **+ → Browser** in the workspace pane. An active browser also appears in the conversation with its destination, owner and latest action. Select the card to return to the page.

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

In **Browser**, expand **Install Chrome extension** even when the desktop isn't listed. Choose **Open Chrome Web Store** if available, or copy the link to the Chrome profile where the site is open. Review the permissions and confirm in Chrome. When no listing is configured, the copy button copies `chrome://extensions` for local setup.

Set the MSBuild property `GAIA_CODE_CHROME_EXTENSION_ID` to the verified listing ID when building a published client. Only 32 lowercase letters from a through p enable the store link.

For local development or while Store approval is pending, follow the [Windows and macOS developer guide](https://github.com/gaia-framework/gaia-framework/blob/feature/gaia-code-pilot/apps/local-agent/docs/chrome.md#install-a-development-build). Prepare the combined build for **Connect from chat**. The checked-in `apps/local-agent/browser/extension` folder supports toolbar sharing only. In `chrome://extensions`, enable **Developer mode**, choose **Load unpacked** and select the folder. Register the native host with the ID shown by Chrome and pair the Code client. The server must authorize your desktop, account and site. Pinning the extension is optional.

For the store or chat build, enable **Toolbar sharing** in **Chrome access** before sharing tabs manually. Sharing sends sites, tab titles, screenshots, controls and page text, including off-screen text, to GAIA Code. Your model may receive this data and it may be saved with the run. Avoid sharing sensitive pages.

### Choose a single tab in chat

If your server permits it, enable **Connect from chat** in the desktop extension's options and complete the one-time setup there. In an interactive paired task, start your prompt with `@chrome`, then the approved site or a quoted part of the tab title and an instruction.

```text
@chrome youtube.com Summarize this page
@chrome "Calendar preview" Check the weekday headings
```

The desktop extension controls website permissions for every paired client. New setups ask before using an unapproved site. **Allow once** authorizes this request. **Allow for this site** remembers the exact origin on that Chrome profile. **Allow for all sites** also allows future tab lists without prompting, within the desktop and server policies. Manage saved sites in the extension options. A prompt for the tab directory covers titles and sites only.

After approval, the handoff lasts for one turn. Select a page that is safe to share with the model. For multiple tabs, or to choose exactly which tab to share when titles are similar, use the toolbar.

Use `@chrome active Read the heading.` for the active tab in the last focused normal Chrome window. For automatic selection, try `@chrome tabs Find the calendar demo and check the date.` This requires [tab discovery](https://github.com/gaia-framework/gaia-framework/blob/feature/gaia-code-pilot/apps/local-agent/docs/chrome.md#connect-from-a-task-message) and shares eligible site names and tab titles with the model. Chat needs no toolbar click. The desktop can still ask for a website or list decision.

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
