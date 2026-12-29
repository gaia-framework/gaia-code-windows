# Working on GAIA Code for Windows

This repository builds the x64 WinUI 3 client and its per-user MSI. Read
[CONTRIBUTING.md](CONTRIBUTING.md) for setup and [the architecture guide](docs/architecture.md)
for state ownership. Check the branch and working tree before editing. Keep
unrelated changes intact and target ordinary pull requests at `develop`.

## Choose the layer

- Put data and identities in [Shared models](src/GaiaCode.Shared/Models),
  storage and SDK adapters in [services](src/GaiaCode.Shared/Services), and
  observable state and commands in [view models](src/GaiaCode.Shared/ViewModels).
  Models and services stay independent of view models. Keep WinUI references
  out of the shared assembly.
- Group files by feature within each layer. Keep XAML and its code-behind
  together in [views](src/GaiaCode.WinUI/Views) or reusable
  [controls](src/GaiaCode.WinUI/Controls). Put workbench event handlers in the
  matching [feature folder](src/GaiaCode.WinUI/Views/Workbench). Keep the main
  window focused on lifetime and coordination. Use the existing layer namespaces.
- Use the .NET 10 project settings, nullable annotations, warnings as errors
  and CommunityToolkit.Mvvm conventions. Keep tests beside the corresponding
  feature in [xUnit](src/GaiaCode.Tests) or [native smoke tests](Tests/GaiaCode.Smoke).
- Use Gaia.Sdk for authenticated Code operations. Coordinate contract changes
  with the SDK repository. Preserve the exact package reference, local feed
  mapping and binary comparison. For an SDK upgrade, review the source pins
  in [CI](.github/workflows/ci.yml), the [manual build](.github/workflows/windows-build.yml)
  and [development guide](docs/development.md) together.

## Protect workspace state

- Bind asynchronous results to the active pairing, task and revision. Cancel
  reads on navigation and ignore late responses. Preserve bounded history,
  absolute turn positions and unsaved drafts when refreshing.
- Check current capabilities and local grants before acting. A lost response
  does not establish failure. Reconcile with a read and keep request IDs
  tied to the exact approved input on explicit retries. Never replay a
  command, publication or browser gesture automatically.
- Keep offline snapshots read-only. Keep pairing tokens in memory and file
  drafts encrypted and account-scoped. Restore only after a fresh authorized
  read. Use synthetic test data and keep credentials, recordings, personal
  paths, generated installers and build output out of commits.

## Verify the change

From the repository root in PowerShell 7, use the sibling checkout pinned in
[development.md](docs/development.md). The helper builds and runs xUnit.

```powershell
./eng/Build-Preview.ps1 -WindowsRepository ../gaia-windows -Configuration Release
git diff --check
```

- Add regression coverage for changed behavior. For WinUI work, exercise the
  relevant [native fixture](docs/testing.md) and check narrow and wide layouts,
  keyboard operation and accessibility labels. Record what ran and any gaps.
- If XAML moves or dependencies change, review compiled XBF paths and the
  [MSI allowlist](Installer/Payload.wxi). Follow [packaging checks](docs/packaging.md).
  Keep smoke-only dependencies out of the release publish.
- For version or workflow edits, run the [local rehearsal](docs/releases.md#rehearse-locally).
  Use the app version's numeric core for the MSI. The SDK pin is independent.
  Keep [signing approvals](docs/windows-signing.md) separate from source releases.
- Update the relevant [user guide](docs/user-guide.md), build instructions
  or architecture notes when behavior or ownership changes. Follow the
  [security policy](SECURITY.md) for sensitive findings.
