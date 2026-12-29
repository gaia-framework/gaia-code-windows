#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)] $Database)

$ErrorActionPreference = 'Stop'
$properties = @{}
$view = $Database.OpenView('SELECT * FROM Property')
$view.Execute()
while ($row = $view.Fetch()) { $properties[$row.StringData(1)] = $row.StringData(2) }
$view.Close()
if ($properties.ProductName -ne 'GAIA Code Preview' -or
    $properties.UpgradeCode -ne '{275B045D-659C-4B45-8B76-099362467939}' -or
    $properties.ProductVersion -notmatch '^\d+\.\d+\.\d+$' -or
    -not $properties.ProductCode -or $properties.ALLUSERS -or $properties.DISABLEROLLBACK) {
    throw 'Expected the per-user Code Preview product with rollback enabled.'
}
return $properties
