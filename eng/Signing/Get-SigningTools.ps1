#Requires -Version 7.4
# Download known tools into a fresh runner directory. Never execute files from the build.
[CmdletBinding()]
param([Parameter(Mandatory)][string] $Destination)

$ErrorActionPreference = 'Stop'
$root = (New-Item -ItemType Directory -Path $Destination).FullName
$framework = 'https://raw.githubusercontent.com/gaia-framework/gaia-framework/' +
    '5e67e7f0eb345ee4d52f4d80b395c22de8678dd5/apps/local-agent/installers/windows'

function Get-VerifiedFile([string] $Url, [string] $Name, [string] $Digest) {
    $path = Join-Path $root $Name
    Invoke-WebRequest -Uri $Url -OutFile $path -TimeoutSec 90
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $Digest) {
        throw "Unexpected digest for $Name."
    }
}

$helpers = @{
    'Invoke-ArtifactSigning.ps1' = '370C2B341C67953B8EC415A423F3B26FA06E5B3861F5304337F0E16F6FE3D5D8'
    'Test-SignedInstaller.ps1' = '714211E945028BB36B093A584B682ED9CBD7476F74ADA697F55BD2A16FF455B1'
    'Test-PublisherSubject.ps1' = 'D40D8D6A2DF421CFE2515AF2B4908AEFB64DB25238D84B75A3D32E3DBD40F1C5'
}
foreach ($name in $helpers.Keys) {
    Get-VerifiedFile "$framework/$name" $name $helpers[$name]
}

$nuget = 'https://api.nuget.org/v3-flatcontainer'
Get-VerifiedFile "$nuget/microsoft.trusted.signing.client/1.0.95/microsoft.trusted.signing.client.1.0.95.nupkg" 'client.zip' '3BFCF1E0A3CB42AF1692F0A8ED45C15DE070C2DE86F28A59B2795D904D8A920F'
Get-VerifiedFile "$nuget/wixtoolset.sdk/5.0.2/wixtoolset.sdk.5.0.2.nupkg" 'wix.zip' 'E0F1F6003BABB38772E5791B0F41705DD324C74DCED9DA5F6E67D20A411867D8'
foreach ($name in 'client', 'wix') {
    [IO.Compression.ZipFile]::ExtractToDirectory("$root/$name.zip", "$root/$name")
}
