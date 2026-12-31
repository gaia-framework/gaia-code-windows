# Verify the actual compiled MSI using only a private extraction and unpublished app startup.
[CmdletBinding()]
param(
    [string]$Package = "$PSScriptRoot\..\bin\Release\GaiaCode-preview-x64.msi",
    [string]$Published = "$PSScriptRoot\..\..\src\GaiaCode.WinUI\bin\Release\net10.0-windows10.0.22621.0\win-x64\publish",
    [string]$Wix,
    [string]$PreviousPackage,
    [switch]$RollbackFixture,
    [hashtable]$Receipt
)
$ErrorActionPreference = 'Stop'
if (-not $Wix) {
    $packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$HOME/.nuget/packages" }
    $Wix = Join-Path $packages 'wixtoolset.sdk/5.0.2/tools/net472/x64/wix.exe'
}

if ($RollbackFixture -and -not $PreviousPackage) { throw 'A rollback fixture needs the baseline package.' }

function Assert-CodeUpgradeRules($Database, $Identity) {
    $view = $Database.OpenView('SELECT * FROM Upgrade')
    $view.Execute()
    $ranges = @{}
    while ($row = $view.Fetch()) {
        if ($row.StringData(1) -ne $Identity.UpgradeCode -or $row.StringData(4) -or $row.StringData(6)) {
            throw 'Unexpected upgrade family, language restriction or partial removal.'
        }
        $ranges.Add($row.StringData(7), ($row.StringData(2), $row.StringData(3), $row.IntegerData(5) -join '|'))
    }
    $view.Close()
    # The earlier-version range migrates features. The later range is detection only.
    $version = $Identity.ProductVersion
    if ($ranges.Count -ne 2 -or $ranges.WIX_UPGRADE_DETECTED -ne "|$version|1" -or
        $ranges.WIX_DOWNGRADE_DETECTED -ne "$version||2") { throw 'Unsafe upgrade or downgrade version ranges.' }

    $conditions = @()
    $view = $Database.OpenView('SELECT * FROM LaunchCondition')
    $view.Execute()
    while ($row = $view.Fetch()) { $conditions += $row.StringData(1) }
    $view.Close()
    if ($conditions -notcontains 'Installed OR NOT RollbackDisabled' -or
        $conditions -notcontains 'NOT WIX_DOWNGRADE_DETECTED') { throw 'Missing rollback or downgrade guard.' }
}

function Assert-CodeSessionProtocol($Database) {
    $view = $Database.OpenView('SELECT * FROM Registry')
    $view.Execute()
    $root = 'Software\Classes\gaia-code'
    $marker = $false
    $command = $false
    while ($row = $view.Fetch()) {
        if ($row.IntegerData(2) -ne 1) { continue }
        $key = $row.StringData(3)
        if ($key -eq $root -and $row.StringData(4) -eq 'URL Protocol') { $marker = $true }
        if ($key -eq "$root\shell\open\command" -and $row.StringData(5) -ceq '"[#CodeExe]" --open-session "%1"') {
            $command = $true
        }
    }
    $view.Close()
    if (-not $marker -or -not $command) { throw 'Missing or invalid per-user GAIA Code session link.' }
}

