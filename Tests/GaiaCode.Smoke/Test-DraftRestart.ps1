# Run against a local Debug build compiled with -p:GaiaSmoke=true.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Executable)

$ErrorActionPreference = 'Stop'
$exe = Get-Item -LiteralPath $Executable
if ($exe.Name -ne 'GaiaCode.exe' -or !(Test-Path -LiteralPath (Join-Path $exe.DirectoryName 'calendar.json'))) {
    throw 'Expected the GAIA Code smoke build with calendar fixture.'
}

$run = [Guid]::NewGuid().ToString('N')
$root = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$directory = Join-Path $root "GAIA-Editor-$run"
$marker = Join-Path $directory 'ready'
$report = Join-Path $exe.DirectoryName 'smoke.txt'
$previousRun = $env:GAIA_SMOKE_DRAFT
$previousMode = $env:GAIA_SMOKE_WRITE
$writer = $null
$reader = $null

try {
    $env:GAIA_SMOKE_DRAFT = $run
    $env:GAIA_SMOKE_WRITE = '1'
    $writer = Start-Process -FilePath $exe.FullName -PassThru -WindowStyle Hidden
    for ($i = 0; $i -lt 200 -and !$writer.HasExited -and !(Test-Path -LiteralPath $marker); $i++) {
        Start-Sleep -Milliseconds 100
    }
    if ($writer.HasExited -or !(Test-Path -LiteralPath $marker)) { throw 'Draft writer was not ready.' }
    $writer.Kill()
    if (!$writer.WaitForExit(5000)) { throw 'Writer still running.' }

    $env:GAIA_SMOKE_WRITE = '0'
    $start = [datetime]::UtcNow
    $reader = Start-Process -FilePath $exe.FullName -PassThru -WindowStyle Hidden
    if (!$reader.WaitForExit(20000)) { throw 'Reader timeout.' }
    $result = Get-Content -LiteralPath $report -Raw
    if ($reader.ExitCode -ne 0 -or (Get-Item -LiteralPath $report).LastWriteTimeUtc -lt $start -or
        $result -notlike 'PASS recovered protected edit*') { throw "Recovery failed. $result" }
    $result
} finally {
    $env:GAIA_SMOKE_DRAFT = $previousRun
    $env:GAIA_SMOKE_WRITE = $previousMode
    foreach ($child in @($writer, $reader)) {
        if ($child -and !$child.HasExited) { $child.Kill(); $child.WaitForExit() }
    }
    if (Test-Path -LiteralPath $directory) {
        $actual = Get-Item -LiteralPath $directory
        if ($actual.FullName -ne [IO.Path]::GetFullPath($directory) -or
            $actual.Name -ne "GAIA-Editor-$run" -or $actual.LinkType) { throw 'Unexpected QA folder.' }
        Remove-Item -LiteralPath $actual.FullName -Recurse -Force
    }
}
