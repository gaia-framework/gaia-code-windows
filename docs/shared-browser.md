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

## Work with the agent

1. Start the browser. You own input initially. Click a field, type below the page and use **Send text**. The keyboard menu sends individual keys such as **Tab** or **Enter**. Use the wheel to scroll.
2. Where supported, type an address and choose **Go**, or select **+** beside the tab selector to open it in a new tab. Choose a tab by title and use **×** to close it.
3. To share, choose **Give control** and confirm. Screenshots and page content may be sent to the model and stored with the run. Avoid sharing accounts or sensitive information. Ask the agent to inspect or use the page in your next prompt. Input controls reflect the current owner.
4. Use the history icon to see recent actions. **Take over** returns control to you. The service may also return control when an agent turn ends. Check the ownership label before entering text.

For a connected Chrome group, the tab selector lists only tabs you explicitly shared. Select a title to switch tabs. Create and close tabs from Chrome. Giving control applies to the whole approved group. Check the tab count in the confirmation before sharing with the agent.

**Pause viewing** removes the image and stops updates. The browser stays open and the agent can continue if it has control. Hiding the pane, changing tasks or minimizing the window cancels client updates. Open the tab again to check the latest page and owner. Choose **Stop** inside Browser to end this browser session.

If a connection drops, refresh the session and verify the last action before repeating it. GAIA never automatically repeats a click, text entry or other input after a failure. When ownership changes, the app checks the new state and discards stale input.

## Availability and diagnostics

Browser requires a paired Code connection, the server's `browserSessions` capability, and an interactive target. An administrator may restrict private sites, connected destinations or agent control. The Windows client sends operations to the paired Code server and displays returned frames. It does not connect directly to a Chrome debugging port.

The optional smoke build runs a loopback fixture with `GAIA_SMOKE_BROWSER=1`. It exercises all four destination types, tabs, handoff, pause, activity-card restore and cleanup. Live checks require a dedicated loopback lab, ephemeral QA pairing, a disposable task and synthetic sample data. Native frame recording is opt-in for these checks and is excluded from production builds.