$source = (Resolve-Path -LiteralPath $Published).Path
$lab = [System.IO.Directory]::CreateTempSubdirectory('gaia-code-package-').FullName
try {
    & $Wix msi decompile $Package -x "$lab\archive" -o "$lab\package.wxs"
    if ($LASTEXITCODE) { throw 'Could not unpack installer.' }
    [xml] $xml = Get-Content -LiteralPath "$lab\package.wxs" -Raw
    $payload = $xml.SelectNodes("//*[local-name()='File']")
    $expected = @(Get-ChildItem -LiteralPath $source -File -Recurse | Where-Object Extension -ne '.pdb')
    if ($payload.Count -ne $expected.Count) {
        throw "MSI has $($payload.Count) files, publish output has $($expected.Count). Review the installer allowlist."
    }
    $root = [System.IO.Directory]::CreateDirectory("$lab\app").FullName
    $version = $xml.Wix.Package.Version
    $gate = $xml.SelectSingleNode("//*[local-name()='CustomAction' and @Id='CheckCode']")
    if ($gate.Execute -ne 'deferred' -or $gate.FileRef -ne 'CodeExe' -or $gate.ExeCommand -ne "--package-test $version" -or
        ($gate.Return -and $gate.Return -ne 'check')) {
        throw 'Missing the required install health check.'
    }
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $msi = $installer.OpenDatabase((Resolve-Path -LiteralPath $Package).Path, 0)
    $current = & "$PSScriptRoot/../../eng/Signing/Get-CodePackageIdentity.ps1" $msi
    Assert-CodeUpgradeRules $msi $current
    Assert-CodeSessionProtocol $msi
    if ($PreviousPackage) {
        $older = $installer.OpenDatabase((Resolve-Path -LiteralPath $PreviousPackage).Path, 0)
        $baseline = & "$PSScriptRoot/../../eng/Signing/Get-CodePackageIdentity.ps1" $older
        Assert-CodeUpgradeRules $older $baseline
        if ($current.ProductCode -eq $baseline.ProductCode -or
            [version]$current.ProductVersion -le [version]$baseline.ProductVersion) {
            throw 'Expected a newer Code package with a distinct product code.'
        }
    }
    $sequence = $msi.OpenView('SELECT * FROM InstallExecuteSequence')
    $sequence.Execute()
    $order = @{}
    while ($step = $sequence.Fetch()) {
        $action = $step.StringData(1)
        $order[$action] = $step.IntegerData(3)
        if ($action -eq 'CheckCode' -and $step.StringData(2) -ne 'NOT REMOVE AND NOT Installed') {
            throw 'Health check must run on installation and upgrade only.'
        }
    }
    $sequence.Close()
    if (-not (0 -lt $order.FindRelatedProducts -and $order.FindRelatedProducts -lt $order.LaunchConditions -and
        $order.LaunchConditions -lt $order.InstallInitialize -and $order.InstallInitialize -lt $order.RemoveExistingProducts -and
        $order.RemoveExistingProducts -lt $order.InstallFiles -and $order.InstallFiles -lt $order.CheckCode -and
        $order.CheckCode -lt $order.InstallFinalize)) { throw 'Invalid upgrade sequence.' }
    $files = @{}
    foreach ($entry in $payload) {
        $name = $entry.GetAttribute('Name')
        $id = $entry.GetAttribute('Id')
        if ($name -notmatch '^[a-z0-9][a-z0-9._-]+$' -or $id -notmatch '^[a-z][a-z0-9_.]+$' -or
            $name -match 'gaia[.-].*(agent|tray)') { throw "Unexpected file $name" }
        $relative = $name
        $container = $entry.ParentNode.ParentNode
        while ($container.Id -ne 'INSTALLFOLDER') {
            $folder = $container.GetAttribute('Name')
            if ($folder -notmatch '^[a-z][a-z0-9._-]+$') { throw "Unexpected directory for $name" }
            $relative = "$folder\$relative"
            $container = $container.ParentNode
        }
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName("$root\$relative"))
        $file = "$lab\archive\File\$id"
        $hash = (Get-FileHash -LiteralPath $file).Hash
        if ($hash -ne (Get-FileHash -LiteralPath "$source\$relative").Hash) { throw "Hash mismatch $name" }
        $files.Add($relative, $hash)
        [System.IO.File]::Copy($file, "$root\$relative")
    }
    foreach ($required in 'coreclr.dll','Microsoft.ui.xaml.dll','GaiaCode.pri') {
        if (-not (Test-Path -LiteralPath "$root\$required")) { throw "Runtime missing $required" }
    }
    $wrongVersion = if ($PreviousPackage) { $baseline.ProductVersion } else { '0.0.0' }
    foreach ($probe in @($version, $wrongVersion)) {
        $app = Start-Process -FilePath "$root\GaiaCode.exe" -ArgumentList '--package-test',$probe -WindowStyle Hidden -PassThru
        if (-not $app.WaitForExit(25000)) { $app.Kill(); throw 'Code startup timed out.' }
        $expectedExit = if (($probe -eq $version) -xor $RollbackFixture.IsPresent) { 0 } else { 41 }
        if ($app.ExitCode -ne $expectedExit) { throw "Unexpected launch result ($($app.ExitCode))." }
    }
    if ($null -ne $Receipt) {
        $Receipt.ProductVersion = $current.ProductVersion
        $Receipt.ProductCode = $current.ProductCode
        $Receipt.Hash = (Get-FileHash -LiteralPath $Package).Hash
        $Receipt.Files = $files
    }
    if ($RollbackFixture) {
        Write-Output "PASS Intentional rollback fixture only. Baseline $wrongVersion refuses MSI version $version with exit 41."
    } else {
        if ($PreviousPackage) { Write-Output "PASS Compiled upgrade rules $wrongVersion -> $version and rejection of the old version by the new executable." }
        Write-Output "PASS Code starts independently with all three WinUI windows and $($payload.Count) verified files."
    }
} finally {
    if ((Resolve-Path -LiteralPath $lab).Path -eq $lab -and [IO.Path]::GetFileName($lab).StartsWith('gaia-code-package-')) {
        Remove-Item -LiteralPath $lab -Recurse -Force
    }
}
