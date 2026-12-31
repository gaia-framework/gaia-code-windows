#Requires -Version 5.1
# Only the input verifier may run outside the disposable Windows Sandbox.
[CmdletBinding()]
param([switch]$VerifyInputsOnly)
$ErrorActionPreference = 'Stop'
$results = 'C:\GaiaCodeResults'
if (-not $VerifyInputsOnly) {
    if ($PSScriptRoot -ne 'C:\GaiaCodeInput' -or
        [Security.Principal.WindowsIdentity]::GetCurrent().Name.Split('\')[-1] -ne 'WDAGUtilityAccount' -or
        (Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine' -or
        -not (Test-Path -LiteralPath $results -PathType Container) -or
        (Get-ChildItem -LiteralPath $results -Force)) {
        throw 'Refusing installation outside a fresh Windows Sandbox.'
    }
}

function Read-VerifiedInputs {
    $packages = Get-Content -LiteralPath "$PSScriptRoot\packages.json" -Raw | ConvertFrom-Json
    $codes = @()
    $last = [version]'0.0.0'
    foreach ($name in 'baseline', 'candidate', 'failure') {
        $item = $packages.$name
        if ($item.ProductCode -notmatch '^\{[0-9A-F]{8}(-[0-9A-F]{4}){3}-[0-9A-F]{12}\}$' -or
            $codes -contains $item.ProductCode -or $item.ProductVersion -notmatch '^\d+\.\d+\.\d+$' -or
            [version]$item.ProductVersion -le $last -or
            $item.Files.'GaiaCode.exe' -notmatch '^[0-9a-f]{64}$' -or
            (Get-FileHash -LiteralPath "$PSScriptRoot\$name.msi").Hash -ne $item.Hash) {
            throw "Invalid or changed input for $name."
        }
        $codes += $item.ProductCode
        $last = [version]$item.ProductVersion
    }
    if ($packages.failure.Files.'GaiaCode.dll' -ne $packages.baseline.Files.'GaiaCode.dll') {
        throw 'The failed upgrade must contain the original baseline assembly.'
    }
    return $packages
}

if ($VerifyInputsOnly) {
    $null = Read-VerifiedInputs
    Write-Output 'PASS Verified three distinct ordered MSI inputs and their hashes. No installation was run.'
    return
}

function Invoke-CodeInstaller($Step, $Argument, $ExpectedFailure) {
    $log = "$results\$Step.log"
    $process = Start-Process -FilePath "$env:SystemRoot\System32\msiexec.exe" -WindowStyle Hidden -PassThru -Wait -ArgumentList (
        "$Argument /qn /norestart /l*v $log"
    )
    if ($ExpectedFailure) {
        if ($process.ExitCode -ne 1603 -or -not (Select-String -LiteralPath $log -SimpleMatch $ExpectedFailure -Quiet)) {
            throw "$Step did not fail for the intended reason. Exit $($process.ExitCode)."
        }
    } elseif ($process.ExitCode -ne 0) {
        throw "$Step failed. Exit $($process.ExitCode)."
    }
}

function Assert-SiblingData {
    foreach ($file in $markers) {
        if ([IO.File]::ReadAllText($file) -ne $marker) { throw 'Unrelated fixture data changed.' }
    }
}

function Assert-CodeAbsent {
    if (@($installer.RelatedProducts($family)).Count -ne 0 -or
        (Test-Path -LiteralPath $location) -or (Test-Path -LiteralPath $shortcut) -or
        (Get-ItemProperty -LiteralPath $registry -Name Version -ErrorAction SilentlyContinue)) {
        throw 'A Code Preview installation or its files are still present.'
    }
}

function Assert-CodeInstalled($Expected) {
    $products = @($installer.RelatedProducts($family))
    if ($products.Count -ne 1 -or $products[0] -ne $Expected.ProductCode -or
        (Get-ItemProperty -LiteralPath $registry -Name Version).Version -ne $Expected.ProductVersion -or
        -not (Test-Path -LiteralPath $shortcut -PathType Leaf)) {
        throw 'Unexpected installed product, version or Start menu shortcut.'
    }
    $files = @($Expected.Files.PSObject.Properties)
    if (@(Get-ChildItem -LiteralPath $location -File -Force -Recurse).Count -ne $files.Count) {
        throw 'Unexpected installed file count.'
    }
    foreach ($file in $files) {
        if ((Get-FileHash -LiteralPath (Join-Path $location $file.Name)).Hash -ne $file.Value) {
            throw "Installed file mismatch for $($file.Name)."
        }
    }
    $process = Start-Process -FilePath "$location\GaiaCode.exe" -WindowStyle Hidden -PassThru -ArgumentList '--package-test',$Expected.ProductVersion
    if (-not $process.WaitForExit(30000) -or $process.ExitCode -ne 0) { throw 'Installed startup probe failed.' }
    Assert-SiblingData
}

try {
    $packages = Read-VerifiedInputs
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $family = '{275B045D-659C-4B45-8B76-099362467939}'
    $location = Join-Path $env:LOCALAPPDATA 'GAIA Code Preview'
    $shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'GAIA Code Preview.lnk'
    $registry = 'HKCU:\Software\GAIA\CodePreview'
    $protocol = 'HKCU:\Software\Classes\gaia-code'
    if (Test-Path -LiteralPath $protocol) { throw 'The sandbox contains a prior protocol registration.' }
    Assert-CodeAbsent
    if (Test-Path -LiteralPath $registry) { throw 'The sandbox contains prior Code settings.' }
    $marker = [guid]::NewGuid().ToString('N')
    $markers = @("$env:LOCALAPPDATA\sibling-$marker.txt", "$env:USERPROFILE\Documents\checkout-$marker.txt")
    foreach ($file in $markers) { [IO.File]::WriteAllText($file, $marker) }

    $cache = [IO.Directory]::CreateDirectory("C:\CodeTest-$marker").FullName
    foreach ($name in 'baseline', 'candidate', 'failure') {
        Copy-Item -LiteralPath "$PSScriptRoot\$name.msi" -Destination $cache
        if ((Get-FileHash -LiteralPath "$cache\$name.msi").Hash -ne $packages.$name.Hash) { throw 'Copy failed.' }
    }
    Invoke-CodeInstaller 'install' "/i $cache\baseline.msi"
    Assert-CodeInstalled $packages.baseline
    Invoke-CodeInstaller 'upgrade' "/i $cache\candidate.msi"
    Assert-CodeInstalled $packages.candidate
    $command = (Get-Item -LiteralPath "$protocol\shell\open\command").GetValue('')
    if ($command -ne ('"{0}\GaiaCode.exe" --open-session "%1"' -f $location) -or
        'URL Protocol' -notin (Get-Item -LiteralPath $protocol).GetValueNames()) {
        throw 'The GAIA Code protocol must launch the installed client with one quoted URI.'
    }
    Invoke-CodeInstaller 'downgrade' "/i $cache\baseline.msi" 'A later version of GAIA Code Preview is installed.'
    Assert-CodeInstalled $packages.candidate
    Invoke-CodeInstaller 'rollback' "/i $cache\failure.msi" 'CustomAction CheckCode returned actual error code 41'
    Assert-CodeInstalled $packages.candidate
    Invoke-CodeInstaller 'uninstall' "/x $($packages.candidate.ProductCode)"
    Assert-CodeAbsent
    if (Test-Path -LiteralPath "$protocol\shell\open\command") { throw 'Protocol handler survived uninstall.' }
    Assert-SiblingData
    'PASS install, upgrade, downgrade rejection, failed-upgrade rollback, uninstall and sibling fixtures' |
        Set-Content -LiteralPath "$results\result.txt"
} catch {
    "FAIL $($_.Exception.Message)" | Set-Content -LiteralPath "$results\result.txt"
    throw
}
