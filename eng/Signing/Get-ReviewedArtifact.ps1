#Requires -Version 7.4
# Native redirection in PowerShell 7.4+ preserves binary output from gh.
[CmdletBinding()]
param([Parameter(Mandatory)][string] $Destination)

$ErrorActionPreference = 'Stop'
if ($env:ARTIFACT_ID -notmatch '\A[1-9][0-9]{0,18}\z' -or
    $env:APPROVED_HASH -notmatch '\A[0-9a-f]{64}\z') {
    throw 'Supply a numeric artifact ID and the reviewed ZIP SHA-256.'
}
if ($env:PRODUCT -cnotin 'Code', 'Agent' -or $env:STAGE -cnotin 'Payload', 'Installer') {
    throw 'Invalid product or stage.'
}
if (Test-Path -LiteralPath $Destination) { throw 'Expected a new archive path.' }

$api = 'repos/gaia-framework/gaia-code-windows/actions'
$resource = "$api/artifacts/$env:ARTIFACT_ID"
$artifact = gh api $resource | ConvertFrom-Json
if ($LASTEXITCODE -or [string]$artifact.id -cne $env:ARTIFACT_ID -or -not $false.Equals($artifact.expired) -or
    $artifact.name -cne "unsigned-$env:PRODUCT-$env:STAGE" -or
    $artifact.size_in_bytes -le 0 -or $artifact.size_in_bytes -gt 1GB -or
    $artifact.digest -ne "sha256:$env:APPROVED_HASH" -or
    [string]$artifact.workflow_run.id -notmatch '\A[1-9][0-9]{0,18}\z') {
    throw 'Missing, expired, oversized or unapproved artifact.'
}

$buildWorkflow = '.github/workflows/windows-build.yml'
$run = gh api "$api/runs/$($artifact.workflow_run.id)" | ConvertFrom-Json
if ($LASTEXITCODE -or $run.repository.id -ne 1509513993 -or $run.head_repository.id -ne 1509513993 -or
    $run.head_branch -cne 'develop' -or $run.conclusion -cne 'success' -or
    $run.event -cnotin 'push', 'workflow_dispatch' -or $run.head_sha -notmatch '\A[0-9a-f]{40}\z' -or
    $run.head_sha -cne $artifact.workflow_run.head_sha -or $run.head_sha -cne $env:GITHUB_SHA -or
    $run.path -cne $buildWorkflow) {
    throw 'Require a successful develop build from this repository without a pull request or fork.'
}

gh api "$resource/zip" > $Destination
if ($LASTEXITCODE -or (Get-FileHash -LiteralPath $Destination).Hash -ne $env:APPROVED_HASH) {
    throw 'The downloaded ZIP does not match the approved artifact.'
}
Write-Output "Verified build $($run.id) at $($run.head_sha)."
