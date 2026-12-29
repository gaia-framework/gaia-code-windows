#Requires -Version 7.4
# Resolve only an existing stable release and a successful Code installer signature.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$api = 'repos/gaia-framework/gaia-code-windows'
$number = '(?:0|[1-9][0-9]{0,4})'
if ($env:RELEASE_TAG -cnotmatch "\Av$number\.$number\.$number\z" -or
    $env:RELEASE_SHA -cnotmatch '\A[0-9a-f]{40}\z' -or
    $env:GITHUB_SHA -cnotmatch '\A[0-9a-f]{40}\z' -or
    $env:ARTIFACT_ID -cnotmatch '\A[1-9][0-9]{0,18}\z' -or
    $env:APPROVED_HASH -cnotmatch '\A[0-9a-f]{64}\z') {
    throw 'Specify a stable release tag, its commit, a signed artifact ID and the lowercase ZIP SHA-256.'
}

function Read-Resource([string] $Path) {
    $item = gh api "$api/$Path" | ConvertFrom-Json
    if ($LASTEXITCODE -or -not $item) { throw "Cannot confirm $Path." }
    $item
}

$tag = Read-Resource "git/ref/tags/$env:RELEASE_TAG"
if ($tag.object.type -cne 'commit' -or $tag.object.sha -cne $env:RELEASE_SHA) {
    throw 'The source tag must still point directly to the reviewed commit.'
}

$history = Read-Resource "compare/$env:RELEASE_SHA...main"
if ($history.merge_base_commit.sha -cne $env:RELEASE_SHA) {
    throw 'The source release must be part of main.'
}

# Protected signing runs on develop only. A main merge may have a different
# commit ID, but every file in its Git tree must match the approved build.
$source = Read-Resource "git/commits/$env:RELEASE_SHA"
$dispatch = Read-Resource "git/commits/$env:GITHUB_SHA"
if ($source.tree.sha -cnotmatch '\A[0-9a-f]{40}\z' -or $source.tree.sha -cne $dispatch.tree.sha) {
    throw 'The develop source tree differs from the tagged release.'
}

$release = Read-Resource "releases/tags/$env:RELEASE_TAG"
if ($release.tag_name -cne $env:RELEASE_TAG -or -not $false.Equals($release.draft) -or
    -not $false.Equals($release.prerelease) -or -not $false.Equals($release.immutable) -or -not $release.published_at -or
    [string]$release.id -notmatch '\A[1-9][0-9]{0,18}\z' -or
    @($release.assets | Where-Object { $_.name -like '*.msi' }).Count -gt 0) {
    throw 'Expected a published stable release without an existing installer.'
}

$artifact = Read-Resource "actions/artifacts/$env:ARTIFACT_ID"
$runId = [string]$artifact.workflow_run.id
if ([string]$artifact.id -cne $env:ARTIFACT_ID -or $runId -notmatch '\A[1-9][0-9]{0,18}\z' -or
    -not $false.Equals($artifact.expired) -or $artifact.workflow_run.head_sha -cne $env:GITHUB_SHA -or
    $artifact.size_in_bytes -le 0 -or $artifact.size_in_bytes -gt 1GB -or
    $artifact.digest -cne "sha256:$env:APPROVED_HASH") {
    throw 'Expected the reviewed unexpired installer archive.'
}

$run = Read-Resource "actions/runs/$runId"
if ([string]$run.id -cne $runId -or $run.repository.id -ne 1509513993 -or
    $run.head_repository.id -ne 1509513993 -or $run.event -cne 'workflow_dispatch' -or
    $run.head_branch -cne 'develop' -or $run.head_sha -cne $env:GITHUB_SHA -or
    $run.path -cne '.github/workflows/windows-signing.yml' -or $run.conclusion -cne 'success' -or
    $run.run_attempt -ne 1 -or $artifact.name -cne "signed-Code-Installer-$runId-1") {
    throw 'Expected the first successful signing dispatch for the Code installer on this develop commit.'
}

[pscustomobject]@{
    ReleaseId = [string]$release.id
    RunId = $runId
    Version = $env:RELEASE_TAG.Substring(1)
    Name = "GaiaCode-$env:RELEASE_TAG-x64.msi"
}
