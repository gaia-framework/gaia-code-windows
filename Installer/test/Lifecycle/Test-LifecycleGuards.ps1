#Requires -Version 7.0
# Test input validation with tiny synthetic files. Never invoke the installer.
$ErrorActionPreference = 'Stop'
$lab = [IO.Directory]::CreateTempSubdirectory('gaia-code-guards-').FullName
try {
    Copy-Item -LiteralPath "$PSScriptRoot\Test-InstalledLifecycle.ps1" -Destination $lab
    $packages = @{}
    $revision = 0
    foreach ($name in 'baseline', 'candidate', 'failure') {
        $revision++
        [IO.File]::WriteAllText("$lab\$name.msi", "test data $name")
        $packages[$name] = @{
            ProductCode = [guid]::NewGuid().ToString('B')
            ProductVersion = "1.0.$revision"
            Hash = (Get-FileHash -LiteralPath "$lab\$name.msi").Hash
            Files = @{ 'GaiaCode.exe' = 'A' * 64; 'GaiaCode.dll' = 'B' * 64 }
        }
    }
    $original = $packages | ConvertTo-Json -Depth 5
    $original | Set-Content -LiteralPath "$lab\packages.json"
    & "$lab\Test-InstalledLifecycle.ps1" -VerifyInputsOnly
    foreach ($reason in 'hash', 'duplicate', 'reversed', 'wrong assembly') {
        $test = $original | ConvertFrom-Json
        switch ($reason) {
            'hash'           { $test.candidate.Hash = 'F' * 64 }
            'duplicate'      { $test.failure.ProductCode = $test.baseline.ProductCode }
            'reversed'       { $test.baseline.ProductVersion = '1.0.4' }
            'wrong assembly' { $test.failure.Files.'GaiaCode.dll' = 'E' * 64 }
        }
        $test | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$lab\packages.json"
        try {
            & "$lab\Test-InstalledLifecycle.ps1" -VerifyInputsOnly
            throw "Unexpected acceptance for $reason"
        } catch {
            if ($_.Exception.Message -notmatch '^(Invalid or changed input|The failed upgrade must contain)') { throw }
            Write-Output "PASS Refused invalid synthetic input ($reason)."
        }
    }
} finally {
    if ((Resolve-Path -LiteralPath $lab).Path -eq $lab -and
        [IO.Path]::GetDirectoryName($lab) -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        [IO.Path]::GetFileName($lab).StartsWith('gaia-code-guards-')) {
        Remove-Item -LiteralPath $lab -Recurse -Force
    }
}
