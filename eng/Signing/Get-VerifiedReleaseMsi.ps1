#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)] $Request,
    [Parameter(Mandatory)][string] $Archive,
    [Parameter(Mandatory)][string] $Tools,
    [Parameter(Mandatory)][string] $Destination
)

$ErrorActionPreference = 'Stop'
& "$PSScriptRoot/Expand-ReviewedArtifact.ps1" -Product Code -Stage Installer -SignedCodeInstaller `
    -Archive $Archive -Sha256 $env:APPROVED_HASH -Destination $Destination

$receipt = Get-Content -LiteralPath "$Destination/verification.json" -Raw | ConvertFrom-Json -AsHashtable
$name = 'GaiaCode-preview-x64.msi'
if ($receipt.WorkflowRevision -cne $env:GITHUB_SHA -or [string]$receipt.Run -cne $Request.RunId -or
    $receipt.ApprovedArchive -notmatch '\A[0-9a-f]{64}\z' -or $receipt.Unsigned.Count -ne 1 -or
    $receipt.Unsigned[$name] -notmatch '\A[0-9a-f]{64}\z' -or $receipt.Verified.Count -ne 5) {
    throw 'The signed installer receipt does not match this dispatch.'
}

$msi = (Get-Item -LiteralPath "$Destination/$name").FullName
$publisher = 'Johnson Tech LLC'
$verified = @(& "$Tools/Test-SignedInstaller.ps1" -Package $msi -Product Code -Publisher $publisher `
    -Wix "$Tools/wix/tools/net472/x64/wix.exe")
if ($verified.Count -ne 5) { throw 'Expected signatures for the MSI and four first-party files.' }

foreach ($file in $verified) {
    $entry = @($receipt.Verified | Where-Object { $_.File -ceq $file.File })
    if ($entry.Count -ne 1 -or $entry[0].Publisher -cne $publisher -or
        $entry[0].SHA256 -ne $file.SHA256 -or $file.SHA256 -notmatch '\A[0-9a-f]{64}\z') {
        throw 'The signed MSI or a file inside it differs from the signing receipt.'
    }
}

# Open the signed database read-only. Never run an installer or its payload in this job.
$installer = New-Object -ComObject WindowsInstaller.Installer
$identity = & "$PSScriptRoot/Get-CodePackageIdentity.ps1" ($installer.OpenDatabase($msi, 0))
if ($identity.ProductVersion -cne $Request.Version) {
    throw 'The signed MSI version differs from the release tag.'
}

$asset = Join-Path $Destination $Request.Name
[IO.File]::Copy($msi, $asset)
$hash = (Get-FileHash -LiteralPath $asset).Hash.ToLowerInvariant()
$installerEntry = @($verified | Where-Object File -CEQ $name)
if ($installerEntry.Count -ne 1 -or $installerEntry[0].SHA256 -ne $hash) {
    throw 'The installer changed after signature verification.'
}

[pscustomobject]@{ File = $asset; Hash = $hash }
