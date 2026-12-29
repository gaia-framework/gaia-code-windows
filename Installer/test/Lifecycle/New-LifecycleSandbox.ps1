#Requires -Version 7.0
# Compile a disposable Sandbox configuration. No Windows Installer transaction occurs here.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Baseline,
    [Parameter(Mandatory)][string]$BaselinePublished,
    [Parameter(Mandatory)][string]$Candidate,
    [Parameter(Mandatory)][string]$CandidatePublished,
    [Parameter(Mandatory)][string]$RollbackFixture,
    [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference = 'Stop'
$parent = (Resolve-Path -LiteralPath $Destination).ProviderPath
$lab = Join-Path $parent ('CodeSandbox-' + [guid]::NewGuid().ToString('N'))
$packages = @{}
foreach ($kind in 'baseline', 'candidate', 'failure') {
    $receipt = @{}
    $params = @{ Receipt = $receipt; Package = $Baseline; Published = $BaselinePublished }
    if ($kind -eq 'candidate') {
        $params.PreviousPackage = $Baseline
        $params.Package = $Candidate
        $params.Published = $CandidatePublished
    } elseif ($kind -eq 'failure') {
        $params.PreviousPackage = $Baseline
        $params.Package = $RollbackFixture
        $params.RollbackFixture = $true
    }
    & "$PSScriptRoot\..\Test-Package.ps1" @params
    $packages[$kind] = $receipt
}
if ([version]$packages.failure.ProductVersion -le [version]$packages.candidate.ProductVersion -or
    $packages.failure.ProductCode -eq $packages.candidate.ProductCode) {
    throw 'Use a distinct rollback fixture with an MSI version above the candidate.'
}

$inputDir = [IO.Directory]::CreateDirectory("$lab\input").FullName
$results = [IO.Directory]::CreateDirectory("$lab\results").FullName
Copy-Item -LiteralPath $Baseline -Destination "$inputDir\baseline.msi"
Copy-Item -LiteralPath $Candidate -Destination "$inputDir\candidate.msi"
Copy-Item -LiteralPath $RollbackFixture -Destination "$inputDir\failure.msi"
Copy-Item -LiteralPath "$PSScriptRoot\Test-InstalledLifecycle.ps1" -Destination $inputDir
$packages | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$inputDir\packages.json" -Encoding utf8
& "$inputDir\Test-InstalledLifecycle.ps1" -VerifyInputsOnly

$readOnly = [Security.SecurityElement]::Escape($inputDir)
$output = [Security.SecurityElement]::Escape($results)
@"
<Configuration>
  <VGpu>Disable</VGpu>
  <Networking>Disable</Networking>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>$readOnly</HostFolder>
      <SandboxFolder>C:\GaiaCodeInput</SandboxFolder>
      <ReadOnly>true</ReadOnly>
    </MappedFolder>
    <MappedFolder>
      <HostFolder>$output</HostFolder>
      <SandboxFolder>C:\GaiaCodeResults</SandboxFolder>
      <ReadOnly>false</ReadOnly>
    </MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>powershell.exe -NoLogo -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File C:\GaiaCodeInput\Test-InstalledLifecycle.ps1</Command>
  </LogonCommand>
</Configuration>
"@ | Set-Content -LiteralPath "$lab\Code.wsb" -Encoding utf8
Write-Output "Prepared $lab\Code.wsb. No installation was run."
