#Requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)][string] $Directory)

$ErrorActionPreference = 'Stop'
$request = & "$PSScriptRoot/Get-ReleaseRequest.ps1"
$file = Join-Path $Directory $request.Name
if ($request.ReleaseId -cne $env:EXPECTED_RELEASE -or
    $env:EXPECTED_DIGEST -cnotmatch '\A[0-9a-f]{64}\z' -or
    (Get-FileHash -LiteralPath $file).Hash -ne $env:EXPECTED_DIGEST) {
    throw 'The release or installer changed after approval.'
}

# Use the approved release ID. GitHub rejects duplicate names atomically.
$url = "https://uploads.github.com/repos/gaia-framework/gaia-code-windows/releases/$($request.ReleaseId)/assets"
$result = gh api --method POST "${url}?name=$($request.Name)" --input $file -H 'Content-Type: application/octet-stream' |
    ConvertFrom-Json
if ($LASTEXITCODE -or $result.state -cne 'uploaded' -or $result.name -cne $request.Name -or
    $result.digest -cne "sha256:$env:EXPECTED_DIGEST") {
    throw 'Could not confirm the upload. Inspect the release before retrying.'
}

Write-Output "Published $($request.Name) with SHA-256 $env:EXPECTED_DIGEST."
