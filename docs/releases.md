# Versions and source releases

GAIA Code for Windows has its own Git history, version and release tags. The [GitVersion configuration](../GitVersion.yml) follows the GAIA Windows GitFlow conventions. The SDK package pin, Local Agent and Assistant versions are independent.

## Continuous integration

The [Windows workflow](../.github/workflows/ci.yml) uses a full checkout, the pinned Windows SDK source and a clean package cache. Its build job has read-only repository access. It exercises GitVersion against disposable Git histories, tests signing safeguards offline, builds the app and runs the unit tests. It publishes into a private build folder on the runner, compiles the MSI and tests the extracted files without installing them. Pull requests need no signing credentials or Azure access.

| Revision | App version | Release behavior |
| --- | --- | --- |
| Push to `feature/**` | `X.Y.Z-branch.K` | Test the branch head without publishing |
| Pull request merge preview | `X.Y.Z-PullRequestN.K` | Test the merged code |
| `develop` | `X.Y.Z-alpha.K` | Build and test |
| `release/X.Y.Z` or `hotfix/X.Y.Z` | `X.Y.Z-beta.K` | Require the branch version to match |
| Push to `main` | `X.Y.Z` | Build and test |
| Reviewed release or hotfix merged into `main` | `X.Y.Z` | Test the merge, tag it and publish a source release |

Fork builds use the same public SDK revision and run without signing credentials.
GitVersion works with a single `develop` or `main` branch. If a fork has no
`develop`, `main` or `master` ref, feature and pull request builds use a
`0.1.0-fork.g<short-sha>` preview and MSI version `0.1.0`. A pull request
from a fork into the upstream repository uses the upstream merge preview.
Forks cannot publish a release through this workflow.

The [version check](../eng/code_version.py) verifies the branch and commit. [Shared build properties](../eng/CodeVersion.props) pass the full semantic version into .NET and its numeric core into Windows Installer. The MSI major and minor fields fit in one byte. The patch field must also fit the assembly version. Two prereleases with the same numeric version are for isolated tests, since their MSI versions are equal. Local source builds default to `0.1.0` without requiring Git history.

## Cut a release

1. Create `release/X.Y.Z` from `develop`, or `hotfix/X.Y.Z` from `main`. Push it and check the candidate build.
2. Review a same-repository pull request into `main`. Use **Create a merge commit**. The workflow requires the reviewed head as the second parent. Squash and rebase merges cannot publish a release.
3. Check that the release job created `vX.Y.Z` at that tested merge and published release notes. A retry accepts a tag only if it already points to the same commit. No unsigned MSI is attached.
4. Check the shared sync workflow for the pull request carrying `main` history back to `develop`. GitHub Actions needs permission to create pull requests. Resolve conflicts and satisfy branch protection as usual.

Windows binaries have a separate [packaging](packaging.md) and [signing](windows-signing.md) process. The manual build and signing jobs use the reviewed `develop` dispatch commit and explicit three-part Windows release version. They do not run on a pull request or source release. To add a binary,
[verify and publish the signed MSI](windows-signing.md#attach-the-installer-to-a-github-release)
while the reviewed `develop` revision still matches the release source tree.

## Rehearse locally

Run in PowerShell 7 from the repository root with Python 3, Git and the .NET 10 SDK. The tests create local throwaway histories and never push tags.

```powershell
dotnet tool install GitVersion.Tool --version 6.8.0 --tool-path ./artifacts/gitversion
$env:GITVERSION_EXE = (Resolve-Path ./artifacts/gitversion/dotnet-gitversion.exe).Path
python -B eng/test_code_version.py
pwsh -NoProfile -File ./eng/Signing/Test-SigningGuards.ps1
./Installer/test/Lifecycle/Test-LifecycleGuards.ps1
```

To reproduce CI on a checked-out `develop` branch with a full history and the [matching SDK](development.md), use the same PowerShell session.

```powershell
$outputs = python eng/code_version.py --branch develop
if ($LASTEXITCODE) { throw 'Version check failed.' }
$plan = ConvertFrom-StringData ($outputs -join "`n")
$env:GaiaCodeVersion = $plan.version
$env:VERSION = $plan.product_version
./eng/Build-Preview.ps1 -WindowsRepository ../gaia-windows -Configuration Release
./eng/Test-PreviewPackage.ps1 -ProductVersion $plan.product_version
```
