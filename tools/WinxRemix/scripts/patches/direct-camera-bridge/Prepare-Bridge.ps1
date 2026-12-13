param(
    [switch]$InitializeDetours,
    [ValidateSet('1.5.2','1.6.1')][string]$Release = '1.5.2',
    [string]$WorkDirectory,
    [switch]$VerifyOnly
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../../..'))
$reference = Join-Path $root 'local-data/rtx-remix/upstream/dxvk-remix'
$work = Join-Path $root 'local-data/rtx-remix/direct-camera-bridge-work'
$patchName = 'camera-v1.patch'
$manifestName = 'manifest.json'
if ($Release -eq '1.6.1') {
    $reference = Join-Path $root 'local-data/rtx-remix/upstream/dxvk-remix-audit-1.6.1'
    $work = Join-Path $root 'local-data/rtx-remix/direct-camera-bridge-work-1.6.1'
    $patchName = 'camera-1.6.1-v1.patch'
    $manifestName = 'manifest-1.6.1.json'
}
if ($WorkDirectory) { $work = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($WorkDirectory) }
$patchDirectory = Join-Path $PSScriptRoot '../../../patches/direct-camera-bridge'
$patch = Join-Path $patchDirectory $patchName
$manifest = Get-Content -LiteralPath (Join-Path $patchDirectory $manifestName) -Raw -Encoding UTF8 | ConvertFrom-Json
if ((Get-FileHash -LiteralPath $patch -Algorithm SHA256).Hash -ne $manifest.patchSha256) { throw 'Patch hash mismatch' }
if (-not (Test-Path -LiteralPath $work)) {
    if ($VerifyOnly) { throw 'Working checkout is missing' }
    & git -c core.autocrlf=false clone --shared --no-checkout $reference $work
    if ($LASTEXITCODE -ne 0) { throw 'Local clone failed' }
    if ($Release -eq '1.6.1') {
        & git -C $work config core.autocrlf false
        if ($LASTEXITCODE -ne 0) { throw 'Cannot configure LF source checkout' }
    }
    & git -C $work checkout --detach $manifest.baseRevision
    if ($LASTEXITCODE -ne 0) { throw 'Base checkout failed' }
}
if ($Release -eq '1.6.1' -or $WorkDirectory) {
    $workPath = (Resolve-Path -LiteralPath $work).Path
    $referencePath = [IO.Path]::GetFullPath($reference)
    if ($workPath -eq $referencePath) { throw 'Select a separate working checkout' }
}
$base = & git -C $work rev-parse HEAD
if ($LASTEXITCODE -ne 0 -or $base -ne $manifest.baseRevision) { throw 'Worktree has an unexpected base revision' }
# A clean checkout fails the reverse probe, so keep Git's diagnostic non-terminal.
$probePreference = $ErrorActionPreference
try {
    $ErrorActionPreference = 'Continue'
    $null = & git -C $work apply --reverse --check $patch 2>&1
    $alreadyApplied = $LASTEXITCODE -eq 0
} finally {
    $ErrorActionPreference = $probePreference
}
if (-not $alreadyApplied) {
    if ($VerifyOnly) { throw 'Camera patch is missing or differs from its manifest' }
    $whitespaceOptions = @()
    if ($Release -eq '1.6.1') { $whitespaceOptions += '--whitespace=error' }
    & git -C $work apply --check @whitespaceOptions $patch
    if ($LASTEXITCODE -ne 0) { throw 'Patch does not apply; existing work was preserved' }
    & git -C $work apply @whitespaceOptions $patch
    if ($LASTEXITCODE -ne 0) { throw 'Patch application failed' }
}
foreach ($entry in $manifest.patchedFiles) {
    $path = Join-Path $work $entry.path
    # Git's Windows checkout may use CRLF; compare the explicit canonical LF
    # source digest; detailed build-input provenance is stored privately.
    $bytes = [Text.Encoding]::UTF8.GetBytes([IO.File]::ReadAllText($path).Replace("`r`n","`n"))
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $hash = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','') } finally { $sha.Dispose() }
    if ($hash -ne $entry.lfSha256) { throw "Patched file mismatch: $($entry.path)" }
}
if ($InitializeDetours -and -not $VerifyOnly) {
    & git -C $work submodule update --init --depth 1 -- submodules/Detours
    if ($LASTEXITCODE -ne 0) { throw 'Pinned Detours dependency preparation failed' }
}
Write-Output "Prepared camera bridge worktree: $work"
