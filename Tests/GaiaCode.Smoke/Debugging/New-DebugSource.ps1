#Requires -Version 7.0
# Creates an unpublished, disposable source for the WinUI debugger matrix.
param([switch]$IncludePreviews)

$ErrorActionPreference = 'Stop'
if ($env:GIT_DIR -or $env:GIT_WORK_TREE -or $env:GIT_INDEX_FILE -or $env:GIT_OBJECT_DIRECTORY) {
    throw 'Run this fixture generator outside an active Git operation.'
}

$files = Get-Content "$PSScriptRoot/../Fixtures/debug-source.json" -Raw | ConvertFrom-Json -AsHashtable
if ($IncludePreviews) {
    $previews = Get-Content "$PSScriptRoot/../Fixtures/preview-source.json" -Raw | ConvertFrom-Json -AsHashtable
    $steps = (1..40 | ForEach-Object { "- Check result for package $_" }) -join "`n"
    $previews['docs/workshop.md'] = $previews['docs/workshop.md'] -replace '{{steps}}', $steps
    $previews['docs/large.md'] += @('| **OK** | ~~old~~ | "é" |') * 8400
    foreach ($item in $previews.GetEnumerator()) {
        $files.Add($item.Key, $item.Value)
    }
}

$files['extra/node/demo.mjs'] = $files['run/node/demo.js']
$files['extra/node/demo.cjs'] = $files['run/node/demo.js']
$files['extra/cpp/demo.cc'] = $files['run/cpp/demo.cpp']
$files['extra/cpp/demo.cxx'] = $files['run/cpp/demo.cpp']
$files['extra/browser/demo.ts'] = $files['extra/browser/demo.js']
$files['test/dotnet-release/Example.cs'] = $files['test/dotnet/Example.cs']
# Release compilers may fold a constant into a single expression. Use two observable calls.
$files['project/Program.cs'] = $files['run/dotnet-release/Program.cs']
$files['compiled/Program.cs'] = $files['run/dotnet/Program.cs']
$root = Join-Path ([IO.Path]::GetTempPath()) ("gaia-debug-" + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($root)

foreach ($entry in $files.GetEnumerator()) {
    $segments = $entry.Key.Split('/')
    foreach ($part in $segments) {
        if ($part -notmatch '^[A-Za-z0-9_][A-Za-z0-9_.-]*$') {
            throw 'Unexpected path in the debug fixtures.'
        }
    }

    $file = Join-Path $root $entry.Key
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file))
    [IO.File]::WriteAllText($file, ($entry.Value -join "`n") + "`n")
}

# Exercise a prebuilt DLL and its matching portable symbols without adding binaries
# to the app repository. The target path must match the isolated debug container.
$build = Join-Path $root 'project'
$compiled = Join-Path $root 'compiled'
dotnet build "$build/Probe.csproj" --configuration Debug --output $compiled --artifacts-path "$root-build" `
    "-p:PathMap=$build=/work/compiled" -p:DebugType=portable -p:UseAppHost=false `
    -p:GenerateRuntimeConfigDevFile=false `
    -p:NuGetAudit=false -p:ImportDirectoryBuildProps=false -p:ImportDirectoryBuildTargets=false `
    --verbosity quiet | Out-Host
if ($LASTEXITCODE) { throw 'Could not build the debugger assembly.' }

git -C $root init --quiet --initial-branch=develop
if ($LASTEXITCODE) { throw 'Could not initialize the debug fixture.' }
$outputs = 'Probe.dll', 'Probe.pdb', 'Probe.deps.json', 'Probe.runtimeconfig.json'
$paths = @($files.Keys) + @($outputs | ForEach-Object { "compiled/$_" })
git -C $root -c core.autocrlf=false add --force -- @paths
if ($LASTEXITCODE) { throw 'Could not stage the debug fixture.' }
git -C $root -c core.hooksPath=NUL -c user.name=QA -c user.email=fixture@example.test commit --no-gpg-sign --quiet -m 'Disposable WinUI debugger inputs'
if ($LASTEXITCODE) { throw 'Could not create the debug fixture commit.' }

$root
