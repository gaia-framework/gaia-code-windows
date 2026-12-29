#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Code', 'Agent')][string] $Product,
    [Parameter(Mandatory)][ValidateSet('Payload', 'Installer')][string] $Stage,
    [Parameter(Mandatory)][string] $Archive,
    [Parameter(Mandatory)][ValidatePattern('\A[0-9a-f]{64}\z')][string] $Sha256,
    [Parameter(Mandatory)][string] $Destination,
    [switch] $SignedCodeInstaller
)

$ErrorActionPreference = 'Stop'
$names = if ($Stage -eq 'Installer') {
    if ($Product -eq 'Code') { 'GaiaCode-preview-x64.msi' } else { 'GaiaLocalAgent-preview-x64.msi' }
} elseif ($Product -eq 'Code') {
    'GaiaCode.exe', 'GaiaCode.dll', 'GaiaCode.Shared.dll', 'Gaia.Sdk.dll'
} else {
    'gaia-local-agent.exe', 'Gaia.Agent.Tray.exe'
}

if ($SignedCodeInstaller) {
    if ($Product -cne 'Code' -or $Stage -cne 'Installer') { throw 'Only the signed Code MSI can be published.' }
    $names = @($names) + 'verification.json'
}

$path = (Get-Item -LiteralPath $Archive).FullName
$stream = [IO.File]::OpenRead($path)
try {
    if ((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -ne $Sha256) {
        throw 'Archive does not match the approved SHA-256.'
    }
    $stream.Position = 0
    $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read)
    try {
        # Flat, exact, case-sensitive names. Reject extra files and duplicate entries.
        if ($zip.Entries.Count -ne @($names).Count) { throw 'Unexpected artifact contents.' }
        foreach ($name in $names) {
            $matchesByName = @($zip.Entries | Where-Object FullName -CEQ $name)
            $maxLength = if ($name -ceq 'verification.json') { 64KB } else { 1GB }
            if ($matchesByName.Count -ne 1 -or $matchesByName[0].Length -le 0 -or
                $matchesByName[0].Length -gt $maxLength) {
                throw "Missing, duplicate or oversized release file: $name."
            }
        }
        $root = (New-Item -ItemType Directory -Path $Destination).FullName
        foreach ($name in $names) {
            # Write only regular files. Never apply paths or attributes from the ZIP.
            $output = Join-Path $root $name
            $source = $zip.GetEntry($name).Open()
            try {
                $target = [IO.File]::Open($output, [IO.FileMode]::CreateNew)
                try {
                    $source.CopyTo($target)
                    if ($target.Length -ne $zip.GetEntry($name).Length) { throw 'Unexpected extracted length.' }
                } finally {
                    $target.Dispose()
                }
            } finally {
                $source.Dispose()
            }
        }
    } finally {
        $zip.Dispose()
    }
} finally {
    $stream.Dispose()
}
