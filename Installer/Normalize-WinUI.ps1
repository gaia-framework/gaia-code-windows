# WinUI ships multilingual binaries with >20 characters of language IDs and MUI
# files with LCIDs absent from MSI's legacy language table. Install these as
# language-neutral files. Windows resolves resources from their locale folders.
# Run on the generated, unsigned MSI before the normal WiX validation step.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Database)
$ErrorActionPreference = 'Stop'
$file = Get-Item -LiteralPath $Database
if ($file.Name -ne 'GaiaCode-preview-x64.msi' -or (Get-AuthenticodeSignature -LiteralPath $file.FullName).SignerCertificate) {
    throw 'Expected the unsigned Code build output.'
}
$installer = New-Object -ComObject WindowsInstaller.Installer
$db = $installer.OpenDatabase($file.FullName, 1)
$query = $db.OpenView('SELECT `File`, `FileName`, `Language` FROM `File`')
$query.Execute()
$ids = @()
while ($row = $query.Fetch()) {
    $name = ($row.StringData(2) -split '\|')[-1]
    if ($name -notmatch '^Microsoft\.UI\.Xaml(\.Phone)?\.dll(\.mui)?$') { continue }
    $language = $row.StringData(3)
    if ($language.Length -gt 20 -or $language -in '1152','1153','1169') { $ids += $row.StringData(1) }
}
$query.Close()
foreach ($id in $ids) {
    $action = $db.OpenView("UPDATE ``File`` SET ``Language``='0' WHERE ``File``=?")
    $record = $installer.CreateRecord(1)
    $record.StringData(1) = $id
    $action.Execute($record)
    $action.Close()
}
$db.Commit()
Write-Output "Normalized $($ids.Count) WinUI resource language entries before MSI validation."
