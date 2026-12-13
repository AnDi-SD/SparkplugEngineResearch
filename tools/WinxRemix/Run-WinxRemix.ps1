param(
    [ValidateSet('RTX','Raster','Original')][string]$Mode='RTX',
    [string]$GameDirectory='local-data/Winx Club',
    [string]$ProbeDirectory='local-data/rtx-remix/build',
    [switch]$DebugMenu,
    [switch]$NativeMipWriteLock,
    [switch]$ShaderAudit,
    [switch]$ShaderSemantics,
    [switch]$MaterialAudit,
    [switch]$NativeDrawAudit,
    [switch]$NativeMeshSource,
    [switch]$NativeMeshSubmit,
    [switch]$NativeCameraSource,
    [switch]$NativeCameraSubmit,
    [switch]$NativeMaterialSource,
    [switch]$NativeMaterialSubmit,
    [switch]$NativeOwnerSource,
    [switch]$NativeSkinSource,
    [switch]$NativeSkinPackets,
    [switch]$SkinDrawAudit,
    [switch]$SkinSubmit,
    [string]$SkinShaderContracts,
    [switch]$NativeUpdateSource,
    [switch]$LightWorldObserver,
    [switch]$GeometrySnapshotObserver,
    [switch]$IndependentSceneSource,
    [switch]$IndependentSceneSubmit,
    [switch]$SelectedSceneSubmit,
    [switch]$BridgeInstanceAudit,
    [switch]$MaterialChannels,
    [switch]$MaterialGeometryProbe,
    [switch]$LiveConfig,
    [switch]$Windowed,
    [switch]$AutoSurfaceRoles,
    [switch]$SceneLights,
    [switch]$NativeLightSource,
    [switch]$NativeLightSubmit,
    [switch]$SceneGeometry,
    [ValidateScript({ $_ -eq 0 -or ($_ -ge 1 -and $_ -le 37) -or ($_ -ge 41 -and $_ -le 49) })][int]$StartLevel=0,
    [string]$RuntimeCohort
)
$ErrorActionPreference='Stop'
if ($SkinSubmit) {
    if ($Mode -ne 'RTX') { throw 'SkinSubmit requires RTX and the skinning bridge/renderer extensions' }
    $SkinDrawAudit=$true; $NativeCameraSubmit=$true; $NativeLightSubmit=$true; $AutoSurfaceRoles=$true; $MaterialChannels=$true
}
if ($SkinDrawAudit) { $NativeSkinPackets=$true; $NativeUpdateSource=$true }
if ($LightWorldObserver) { $NativeUpdateSource=$true; if(-not $DebugMenu) { throw 'LightWorldObserver requires the verified DebugMenu build' } }
if ($GeometrySnapshotObserver) {
    if (-not $DebugMenu) { throw 'GeometrySnapshotObserver requires the verified DebugMenu build' }
    $NativeMeshSource=$true; $NativeCameraSource=$true; $NativeUpdateSource=$true
}
if ($NativeLightSubmit) { $NativeLightSource=$true }
if ($NativeLightSource) { $SceneLights=$true }
if ($NativeSkinPackets) { $NativeSkinSource=$true }
if ($NativeSkinSource) { $NativeOwnerSource=$true }
if ($SelectedSceneSubmit) { $IndependentSceneSubmit=$true }
if ($IndependentSceneSubmit) { $IndependentSceneSource=$true; $NativeMeshSubmit=$true; $NativeCameraSubmit=$true; $NativeMaterialSubmit=$true }
if ($IndependentSceneSource) { $NativeOwnerSource=$true; $NativeUpdateSource=$true; $MaterialChannels=$true }
if ($NativeOwnerSource) { $SceneGeometry=$true }
if ($MaterialChannels -and ($Mode -ne 'RTX' -or -not $SceneLights)) { throw 'MaterialChannels requires RTX and SceneLights' }
if ($NativeMipWriteLock -and $Mode -ne 'RTX') {
    throw 'NativeMipWriteLock requires RTX mode'
}
if ($AutoSurfaceRoles -and $Mode -ne 'RTX') { throw 'AutoSurfaceRoles requires RTX mode' }
if ($SceneLights -and ($Mode -ne 'RTX' -or -not $DebugMenu)) { throw 'SceneLights requires RTX and the verified DebugMenu build' }
if ($SceneGeometry -and (-not $DebugMenu -or ($Mode -ne 'RTX' -and -not ($NativeSkinPackets -and $Mode -eq 'Original')))) { throw 'SceneGeometry requires verified DebugMenu and RTX, or Original Skin packet capture' }
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$game=[IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($GameDirectory)) { $GameDirectory } else { Join-Path $root $GameDirectory }))
$probe=[IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($ProbeDirectory)) { $ProbeDirectory } else { Join-Path $root $ProbeDirectory }))
foreach ($directory in @($game,$probe)) {
    if (-not $directory.StartsWith($root+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) {
        throw 'Game and probe directories must be inside this workspace'
    }
}
$build=Join-Path $probe 'd3d9.dll'
if (-not (Test-Path -LiteralPath $build)) { throw 'Build the adapter with Build-Probe.ps1 first' }
if ((Get-FileHash -LiteralPath (Join-Path $game 'd3d9.dll')).Hash -ne (Get-FileHash -LiteralPath $build).Hash) {
    throw 'The selected game adapter differs from the selected build. Prepare/review that runtime before running this profile.'
}
$name="play-$($Mode.ToLowerInvariant())-$(Get-Date -Format 'yyyyMMdd-HHmmss-fff')"
$options=@{ Name=$name; GameDirectory=$game; NoDrawTrace=$true }
if ($DebugMenu) { $options.DebugMenu=$true }
if ($ShaderAudit) { $options.ShaderAudit=$true }
if ($ShaderSemantics) { $options.ShaderSemantics=$true }
if ($MaterialAudit) { $options.MaterialAudit=$true }
if ($NativeDrawAudit) { $options.NativeDrawAudit=$true }
if ($NativeMeshSource -or $NativeMeshSubmit) { $options.NativeMeshSource=$true }
if ($NativeMeshSubmit) { $options.NativeMeshSubmit=$true }
if ($NativeCameraSource -or $NativeCameraSubmit) { $options.NativeCameraSource=$true }
if ($NativeCameraSubmit) { $options.NativeCameraSubmit=$true }
if ($NativeMaterialSource -or $NativeMaterialSubmit) { $options.NativeMaterialSource=$true }
if ($NativeMaterialSubmit) { $options.NativeMaterialSubmit=$true }
if ($NativeOwnerSource) { $options.NativeOwnerSource=$true }
if ($NativeSkinSource) { $options.NativeSkinSource=$true }
if ($NativeSkinPackets) { $options.NativeSkinPackets=$true }
if ($SkinDrawAudit) { $options.SkinDrawAudit=$true; $options.SkinShaderContracts=$SkinShaderContracts }
if ($SkinSubmit) { $options.SkinSubmit=$true }
if ($NativeUpdateSource) { $options.NativeUpdateSource=$true }
if ($LightWorldObserver) { $options.LightWorldObserver=$true }
if ($GeometrySnapshotObserver) { $options.GeometrySnapshotObserver=$true }
if ($IndependentSceneSource) { $options.IndependentSceneSource=$true }
if ($IndependentSceneSubmit) { $options.IndependentSceneSubmit=$true }
if ($SelectedSceneSubmit) { $options.SelectedSceneSubmit=$true }
if ($BridgeInstanceAudit) { $options.BridgeInstanceAudit=$true }
if ($NativeLightSource) { $options.NativeLightSource=$true }
if ($NativeLightSubmit) { $options.NativeLightSubmit=$true }
if ($MaterialChannels) { $options.MaterialChannels=$true }
if ($MaterialGeometryProbe) { $options.MaterialGeometryProbe=$true }
if ($LiveConfig) { $options.LiveConfig=$true }
if ($SceneLights) { $options.SceneLights=$true }
if ($SceneGeometry) { $options.SceneGeometry=$true }
if ($StartLevel) { $options.StartLevel=$StartLevel }
if ($Windowed) { $options.Windowed=$true }
if ($Mode -eq 'Original') {
    $options.Backend='system'
} else {
    $options.ExplicitMipLevels=$true
    $options.ResubmitTextures=-not $NativeMipWriteLock
    if ($NativeMipWriteLock) {
        $options.NativeMipWriteLock=$true
        $options.NoDrawTrace=$false
    }
    $options.FitWindow=$true
    $options.ViewportScale=$true
    if ($Mode -eq 'RTX') {
        $options.Raytracing=$true
        $options.OrthographicUi=$true
        $options.MenuBackground=$true
        $options.SkyLayers=$true
        $options.SkipLegacyProjectedShadows=$true
        $options.OpaqueAlphaTest=$true
        if ($AutoSurfaceRoles -or $SceneLights -or $SceneGeometry) { $options.AutoSurfaceRoles=$true }
        else { $options.SurfaceRoles=$true }
        $options.ConfigOverride=@{}
        # Historical comparison profile until stock USD capture supports API materials.
        if (-not ($AutoSurfaceRoles -or $SceneLights -or $SceneGeometry)) { $options.ConfigOverride['rtx.decalTextures']='0xFAC245110A8BD959, 0x3323174FD6FAE171' }
    }
}
$verifiedRemixRevision=$null
if ($RuntimeCohort) {
    $exe=Join-Path $game $(if($DebugMenu){'WinxClubDebug.exe'}else{'WinxClub.exe'})
    $backend=if($Mode -eq 'Original'){'system'}else{'remix'}
    $validator=Join-Path $PSScriptRoot 'scripts/runtime/validate_runtime_cohort.py'
    $validationArgs=@('--manifest',$RuntimeCohort,'--root',$root,'--launch-game',$exe,
                      '--launch-driver',$PSCommandPath,'--launch-backend',$backend)
    if($options.SurfaceRoles){$validationArgs+='--launch-surface-roles'}
    $validation=& python -X utf8 -B $validator @validationArgs
    if($LASTEXITCODE -ne 0){throw "Runtime cohort rejected: $validation"}
    $receipt=$validation | ConvertFrom-Json
    if($receipt.status -ne 'COHORT_BYTES_AND_CONTRACT_MATCH' -or -not $receipt.launchBinding) {
        throw 'Runtime cohort validator did not confirm the selected launch'
    }
    $verifiedRemixRevision=$receipt.remixRevision
    Write-Output $validation
}
if ($Mode -eq 'RTX' -and $verifiedRemixRevision -ne '0a6cd5b1ee814ec390c358e0c9c32ece8895ddc0') {
    # Preserve the established lighting profile for the legacy runtime and unbound local runs.
    $options.ConfigOverride['rtx.vertexColorIsBakedLighting']='False'
    $options.ConfigOverride['rtx.lightConversionIntensityFactor']='10'
    $options.ConfigOverride['rtx.lightConversionDistantLightFixedIntensity']='10'
    $options.ConfigOverride['rtx.localtonemap.exposure']='1'
    $options.ConfigOverride['rtx.localtonemap.shadows']='5'
}
& (Join-Path $PSScriptRoot 'Start-Probe.ps1') @options
