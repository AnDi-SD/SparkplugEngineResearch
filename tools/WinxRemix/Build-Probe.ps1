param([string]$OutputDirectory = 'local-data/rtx-remix/build', [ValidateSet('x86','x64')][string]$Platform = 'x86',
      [string]$SourceDirectory, [ValidateSet('1.5.2','1.6.1')][string]$RemixVersion = '1.5.2',
      [string]$RemixSourceDirectory)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$using161 = $RemixVersion -eq '1.6.1'
if ($using161 -and -not $PSBoundParameters.ContainsKey('OutputDirectory')) {
    $OutputDirectory = 'local-data/rtx-remix/build-1.6.1'
}
$build = [IO.Path]::GetFullPath((Join-Path $root $OutputDirectory))
if (-not $build.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Build output must be inside the repository'
}
if ($using161 -and $build.TrimEnd([IO.Path]::DirectorySeparatorChar) -eq (Join-Path $root 'local-data/rtx-remix/build')) {
    throw 'Choose an output directory outside the default 1.5.2 build'
}
$dependencyInclude = & (Join-Path $PSScriptRoot 'Prepare-Dependencies.ps1') -Offline `
    -RemixVersion $RemixVersion -RemixSourceDirectory $RemixSourceDirectory
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$installation = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $installation) { throw 'MSVC x86 tools not found' }
$environmentScript = Join-Path $installation 'VC/Auxiliary/Build/vcvarsall.bat'
New-Item -ItemType Directory -Path $build -Force | Out-Null
$sourceRoot=$PSScriptRoot
if ($SourceDirectory) {
    # Compile the exact source snapshot already used by the CPU/GPU fixture.
    $sourceRoot=[IO.Path]::GetFullPath((Join-Path $root $SourceDirectory))
    if (-not $sourceRoot.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Source snapshot must be inside the repository'
    }
}
$source = Join-Path $sourceRoot 'src/runtime/winx_d3d9_probe.cpp'
if ($SourceDirectory -and -not (Test-Path -LiteralPath $source)) {
    # Historical frozen sources retain their original flat include layout.
    $source = Join-Path $sourceRoot 'winx_d3d9_probe.cpp'
}
if (-not (Test-Path -LiteralPath $source)) { throw 'Probe source is missing' }
$remixInclude = Join-Path $root 'local-data/rtx-remix/upstream/dxvk-remix/public/include'
$sourceIncludeOptions = "/I`"$sourceRoot`" /I`"$dependencyInclude`""
$sdkOptions = "/I`"$remixInclude`""
if ($using161) {
    $remixInclude = $dependencyInclude
    $sourceIncludeOptions = "/I`"$remixInclude`" /I`"$sourceRoot`""
    $sdkOptions = '/showIncludes'
}
$apiHeader = Join-Path $remixInclude 'remix/remix_c.h'
if (-not (Test-Path -LiteralPath $apiHeader)) { throw 'The read-only Remix reference headers are required' }
$exports = Join-Path (Split-Path -Parent $source) 'winx_d3d9_probe.def'
$exportsFromSourceSnapshot = Test-Path -LiteralPath $exports
if (-not $exportsFromSourceSnapshot -and $SourceDirectory) {
    # Older fixture snapshots did not copy the export definition. Preserve that
    # build contract and record the current-tree export input explicitly.
    $exports = Join-Path $PSScriptRoot 'src/runtime/winx_d3d9_probe.def'
}
if (-not (Test-Path -LiteralPath $exports)) { throw 'Probe export definition is missing' }
$exportsSourcePath = $exports
if ($Platform -eq 'x64') {
    # x64 uses undecorated C exports; Regex replacement must preserve function names.
    $exportText = [IO.File]::ReadAllText($exports) -replace '=_([A-Za-z0-9]+)@[0-9]+','=$1'
    $exports = Join-Path $build 'probe-x64.def'
    [IO.File]::WriteAllText($exports,$exportText,[Text.Encoding]::ASCII)
}
$commands = @(
'@echo off'
"call `"$environmentScript`" $Platform"
'if errorlevel 1 exit /b %errorlevel%'
)
$redirect = ''
if ($using161) {
    $toolchainRecorder = Join-Path $PSScriptRoot 'scripts/dependencies/record_msvc_inputs.py'
    $commands += @(
        "python -X utf8 -B `"$toolchainRecorder`" $Platform `"$environmentScript`" > msvc-inputs.json"
        'if errorlevel 1 exit /b %errorlevel%'
    )
    $redirect = ' > compiler.raw.log 2>&1'
}
$commands += @(
"cl $sourceIncludeOptions /nologo /std:c++17 /EHsc /MT /O2 /W4 $sdkOptions /LD `"$source`" /link /DEF:`"$exports`" /OUT:d3d9.dll /MACHINE:$Platform user32.lib$redirect"
'exit /b %errorlevel%'
)
$commandFile = Join-Path $build 'build-probe.cmd'
[IO.File]::WriteAllLines($commandFile, $commands, [Text.Encoding]::ASCII)
if ($using161) {
    # Wait for cmd itself. Compiler helpers can retain a PowerShell output pipe.
    $process = [Diagnostics.Process]::new()
    try {
        $process.StartInfo.FileName = $env:ComSpec
        $process.StartInfo.Arguments = '/d /c "{0}"' -f $commandFile
        $process.StartInfo.WorkingDirectory = $build
        $process.StartInfo.UseShellExecute = $false
        $process.StartInfo.CreateNoWindow = $true
        if (-not $process.Start()) { throw 'Failed to start the probe compiler' }
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) {
            throw "Probe compilation failed: $($process.ExitCode). See $build/compiler.raw.log"
        }
    } finally { $process.Dispose() }
} else {
    Push-Location $build
    try {
        & $env:ComSpec /d /c $commandFile
        if ($LASTEXITCODE -ne 0) { throw "Probe compilation failed: $LASTEXITCODE" }
    } finally { Pop-Location }
}
Get-FileHash -LiteralPath (Join-Path $build 'd3d9.dll') -Algorithm SHA256
$manifest = @{schema=1;platform=$Platform;sourceDirectory=$sourceRoot;
  sourceSha256=(Get-FileHash -LiteralPath $source).Hash;
  exportsSourcePath=$exportsSourcePath;exportsFromSourceSnapshot=$exportsFromSourceSnapshot;
  exportsSha256=(Get-FileHash -LiteralPath $exports).Hash;
  dllSha256=(Get-FileHash -LiteralPath (Join-Path $build 'd3d9.dll')).Hash}
