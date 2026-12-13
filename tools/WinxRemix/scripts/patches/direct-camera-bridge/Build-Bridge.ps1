param(
    [ValidateSet('x86','x64')][string]$Platform = 'x86',
    [ValidateRange(1,4)][int]$Workers = 1,
    [ValidateSet('1.5.2','1.6.1')][string]$Release = '1.5.2',
    [string]$WorkDirectory,
    [string]$BuildDirectory
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../../..'))
$work = Join-Path $root 'local-data/rtx-remix/direct-camera-bridge-work'
$defaultBuildDirectory = Join-Path $root 'local-data/rtx-remix/direct-camera-bridge-build'
if ($Release -eq '1.6.1') {
    $work = Join-Path $root 'local-data/rtx-remix/direct-camera-bridge-work-1.6.1'
    $defaultBuildDirectory = Join-Path $root 'local-data/rtx-remix/direct-camera-bridge-1.6.1-build'
}
if ($WorkDirectory) { $work = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($WorkDirectory) }
if (-not $BuildDirectory) {
    $BuildDirectory = $defaultBuildDirectory
} else {
    $BuildDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($BuildDirectory)
}
$source = Join-Path $work 'bridge'
$build = Join-Path $BuildDirectory $Platform
$buildTools = Join-Path $root 'local-data/rtx-remix/direct-camera-build-tools'
if ($Release -eq '1.6.1') {
    & (Join-Path $PSScriptRoot 'Prepare-Bridge.ps1') -Release $Release -WorkDirectory $work -VerifyOnly
    foreach ($path in @((Join-Path $work 'gametargets.conf'), (Join-Path $source 'gametargets.conf'))) {
        if (Test-Path -LiteralPath $path) { throw "Use a bridge checkout without deployment targets: $path" }
    }
    if ($Platform -eq 'x86') {
        $detours = & git -C $work submodule status -- submodules/Detours
        if ($LASTEXITCODE -ne 0 -or $detours -notmatch '^ [0-9a-f]{40} submodules/Detours(?: |$)') {
            throw 'Pinned Detours checkout is missing or differs from its gitlink'
        }
        $detoursChanges = & git -C (Join-Path $work 'submodules/Detours') status --porcelain
        if ($LASTEXITCODE -ne 0 -or $detoursChanges) { throw 'Detours checkout must be clean' }
    }
} else {
    $baseRevision = & git -C $work rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or $baseRevision -ne 'b81a7b566b1eeb9edb4dc2b3c9d3972e0f253ad4') { throw 'Unexpected bridge source revision' }
}
if (-not (Test-Path -LiteralPath (Join-Path $buildTools 'bin/ninja.exe'))) { throw 'Workspace Ninja/Meson packages are missing' }
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$installation = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $installation) { throw 'MSVC tools not found' }
$vcvars = Join-Path $installation 'VC/Auxiliary/Build/vcvarsall.bat'
New-Item -ItemType Directory -Path $build -Force | Out-Null
$target = if ($Platform -eq 'x86') { 'd3d9' } else { 'NvRemixBridge' }
$setup = if (Test-Path -LiteralPath (Join-Path $build 'build.ninja')) { '--reconfigure' } else { '' }
$commands = @"
@echo off
call "$vcvars" $Platform
if errorlevel 1 exit /b %errorlevel%
set "PYTHONPATH=$buildTools"
set "PATH=$buildTools\bin;%PATH%"
python -m mesonbuild.mesonmain setup $setup --backend ninja --buildtype release -Denable_tests=true "$build" "$source"
if errorlevel 1 exit /b %errorlevel%
python -m mesonbuild.mesonmain compile -C "$build" -j $Workers $target test_remix_api_camera_$Platform
exit /b %errorlevel%
"@
$commandPath = Join-Path $build 'build-camera-bridge.cmd'
$logPath = Join-Path $build ('build-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '.log')
if ($Release -eq '1.6.1') {
    # File redirection inside cmd prevents the compiler's auxiliary process
    # from holding a PowerShell pipeline open after Ninja exits.
    $commands = @"
@echo off
call :build > "$logPath" 2>&1
exit /b %errorlevel%
:build
$commands
"@
}
[IO.File]::WriteAllText($commandPath, $commands, [Text.Encoding]::ASCII)
if ($Release -eq '1.6.1') {
    & $env:ComSpec /d /c $commandPath
} else {
    & $env:ComSpec /d /c $commandPath 2>&1 | Tee-Object -FilePath $logPath
}
if ($LASTEXITCODE -ne 0) { throw "Bridge build failed: $LASTEXITCODE; log $logPath" }
Write-Output "Build complete: $build"
