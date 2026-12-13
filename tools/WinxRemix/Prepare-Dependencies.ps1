param([switch]$Offline,
      [ValidateSet('1.5.2','1.6.1')][string]$RemixVersion = '1.5.2',
      [string]$RemixSourceDirectory)
$ErrorActionPreference = 'Stop'
if ($RemixVersion -eq '1.6.1') {
    $arguments = @('-B', (Join-Path $PSScriptRoot 'scripts/dependencies/prepare_remix_161.py'))
    if ($RemixSourceDirectory) { $arguments += @('--source', $RemixSourceDirectory) }
} else {
    if ($RemixSourceDirectory) { throw 'RemixSourceDirectory requires RemixVersion 1.6.1' }
    $arguments = @((Join-Path $PSScriptRoot 'scripts/dependencies/prepare_dependencies.py'))
}
if ($Offline) { $arguments += '--offline' }
$result = & python @arguments
if ($LASTEXITCODE -ne 0) { throw 'Winx Remix dependency preparation failed' }
$result