if ($using161) {
    $dependencyLock = Join-Path $PSScriptRoot 'dependencies-1.6.1.json'
    $generatedDependencies = Join-Path $dependencyInclude 'third-party/dependencies.json'
    $generation = Get-Content -LiteralPath $generatedDependencies -Encoding UTF8 -Raw | ConvertFrom-Json
    $manifest.remixVersion = $RemixVersion
    $manifest.remixRevision = $generation.remixRevision
    $manifest.apiHeader = $apiHeader
    $manifest.apiHeaderSha256 = (Get-FileHash -LiteralPath $apiHeader).Hash
    $manifest.dependencyLock = $dependencyLock
    $manifest.dependencyLockSha256 = (Get-FileHash -LiteralPath $dependencyLock).Hash
    $manifest.generatedDependencies = $generatedDependencies
    $manifest.generatedDependenciesSha256 = (Get-FileHash -LiteralPath $generatedDependencies).Hash
    $manifest.buildCommand = $commandFile
    $manifest.buildCommandSha256 = (Get-FileHash -LiteralPath $commandFile).Hash
    $manifest.toolchainReceipt = Join-Path $build 'msvc-inputs.json'
    $manifest.toolchainReceiptSha256 = (Get-FileHash -LiteralPath $manifest.toolchainReceipt).Hash
    $manifest.compilerLog = Join-Path $build 'compiler.raw.log'
    $manifest.compilerLogSha256 = (Get-FileHash -LiteralPath $manifest.compilerLog).Hash
}
$manifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $build 'build-manifest.json') -Encoding UTF8
