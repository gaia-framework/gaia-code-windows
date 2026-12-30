# Contributing to GAIA Code for Windows

Start with the [user guide](docs/user-guide.md) to understand the workflow
you want to change. Use a `feature/` branch from `develop` for normal fixes
and features. Please follow the [code of conduct](CODE_OF_CONDUCT.md).
Contributions are covered by the [MIT license](LICENSE).

When working from a fork, keep `develop` up to date with upstream and open
the pull request against upstream `develop`. The build uses a pinned public
SDK revision. A [fork with only a feature branch](docs/releases.md#continuous-integration)
can still build a preview without publishing anything.

## Build your first change

Use x64 Windows with Git, PowerShell 7, the .NET 10 SDK and the WinUI
application development workload. The [build guide](docs/development.md#build-from-source)
lists the exact Gaia.Sdk commit and checkout commands. Prepare that revision
as a separate sibling checkout named `gaia-windows`. Run the following from
the GAIA Code repository root.

```powershell
./eng/Build-Preview.ps1 -WindowsRepository ../gaia-windows
dotnet run --project src/GaiaCode.WinUI/GaiaCode.WinUI.csproj --no-build
```

The helper packs the preview SDK, restores the solution, builds the client,
compares the SDK binary with the fresh build and runs the unit tests. If the
binary comparison fails, use the [fresh cache instructions](docs/development.md).
Keep the source mapping in [NuGet.Config](src/NuGet.Config) intact.
You can also open [GaiaCode.sln](src/GaiaCode.sln) in Visual Studio and select
`GaiaCode.WinUI` as the startup project.

## Where to make a change

| Area | Location |
| --- | --- |
| Data, persistence, SDK adapters and view models | [GaiaCode.Shared](src/GaiaCode.Shared) |
| Windows input, dialogs, layout, audio and app lifetime | [GaiaCode.WinUI](src/GaiaCode.WinUI) |
| Fast behavior and regression tests | [GaiaCode.Tests](src/GaiaCode.Tests) |
| Opt-in native fixtures | [GaiaCode.Smoke](Tests/GaiaCode.Smoke) |
| WiX installer and package checks | [Installer](Installer) |

Follow the [architecture guide](docs/architecture.md) and the existing
feature folders. Keep decisions that can be tested without a window in the
shared project. Keep controls and their XAML together. For example, a change
to linked task retries belongs in the shared view model with a test covering
a lost reply. A change to keyboard focus belongs in the native control.

## Check your work

After the first build, rerun the shared tests while iterating.

```powershell
dotnet test src/GaiaCode.Tests/GaiaCode.Tests.csproj
git diff --check
```

For UI changes, run a [native fixture](docs/testing.md). This example checks
offline review with synthetic data. Use a clean PowerShell session without
`GAIA_SMOKE_*` overrides. Check the fresh result file because a failing
fixture can still exit normally.

```powershell
if (Get-ChildItem Env:GAIA_SMOKE_*) { throw 'Use a clean shell for the offline fixture.' }
$app = 'src/GaiaCode.WinUI/GaiaCode.WinUI.csproj'
dotnet build $app -c Debug -p:GaiaSmoke=true -warnaserror
if ($LASTEXITCODE) { throw 'Smoke build failed.' }
$dir = 'src/GaiaCode.WinUI/bin/Debug/net10.0-windows10.0.22621.0/win-x64'
$started = [DateTime]::UtcNow
$process = Start-Process -FilePath "$dir/GaiaCode.exe" -WindowStyle Hidden -Wait -PassThru
$result = Get-Item -LiteralPath "$dir/smoke.txt" -ErrorAction Stop
if ($process.ExitCode -ne 0 -or $result.LastWriteTimeUtc -lt $started -or
    (Get-Content -LiteralPath $result.FullName -Raw) -notmatch '^PASS ') {
    throw 'Check the smoke result before continuing.'
}
Get-Content -LiteralPath $result.FullName
```

Rebuild without `GaiaSmoke` before interactive use. Test server writes,
device access and paid providers only in an approved disposable environment.
For a UI regression, include sanitized screenshots or a short description of
the affected window size, theme and input method.

## Versions and packaging

[CI](.github/workflows/ci.yml) uses GitVersion for the app and the numeric
part of that version for the MSI. A local build defaults to `0.1.0`. Ordinary
feature changes need no manual version bump. The SDK, Assistant and Local
Agent each have their own versions.

When changing XAML paths or dependencies, check [Package.wxs](Installer/Package.wxs)
and [Payload.wxi](Installer/Payload.wxi) against the release layout. In a
fresh shell, the following commands test the unsigned local preview by
extracting the MSI and opening the packaged views without installing it.

```powershell
$env:GaiaCodeVersion = '0.1.0'
./eng/Build-Preview.ps1 -WindowsRepository ../gaia-windows -Configuration Release
./eng/Test-PreviewPackage.ps1 -ProductVersion $env:GaiaCodeVersion
```

Use the [packaging guide](docs/packaging.md) for upgrade and rollback tests
in Windows Sandbox. Follow the [release guide](docs/releases.md) for version
or workflow changes. [Signing](docs/windows-signing.md) is a separate
approved process and requires no action on a normal pull request.

## Open a pull request

GitHub opens `main` by default. For feature PRs, select
`develop` as the base before opening the PR. Maintainers cut
`release/*` from `develop` and target `main` for the release.

Describe the behavior before and after the change, how to
reproduce it, the tests you ran and any unverified cases. Call out SDK or
installer changes and link related work. Update user and developer guidance
alongside the code. Check the branch build and the pull request build.

Use synthetic examples in issues and pull requests. Keep pairing codes,
tokens, real conversations, repository contents and signing credentials
private. Report potential vulnerabilities through [SECURITY.md](SECURITY.md).

## Fork CI access

When an upstream run needs approval, ask a maintainer to review the workflow.
Private repositories also require the organization and repository to allow fork
pull request workflows. If those runs are disabled, include the local test
results and tell the maintainer which checks still need to run. Keep fork
validation read-only and leave publishing credentials out of the build.
