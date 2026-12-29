# GAIA Code for Windows

[![CI](https://github.com/gaia-framework/gaia-code-windows/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/gaia-framework/gaia-code-windows/actions/workflows/ci.yml) [![SonarQube Cloud Quality Gate](https://sonarcloud.io/api/project_badges/measure?project=gaia-framework_gaia-code-windows&metric=alert_status)](https://sonarcloud.io/dashboard?id=gaia-framework_gaia-code-windows)

Review code, steer a running task and inspect changes from a native WinUI 3 desktop app. Connect to a GAIA server with Code enabled, or open a saved review offline. GAIA Code runs on x64 Windows and installs separately from GAIA Assistant and the Local Agent.

## Get started

1. [Build the Windows client](docs/development.md) or install a signed **GAIA Code Preview** MSI from [Releases](https://github.com/gaia-framework/gaia-code-windows/releases) or your administrator. Releases without a verified installer contain source only.
2. In GAIA Assistant on the web, choose **Code → Devices → Pair GAIA Code**. In Windows Assistant, choose **Code → Pair GAIA Code**.
3. Enter your server’s API endpoint ending in `/api/v1` and the one-time pairing code in the Windows app. Use HTTPS for remote servers. Keep passwords, model keys and Assistant tokens out of the pairing form.
4. Choose an approved repository, describe the change and review the proposed edits and checks. Available models, tools and approvals depend on the server.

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

To use your existing Chrome tabs, [install the extension](https://chromewebstore.google.com/detail/gdmfihlgaffpcdicfglppceflbikpmhg) on the computer running Chrome. Follow the [Store or unpacked setup instructions](docs/shared-browser.md#share-a-tab-that-is-already-open) to register the desktop bridge and choose site permissions. Browser sharing is optional.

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
