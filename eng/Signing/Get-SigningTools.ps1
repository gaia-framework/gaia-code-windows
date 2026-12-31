#Requires -Version 7.4
# Download known tools into a fresh runner directory. Never execute files from the build.
[CmdletBinding()]
param([Parameter(Mandatory)][string] $Destination)

$ErrorActionPreference = 'Stop'
$root = (New-Item -ItemType Directory -Path $Destination).FullName
$framework = 'https://raw.githubusercontent.com/gaia-framework/gaia-framework/' +
    '5710658e4a13532d3ffc037fb7f55c4bfdc62503/apps/local-agent/installers/windows/Signing'

function Get-VerifiedFile([string] $Url, [string] $Name, [string] $Digest) {
    $path = Join-Path $root $Name
    Invoke-WebRequest -Uri $Url -OutFile $path -TimeoutSec 90
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $Digest) {
        throw "Unexpected digest for $Name."
    }
}

$helpers = @{
    'Invoke-ArtifactSigning.ps1' = '5C368422C70F341D14EF9534E90FD3C8A2B576DEC8B54A7F9E141679CE5BB0EC'
    'Test-SignedInstaller.ps1' = '735F847815BE49CC90DD9329A61BFD3397DF2DAE602F12506DB6015EAEF4F41C'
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
