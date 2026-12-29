# Windows installer

Complete the [source build](development.md) first. See [release automation](releases.md) for the app version and [signing](windows-signing.md) for distribution.

The x64 per-user **GAIA Code Preview** MSI uses its own upgrade code, installed-app record, installation directory and Start menu entry. Its allowlist excludes the Assistant, Local Agent and private settings. The MSI includes .NET 10, the Windows App SDK and localized WinUI resources. Use PowerShell 7 and the .NET 10 Windows SDK on the build computer. For local verification, publish to a fresh directory outside the source tree.

```powershell
$dir = [IO.Directory]::CreateTempSubdirectory('GAIA-Code-Publish-').FullName
dotnet publish src/GaiaCode.WinUI/GaiaCode.WinUI.csproj -c Release -o $dir
dotnet build Installer/GaiaCode.wixproj -t:Rebuild -c Release -p:CodeDirectory="$dir"
./Installer/test/Test-Package.ps1 -Published $dir
```

The [package check](../Installer/test/Test-Package.ps1) extracts the MSI without installing it, compares every shipped file to the publish directory, and opens all three WinUI windows without activating a window or connecting to a server. The install health check starts the WinUI views and verifies the assembly version before the Windows Installer transaction commits. Match the project Version and MSI ProductVersion. The package test checks the compiled per-user identity, version ranges, downgrade and rollback conditions, and health check sequence.

To compare two builds, preserve the earlier MSI and publish the candidate to a fresh directory. Set `$env:GaiaCodeVersion` to the three-part candidate version before both commands. Then run `./Installer/test/Test-Package.ps1 -Published $dir -PreviousPackage $earlierMsi` against the new package. The comparison requires an older baseline, a matching upgrade family and a distinct product code. It also verifies that the new executable rejects the old version at startup.

Before shipping, test an actual install, failed upgrade, rollback and removal on a clean disposable VM. This package supports per-user installation only. The WiX project omits the per-machine ICE91 check and the package test rejects an all-users install. Sign the executable before packaging and sign the final MSI before distribution. The local preview is unsigned.

Review [Payload.wxi](../Installer/Payload.wxi), [Package.wxs](../Installer/Package.wxs) and [Languages.wxi](../Installer/Languages.wxi) after changes to dependencies or XAML views. The installer requires exactly one versioned .NET 10 x64 diagnostics DLL. WinUI ships two multilingual DLLs with long language lists and several modern language IDs that exceed the legacy MSI language table. [Normalize-WinUI.ps1](../Installer/Normalize-WinUI.ps1) marks those entries language-neutral in the unsigned installer before WiX validation. Every localized resource remains in its own Windows locale directory.

Use Windows Installed apps to remove **GAIA Code Preview** separately. This leaves the Local Agent, Assistant, repositories, grants and remote sessions in place. Disconnect and revoke any unwanted access first.

### Disposable installed lifecycle test

The [lifecycle scripts](../Installer/test/Lifecycle) prepare and run the upgrade and rollback checks. Use a Windows Sandbox host for this unsigned local preview. The preparation script only extracts packages, checks the executable probes and prepares a sandbox configuration. The installed test refuses to run outside a fresh Sandbox with its dedicated mappings. Do not run the intentionally invalid fixture as a standalone MSI.

Build separate baseline and candidate publish directories and MSIs as above, for example `0.2.0` and `0.2.1`. Use `-p:OutputPath` to keep the WiX builds separate. Create one additional test MSI with a higher installer version and the **baseline** publish directory. This forces the installed startup check to return 41 during the failed upgrade. For this example, set `$lab` to a local test folder containing the two earlier builds under `0.2.0` and `0.2.1`, each with `publish` and `msi` subdirectories.

```powershell
dotnet build Installer/GaiaCode.wixproj -c Release -t:Rebuild -p:ProductVersion=0.2.2 -p:CodeDirectory="$lab\0.2.0\publish" -p:OutputPath="$lab\rollback-fixture\msi"
./Installer/test/Lifecycle/Test-LifecycleGuards.ps1
$msi = 'msi\GaiaCode-preview-x64.msi'
./Installer/test/Lifecycle/New-LifecycleSandbox.ps1 -Destination $lab -Baseline "$lab\0.2.0\$msi" -BaselinePublished "$lab\0.2.0\publish" -Candidate "$lab\0.2.1\$msi" -CandidatePublished "$lab\0.2.1\publish" -RollbackFixture "$lab\rollback-fixture\$msi"
```

Open the generated `Code.wsb` once on the same host. Networking, clipboard sharing and GPU virtualization are disabled. Only the dedicated results folder is writable from the guest. The test installs the baseline, upgrades, attempts a downgrade, exercises rollback after a failed health check and removes Code. It checks registration, the Start menu entry, installed file hashes, native startup and synthetic sibling files. The English installer log must identify the expected failure for both negative steps. Look for `PASS` in `results\result.txt` before closing Sandbox. An absent result or preparation alone leaves the installed lifecycle unverified. Keep the local MSI logs private. The companion Local Agent lifecycle suite tests independent removal with the Code MSI installed. This separate Code test uses synthetic sibling files and does not certify a simultaneous Assistant install.

## Trusted distribution

For the protected Actions builds, approval steps and signing receipts see the
[Windows release runbook](windows-signing.md).

For a local build, follow the Framework guide at
`apps/local-agent/installers/windows/README.md`. Its signing helpers live under
`apps/local-agent/installers/windows/Signing/`. Use `Invoke-ArtifactSigning.ps1`
for a single artifact. For Public Trust, use the privacy settings in
`PublicTrustProfile.json`. Inspect the profile preview and run
`../test/Signing/Test-SigningPrivacy.ps1` before signing. The helper rejects certificates that
contain a street address or postal code.
Before requesting a signature, run the guide's read-only
`Test-ArtifactSigningAccess.ps1` check with the release identity and
`-RequireReady`. It checks the profile privacy settings and signing permission
without changing Azure roles.
For release batches use the adjacent `Invoke-WindowsReleaseSigning.ps1`
with `-Product Code`, the staging directory and a reviewed SHA-256 manifest.
Use the Payload stage before packaging and the Installer stage after WiX.
Both default to a dry run. Keep the release login isolated from the build.
Sign the final unsigned first-party files in the
publish directory, including GaiaCode.exe, before WiX reads them. Keep
third-party signatures intact. Sign and verify the resulting MSI separately,
then calculate the distribution hash. Repeat install, upgrade and removal
tests on the signed package. Ordinary local builds stay unsigned.

The protected runner downloads helpers with
[Get-SigningTools.ps1](../eng/Signing/Get-SigningTools.ps1) from a pinned
Framework revision that predates the `Signing/` folder. Keep the original path
for that revision. When upgrading the pin, review the helper code, source
paths and SHA-256 digests together.

Before the Sandbox rehearsal, run the Framework helper
`apps/local-agent/installers/windows/Signing/Test-SignedInstaller.ps1` with
`-Product Code -Package $msi -Publisher $publisher` for both versions.
It checks the MSI and the embedded GaiaCode.exe, GaiaCode.dll,
GaiaCode.Shared.dll and Gaia.Sdk.dll. Compare against the signed publish
directories. Never sign or distribute the intentionally broken rollback MSI.
