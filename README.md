# GAIA Code for Windows

[![CI](https://github.com/gaia-framework/gaia-code-windows/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/gaia-framework/gaia-code-windows/actions/workflows/ci.yml) [![SonarQube Cloud Quality Gate](https://sonarcloud.io/api/project_badges/measure?project=gaia-framework_gaia-code-windows&metric=alert_status)](https://sonarcloud.io/dashboard?id=gaia-framework_gaia-code-windows)

Start with a question, choose a repository when you’re ready and review the diff beside the conversation. GAIA Code is a native WinUI 3 app for x64 Windows. Work in Managed Docker or on a computer you’ve approved through the Local Agent.

[![GAIA Code for Windows showing the CSS and Playwright changes that fit a full week on a phone](docs/media/gaia-code-windows-cover.jpg)](docs/media/gaia-code-windows.mp4)

[Watch the Windows walkthrough (1:28, MP4)](docs/media/gaia-code-windows.mp4) · [Install](#get-started) · [User guide](docs/user-guide.md)

The walkthrough follows a sample calendar task from a layout question through test results and a draft pull request. It then switches to a Local Agent to add a tablet test on a separate branch.

## Get started

1. Download the signed [GAIA Code Preview 0.3.1 installer for x64 Windows](https://github.com/gaia-framework/gaia-code-windows/releases/download/v0.3.1/GaiaCode-v0.3.1-x64.msi), read the [release notes](https://github.com/gaia-framework/gaia-code-windows/releases/tag/v0.3.1) or [build the Windows client](docs/development.md).
2. In GAIA Assistant on the web, choose **Code → Devices → Pair GAIA Code**. In Windows Assistant, choose **Code → Pair GAIA Code**.
3. Enter your server’s API endpoint ending in `/api/v1` and the one-time pairing code in the Windows app. Use HTTPS for remote servers. Keep passwords, model keys and Assistant tokens out of the pairing form.
4. Ask a question, or choose an approved repository and describe the change. Check the host and starting branch before sending. Available models, tools and approvals depend on the server.

Already working in Assistant? Use **Open in GAIA Code** to [continue that session](docs/user-guide.md#open-an-existing-session). The installed app checks access with your paired account.

For an [offline review](docs/user-guide.md#offline-review), open a saved session detail JSON file. No connection is required.

## Work with GAIA Code

| Task | Guide |
| --- | --- |
| Ask questions, attach files or delegate work | [Conversation and workspace guide](docs/user-guide.md) |
| Follow a running task and send guidance | [Run activity](docs/user-guide.md#run-activity-and-follow-ups) |
| Inspect changes and run checks | [Managed workspaces](docs/user-guide.md#managed-workspaces) |
| Open a preview, share Chrome or use a connected computer | [Browser setup and controls](docs/shared-browser.md) |
| Register a local repository | [Local Agent repositories](docs/user-guide.md#local-agent-repositories) |
| Recover a draft after a disconnect | [Connection and file recovery](docs/user-guide.md#interrupted-connections-and-work) |

## Use Chrome on your computer

To work with an existing tab, [install the Chrome extension](https://chromewebstore.google.com/detail/gdmfihlgaffpcdicfglppceflbikpmhg) in the profile that owns the tab. For a local build, [load the unpacked extension](docs/shared-browser.md#load-an-unpacked-build). Both setups need a [registered desktop bridge](docs/shared-browser.md#register-and-connect-the-desktop), installed separately from the Windows MSI.

With **Connect from chat** enabled, try `@chrome "Field notes" summarize the page`. To choose tabs yourself, [share them from the Chrome toolbar](docs/shared-browser.md#choose-tabs-in-chrome), then open **+ → Browser** in GAIA Code. Review the site and account before sharing. **Stop** ends the share and leaves the tabs open.

## Develop and release

Start with [Build from source](docs/development.md#build-from-source) for the .NET 10 toolchain, the matching Gaia.Sdk revision and the test commands.

- [Architecture and project layout](docs/architecture.md)
- [Native UI and integration tests](docs/testing.md)
- [MSI packaging and upgrade checks](docs/packaging.md)
- [CI, versioning and GitHub releases](docs/releases.md)
- [Windows signing and approvals](docs/windows-signing.md)

## Contributing

Start with the [contribution guide](CONTRIBUTING.md) for setup, tests and pull requests.
[AGENTS.md](AGENTS.md) maps changes to the relevant architecture and testing guides.

[Code of conduct](CODE_OF_CONDUCT.md) · [Report a vulnerability privately](SECURITY.md) · [MIT license](LICENSE) · [Third-party components](THIRD_PARTY_NOTICES.md)
