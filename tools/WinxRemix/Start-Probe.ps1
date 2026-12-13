param(
    [Parameter(Mandatory=$true)][ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$Name,
    [string]$GameDirectory='local-data/Winx Club',
    [ValidateSet('system','remix')][string]$Backend = 'remix',
    [switch]$Raytracing,
    [switch]$NormalizeFVF,
    [switch]$ExplicitMipLevels,
    [switch]$ImmediateTextureUpload,
    [switch]$TextureReadback,
    [switch]$ResubmitTextures,
    [switch]$NativeMipWriteLock,
    [switch]$OrthographicUi,
    [switch]$FitWindow,
    [switch]$ViewportScale,
    [switch]$MenuBackground,
    [switch]$SkyLayers,
    [switch]$SkipLegacyProjectedShadows,
    [switch]$OpaqueAlphaTest,
    [switch]$NoDrawTrace,
    [switch]$DebugMenu,
    [switch]$LiveConfig,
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
    [switch]$SceneAudit,
    [switch]$SceneLights,
    [switch]$NativeLightSource,
    [switch]$NativeLightSubmit,
    [switch]$SceneGeometry,
    [ValidateRange(0,1000)][float]$LightGain = 10,
    [switch]$Windowed,
    [switch]$SurfaceRoles,
    [switch]$AutoSurfaceRoles,
    [ValidateScript({ $_ -eq 0 -or ($_ -ge 1 -and $_ -le 37) -or ($_ -ge 41 -and $_ -le 49) })][int]$StartLevel = 0,
    [hashtable]$ConfigOverride = @{}
)
$ErrorActionPreference = 'Stop'
if ($NativeMipWriteLock -and ($Backend -ne 'remix' -or -not $Raytracing -or $ResubmitTextures)) {
    throw 'NativeMipWriteLock requires RTX mode with ResubmitTextures disabled'
}
if ($SkinSubmit) {
    if ($Backend -ne 'remix' -or -not $Raytracing) { throw 'SkinSubmit requires the RTX backend with the skinning bridge and renderer extensions' }
    $SkinDrawAudit=$true; $NativeCameraSubmit=$true; $NativeLightSubmit=$true; $MaterialChannels=$true
    $AutoSurfaceRoles=$true; $OpaqueAlphaTest=$true
}
if ($NativeLightSubmit) { $NativeLightSource=$true }
if ($NativeLightSource) { $SceneLights=$true }
if ($SkinDrawAudit) { $NativeSkinPackets=$true; $NativeUpdateSource=$true }
if ($LightWorldObserver) { $NativeUpdateSource=$true; if(-not $DebugMenu) { throw 'LightWorldObserver requires the hash-verified DebugMenu executable' } }
if ($GeometrySnapshotObserver) {
    if (-not $DebugMenu) { throw 'GeometrySnapshotObserver requires the hash-verified DebugMenu executable' }
    $NativeMeshSource=$true; $NativeCameraSource=$true; $NativeUpdateSource=$true
}
if ($NativeSkinPackets) { $NativeSkinSource=$true; $ShaderSemantics=$true }
if ($NativeSkinSource) { $NativeOwnerSource=$true }
if ($SelectedSceneSubmit) { $IndependentSceneSubmit=$true }
if ($IndependentSceneSubmit) { $IndependentSceneSource=$true; $NativeMeshSubmit=$true; $NativeCameraSubmit=$true; $NativeMaterialSubmit=$true; $MaterialChannels=$true }
if ($MaterialGeometryProbe -and -not $MaterialChannels) { throw 'MaterialGeometryProbe requires MaterialChannels' }
if ($MaterialChannels -and (-not $AutoSurfaceRoles -or -not $SceneLights)) { throw 'MaterialChannels requires AutoSurfaceRoles and SceneLights' }
if ($ShaderSemantics -and -not $DebugMenu) { throw 'Shader semantics require the hash-verified DebugMenu executable' }
if ($ShaderSemantics) { $ShaderAudit=$true; $MaterialAudit=$true }
if ($NativeDrawAudit -and -not $DebugMenu) { throw 'Native draw audit requires the hash-verified DebugMenu executable' }
if ($NativeDrawAudit) { $MaterialAudit=$true }
if ($IndependentSceneSource) { $NativeUpdateSource=$true; $NativeOwnerSource=$true; $NativeMaterialSource=$true; $NativeCameraSource=$true }
if ($NativeUpdateSource) { $NativeCameraSource=$true }
if ($NativeMaterialSubmit) { $NativeMaterialSource=$true; $LiveConfig=$true }
if ($NativeMaterialSource) { $NativeMeshSource=$true }
if ($NativeOwnerSource) { $NativeMeshSource=$true; $SceneGeometry=$true }
$skinPacketSystemCapture=$NativeSkinPackets -and $Backend -eq 'system' -and -not $Raytracing
if ($NativeOwnerSource -and (-not $DebugMenu -or (-not $skinPacketSystemCapture -and ($Backend -ne 'remix' -or -not $Raytracing)))) { throw 'Native owner source requires verified DebugMenu and RTX, or system Skin packet capture' }
if ($NativeMaterialSource -and (-not $MaterialChannels -or $Backend -ne 'remix' -or -not $Raytracing)) { throw 'Native material source requires RTX MaterialChannels' }
if ($NativeMeshSubmit) { $NativeMeshSource=$true }
if ($NativeCameraSubmit) { $NativeCameraSource=$true; $LiveConfig=$true }
if ($NativeCameraSource -and -not $DebugMenu) { throw 'Native camera requires the hash-verified DebugMenu executable' }
if ($NativeCameraSubmit -and ($Backend -ne 'remix' -or -not $Raytracing)) { throw 'Native camera submission requires RTX' }
if ($NativeMeshSource -and -not $DebugMenu) { throw 'Native mesh source requires the hash-verified DebugMenu executable' }
if ($NativeMeshSubmit -and (-not $MaterialChannels -or $Backend -ne 'remix' -or -not $Raytracing)) { throw 'Native mesh submission requires RTX MaterialChannels' }
if ($Windowed -and -not $StartLevel) { throw 'Windowed override requires an isolated StartLevel run' }
if ($SceneAudit -and -not $DebugMenu) { throw 'Scene audit requires the hash-verified DebugMenu executable' }
if ($SceneLights -and (-not $DebugMenu -or $Backend -ne 'remix' -or -not $Raytracing)) { throw 'Scene lights require RTX and the hash-verified DebugMenu executable' }
if ($SceneGeometry -and (-not $DebugMenu -or (-not $skinPacketSystemCapture -and ($Backend -ne 'remix' -or -not $Raytracing)))) { throw 'Scene geometry requires verified DebugMenu and RTX, or system Skin packet capture' }
if ($SkipLegacyProjectedShadows -and ($Backend -ne 'remix' -or -not $Raytracing)) { throw 'Legacy shadow filtering requires the RTX mode' }
if ($OpaqueAlphaTest -and ($Backend -ne 'remix' -or -not $Raytracing)) { throw 'Opaque alpha normalization requires the RTX mode' }
if ($SurfaceRoles -and ($Backend -ne 'remix' -or -not $Raytracing)) { throw 'Surface roles require the RTX backend' }
if ($AutoSurfaceRoles -and ($Backend -ne 'remix' -or -not $Raytracing -or $SurfaceRoles -or -not $OpaqueAlphaTest)) { throw 'Automatic surface roles require RTX and OpaqueAlphaTest, without legacy SurfaceRoles' }
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$skinContractPath=$null
if ($SkinDrawAudit) {
    if (-not $SkinShaderContracts) { throw 'SkinDrawAudit requires prepared SkinShaderContracts' }
    $skinContractPath=[IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($SkinShaderContracts)) { $SkinShaderContracts } else { Join-Path $root $SkinShaderContracts }))
    if (-not (Test-Path -LiteralPath $skinContractPath -PathType Leaf) -or (Get-Item -LiteralPath $skinContractPath).Length -gt 1MB) { throw 'Missing or unbounded Skin shader contracts' }
}
$game = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($GameDirectory)) { $GameDirectory } else { Join-Path $root $GameDirectory }))
if (-not $game.StartsWith($root+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw 'Game directory must be inside this workspace' }
if (Get-Process WinxClub,WinxClubDebug,NvRemixBridge -ErrorAction SilentlyContinue) { throw 'Close the previous game/bridge before starting another run' }
$executable = Join-Path $game $(if ($DebugMenu) { 'WinxClubDebug.exe' } else { 'WinxClub.exe' })
if ($DebugMenu -and (Get-FileHash -LiteralPath $executable).Hash -ne 'C27EA9DB4228781A12A90AE808807D4AF1397A7E40DD8F5FFF28F3C87CC62CDB') {
    throw 'The existing debug executable differs from the documented F1-menu build'
}
if ($NativeMipWriteLock -and -not $DebugMenu -and
    (Get-FileHash -LiteralPath $executable).Hash -ne '3F022480BF55045DA4BF692E4BC8862ED38FC024E8A964A558FBDFDF646DFC4F') {
    throw 'NativeMipWriteLock requires the verified Winx PC 1.03 retail executable'
}
$run = Join-Path $root "local-data/rtx-remix/runs/$Name"
if (Test-Path -LiteralPath $run) { throw 'Choose a fresh run name to preserve evidence' }
New-Item -ItemType Directory -Path $run | Out-Null
if ($NativeSkinPackets) { New-Item -ItemType Directory -Path (Join-Path $run 'skin-packets') | Out-Null }
if ($SkinDrawAudit) { Copy-Item -LiteralPath $skinContractPath -Destination (Join-Path $run 'skin-shaders.wsf') }
if ($AutoSurfaceRoles) { New-Item -ItemType Directory -Path (Join-Path $run 'surface-assets') | Out-Null }
$config = Join-Path $run 'rtx.conf'
$text = [IO.File]::ReadAllText((Join-Path $game 'rtx.conf'))
$text = $text.Replace('rtx.useVertexCapture - True','rtx.useVertexCapture = True')
$text += "`r`nrtx.enableRaytracing = $($Raytracing.IsPresent.ToString())`r`n"
if ($ImmediateTextureUpload) { $text += "d3d9.evictManagedOnUnlock = True`r`n" }
foreach ($key in ($ConfigOverride.Keys | Sort-Object)) {
    if ($key -notmatch '^[a-zA-Z0-9_.]+$' -or "$($ConfigOverride[$key])" -match '[\r\n]') { throw 'Invalid config override' }
    $text += "$key = $($ConfigOverride[$key])`r`n"
}
if ($AutoSurfaceRoles) {
    # The adapter owns these categories per draw. No persistent texture lists.
    $text += "`r`nrtx.decalTextures = `r`nrtx.dynamicDecalTextures = `r`nrtx.singleOffsetDecalTextures = `r`nrtx.nonOffsetDecalTextures = `r`nrtx.useObsoleteHashOnTextureUpload = False`r`n"
}
if ($SceneLights) {
    # This mode owns legacy/API routing. Begin on the legacy path until a
    # complete validated native registry has been submitted successfully.
    $text += "`r`nrtx.ignoreGameDirectionalLights = False`r`nrtx.ignoreGamePointLights = False`r`nrtx.ignoreGameSpotLights = False`r`n"
}
[IO.File]::WriteAllText($config,$text,[Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath (Join-Path $game 'd3d9.dll') -Destination (Join-Path $run 'd3d9.dll')
foreach ($file in @('user.conf','winx.ini')) {
    Copy-Item -LiteralPath (Join-Path $game $file) -Destination (Join-Path $run "$file.before")
}
Copy-Item -LiteralPath (Join-Path $game 'Media/Saved') -Destination (Join-Path $run 'saves-before') -Recurse
$workingDirectory = $game
if ($StartLevel) {
    # Own isolated test workspace; the game's existing startLevel configuration
    # route is also used by NativeLaunchWorkspace. Preserve the installed INI.
    $workingDirectory = Join-Path $run 'workdir'
    New-Item -ItemType Directory -Path $workingDirectory | Out-Null
    $ini = [IO.File]::ReadAllText((Join-Path $game 'winx.ini'))
    $ini = [regex]::Replace($ini, '(?im)^\s*(startLevel|showCinematics)\s*=.*$', '')
    $ini += "`r`nshowCinematics=false`r`nstartLevel=$StartLevel`r`n"
    if ($Windowed) {
        $ini = [regex]::Replace($ini, '(?im)^\s*fullScreen\s*=.*$', '')
        $ini += "fullScreen=false`r`n"
    }
    [IO.File]::WriteAllText((Join-Path $workingDirectory 'winx.ini'), $ini, [Text.UTF8Encoding]::new($false))
    Copy-Item -LiteralPath (Join-Path $game 'Shaders') -Destination (Join-Path $workingDirectory 'Shaders') -Recurse
    Copy-Item -LiteralPath (Join-Path $game 'user.conf') -Destination (Join-Path $workingDirectory 'user.conf')
}
if ($SurfaceRoles) {
    $surfaceRoleSource = Join-Path $PSScriptRoot 'config/surface-roles/mod.usda'
    $surfaceRoleDirectory = Join-Path $workingDirectory 'rtx-remix/mods/winx-surface-roles'
    New-Item -ItemType Directory -Force -Path $surfaceRoleDirectory | Out-Null
    Copy-Item -LiteralPath $surfaceRoleSource -Destination (Join-Path $surfaceRoleDirectory 'mod.usda')
}
if ($AutoSurfaceRoles) {
    $legacyRoleFile = Join-Path $workingDirectory 'rtx-remix/mods/winx-surface-roles/mod.usda'
    if (Test-Path -LiteralPath $legacyRoleFile) {
        $ownedRoleSource = Join-Path $PSScriptRoot 'config/surface-roles/mod.usda'
        if ((Get-FileHash -LiteralPath $legacyRoleFile).Hash -ne (Get-FileHash -LiteralPath $ownedRoleSource).Hash) {
            throw 'Legacy surface-role mod was modified; preserve it and disable it explicitly before using automatic roles'
        }
        Copy-Item -LiteralPath $legacyRoleFile -Destination (Join-Path $run 'legacy-surface-roles.usda.before')
        Remove-Item -LiteralPath $legacyRoleFile
    }
}
if ($ShaderAudit) {
    New-Item -ItemType Directory -Path (Join-Path $run 'shaders-client'),(Join-Path $run 'shaders-server') | Out-Null
}
$savedEnvironment = @{}
$gameProcess = $null
$launchError = $null
try {
if ($LiveConfig -or $AutoSurfaceRoles -or $SceneLights) {
    if ($Backend -ne 'remix') { throw 'Live config requires the Remix backend' }
    $bridgeConfig = Join-Path $game '.trex/bridge.conf'
    $bridgeExisted = Test-Path -LiteralPath $bridgeConfig
    $bridgeText = ''
    if ($bridgeExisted) {
        Copy-Item -LiteralPath $bridgeConfig -Destination (Join-Path $run 'bridge.conf.before')
        $bridgeText = [IO.File]::ReadAllText((Join-Path $run 'bridge.conf.before'))
    }
    $bridgeText += "`r`nexposeRemixApi = True`r`n"
    $beforeSha256=$(if ($bridgeExisted) { (Get-FileHash -LiteralPath (Join-Path $run 'bridge.conf.before')).Hash } else { $null })
    if ($bridgeExisted -and (Get-FileHash -LiteralPath $bridgeConfig).Hash -ne $beforeSha256) { throw 'Bridge config changed before temporary update; preserving it' }
    if (-not $bridgeExisted -and (Test-Path -LiteralPath $bridgeConfig)) { throw 'Bridge config appeared before temporary update; preserving it' }
    $temporaryBytes=[Text.UTF8Encoding]::new($false).GetBytes($bridgeText)
    $sha256=[Security.Cryptography.SHA256]::Create()
    try { $temporarySha256=[BitConverter]::ToString($sha256.ComputeHash($temporaryBytes)).Replace('-','') } finally { $sha256.Dispose() }
    # Publish undo provenance before mutation. Ambiguous partial IO still
    # fails closed instead of overwriting independently changed content.
    @{ schema=2; existed=$bridgeExisted; targetPath=$bridgeConfig; beforeSha256=$beforeSha256; temporarySha256=$temporarySha256 } |
        ConvertTo-Json | Set-Content -LiteralPath (Join-Path $run 'bridge-config-state.json') -Encoding UTF8
    [IO.File]::WriteAllBytes($bridgeConfig,$temporaryBytes)
    [IO.File]::WriteAllText((Join-Path $run 'live.conf'),'# Diagnostic settings only; restart to clear them.',[Text.UTF8Encoding]::new($false))
}
# Record the effective bridge configuration as well as renderer settings. This
# is also needed for ordinary runs, without the diagnostic LiveConfig switch.
$bridgeConfigSha256 = $null
if ($Backend -eq 'remix') {
    $activeBridgeConfig = Join-Path $game '.trex/bridge.conf'
    if (Test-Path -LiteralPath $activeBridgeConfig) {
        Copy-Item -LiteralPath $activeBridgeConfig -Destination (Join-Path $run 'bridge.conf')
        $bridgeConfigSha256 = (Get-FileHash -LiteralPath (Join-Path $run 'bridge.conf')).Hash
    }
}
$values = @{
    WINX_REMIX_BACKEND=$Backend
    WINX_REMIX_TRACE=$(if ($NoDrawTrace) { $null } else { Join-Path $run 'draws.jsonl' })
    WINX_REMIX_NORMALIZE_FVF=$(if ($NormalizeFVF) { '1' } else { '0' })
    WINX_REMIX_EXPLICIT_MIPS=$(if ($ExplicitMipLevels) { '1' } else { '0' })
    WINX_REMIX_TEXTURE_READBACK=$(if ($TextureReadback) { '1' } else { '0' })
    WINX_REMIX_RESUBMIT_TEXTURES=$(if ($ResubmitTextures) { '1' } else { '0' })
    WINX_REMIX_NATIVE_MIP_WRITE_LOCK=$(if ($NativeMipWriteLock) { '1' } else { '0' })
    WINX_REMIX_ORTHOGRAPHIC_UI=$(if ($OrthographicUi) { '1' } else { '0' })
    WINX_REMIX_FIT_WINDOW=$(if ($FitWindow) { '1' } else { '0' })
    WINX_REMIX_VIEWPORT_SCALE=$(if ($ViewportScale) { '1' } else { '0' })
    WINX_REMIX_MENU_BACKGROUND=$(if ($MenuBackground) { '1' } else { '0' })
    WINX_REMIX_SKY_LAYERS=$(if ($SkyLayers) { '1' } else { '0' })
    WINX_REMIX_SKIP_LEGACY_PROJECTED_SHADOWS=$(if ($SkipLegacyProjectedShadows) { '1' } else { '0' })
    WINX_REMIX_OPAQUE_ALPHA_TEST=$(if ($OpaqueAlphaTest) { '1' } else { '0' })
    WINX_REMIX_AUTO_SURFACE_ROLES=$(if ($AutoSurfaceRoles) { '1' } else { '0' })
    WINX_REMIX_MATERIAL_CHANNELS=$(if ($MaterialChannels) { '1' } else { '0' })
    WINX_REMIX_GEOMETRY_PROBE=$(if ($MaterialGeometryProbe) { Join-Path $run 'material-geometry.bin' } else { $null })
    WINX_REMIX_SURFACE_AUDIT=$(if ($AutoSurfaceRoles) { Join-Path $run 'surface-roles.jsonl' } else { $null })
    WINX_REMIX_SURFACE_ASSETS=$(if ($AutoSurfaceRoles) { Join-Path $run 'surface-assets' } else { $null })
    WINX_REMIX_LIVE_CONFIG=$(if ($LiveConfig) { Join-Path $run 'live.conf' } else { $null })
    WINX_REMIX_SHADER_AUDIT=$(if ($ShaderAudit) { Join-Path $run 'shaders-client' } else { $null })
    WINX_REMIX_SHADER_SEMANTICS=$(if ($ShaderSemantics) { Join-Path $run 'shader-semantics.jsonl' } else { $null })
    WINX_REMIX_MATERIAL_AUDIT=$(if ($MaterialAudit) { Join-Path $run 'materials.jsonl' } else { $null })
    WINX_REMIX_NATIVE_DRAW_AUDIT=$(if ($NativeDrawAudit) { Join-Path $run 'native-draws.jsonl' } else { $null })
    WINX_REMIX_NATIVE_MESH_SOURCE=$(if ($NativeMeshSource) { Join-Path $run 'native-mesh-source.jsonl' } else { $null })
    WINX_REMIX_NATIVE_MESH_SUBMIT=$(if ($NativeMeshSubmit) { '1' } else { '0' })
    WINX_REMIX_NATIVE_CAMERA_SOURCE=$(if ($NativeCameraSource) { Join-Path $run 'native-camera-source.jsonl' } else { $null })
    WINX_REMIX_NATIVE_CAMERA_SUBMIT=$(if ($NativeCameraSubmit) { '1' } else { '0' })
    WINX_REMIX_NATIVE_MATERIAL_SOURCE=$(if ($NativeMaterialSource) { Join-Path $run 'native-material-source.jsonl' } else { $null })
    WINX_REMIX_NATIVE_MATERIAL_SUBMIT=$(if ($NativeMaterialSubmit) { '1' } else { '0' })
    WINX_REMIX_NATIVE_OWNER_SOURCE=$(if ($NativeOwnerSource -or $GeometrySnapshotObserver) { Join-Path $run 'native-owner-source.jsonl' } else { $null })
    WINX_REMIX_NATIVE_SKIN_SOURCE=$(if ($NativeSkinSource) { Join-Path $run 'native-skin-source.jsonl' } else { $null })
    WINX_REMIX_NATIVE_SKIN_VERTICES=$(if ($NativeSkinSource) { Join-Path $run 'native-skin-vertices.jsonl' } else { $null })
    WINX_REMIX_NATIVE_SKIN_PACKETS=$(if ($NativeSkinPackets) { Join-Path $run 'skin-packets' } else { $null })
    WINX_REMIX_SKIN_DRAW_AUDIT=$(if ($SkinDrawAudit) { Join-Path $run 'skin-draw-source.jsonl' } else { $null })
    WINX_REMIX_SKIN_SHADER_CONTRACT=$(if ($SkinDrawAudit) { Join-Path $run 'skin-shaders.wsf' } else { $null })
    WINX_REMIX_SKIN_SUBMIT=$(if ($SkinSubmit) { '1' } else { $null })
    WINX_REMIX_NATIVE_UPDATE_SOURCE=$(if ($NativeUpdateSource) { Join-Path $run 'native-update-source.jsonl' } else { $null })
    WINX_REMIX_LIGHT_WORLD_OBSERVER=$(if ($LightWorldObserver) { Join-Path $run 'light-world-observer.jsonl' } else { $null })
    WINX_REMIX_GEOMETRY_SNAPSHOT_OBSERVER=$(if ($GeometrySnapshotObserver) { Join-Path $run 'geometry-snapshot-observer.jsonl' } else { $null })
    WINX_REMIX_INDEPENDENT_SCENE_SOURCE=$(if ($IndependentSceneSource) { Join-Path $run 'independent-scene-source.jsonl' } else { $null })
    WINX_REMIX_INDEPENDENT_SCENE_SUBMIT=$(if ($IndependentSceneSubmit) { Join-Path $run 'independent-scene-submit.jsonl' } else { $null })
    WINX_REMIX_SELECTED_SCENE_SUBMIT=$(if ($SelectedSceneSubmit) { Join-Path $run 'selected-scene-submit.jsonl' } else { $null })
    REMIX_BRIDGE_INSTANCE_AUDIT=$(if ($BridgeInstanceAudit) { Join-Path $run 'renderer-instance-audit.jsonl' } else { $null })
    WINX_REMIX_NATIVE_TRANSPORT_SOURCE=$(if ($IndependentSceneSource -or $NativeSkinPackets -or $GeometrySnapshotObserver) { Join-Path $run 'native-transport-source.jsonl' } else { $null })
    WINX_REMIX_SCENE_AUDIT=$(if ($SceneAudit) { Join-Path $run 'scene-audit.jsonl' } else { $null })
    WINX_REMIX_SCENE_LIGHTS=$(if ($SceneLights) { '1' } else { '0' })
    WINX_REMIX_NATIVE_LIGHT_SOURCE=$(if ($NativeLightSource) { Join-Path $run 'native-light-source.jsonl' } else { $null })
    WINX_REMIX_NATIVE_LIGHT_SUBMIT=$(if ($NativeLightSubmit) { '1' } else { '0' })
    WINX_REMIX_SCENE_GEOMETRY=$(if ($SceneGeometry) { '1' } else { '0' })
    WINX_REMIX_SCENE_OBSERVE_ONLY=$(if ($skinPacketSystemCapture) { '1' } else { '0' })
    WINX_REMIX_GEOMETRY_AUDIT=$(if ($SceneGeometry) { Join-Path $run 'scene-geometry.jsonl' } else { $null })
    WINX_REMIX_LIGHT_GAIN=$LightGain.ToString([Globalization.CultureInfo]::InvariantCulture)
    WINX_REMIX_LIGHT_AUDIT=$(if ($SceneLights) { Join-Path $run 'scene-lights.jsonl' } else { $null })
    DXVK_SHADER_DUMP_PATH=$(if ($ShaderAudit -and $Backend -eq 'remix') { Join-Path $run 'shaders-server' } else { $null })
    DXVK_RTX_CONFIG_FILE=$config
}
    foreach ($key in $values.Keys) {
        $savedEnvironment[$key]=[Environment]::GetEnvironmentVariable($key,'Process')
        [Environment]::SetEnvironmentVariable($key,$values[$key],'Process')
    }
    $gameProcess=Start-Process -FilePath $executable -WorkingDirectory $workingDirectory -WindowStyle Normal -PassThru
    if ($LiveConfig -or $AutoSurfaceRoles -or $SceneLights) {
        $restoreScript = Join-Path $PSScriptRoot 'scripts/runtime/Restore-LiveConfig.ps1'
        Start-Process -FilePath powershell -WindowStyle Hidden -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-File',('"'+$restoreScript+'"'),'-Run',('"'+$run+'"'),'-GamePid',$gameProcess.Id) | Out-Null
    }
    @{
        pid=$gameProcess.Id; started=(Get-Date).ToString('o'); environment=$values
        proxySha256=(Get-FileHash -LiteralPath (Join-Path $run 'd3d9.dll')).Hash
        executable=$executable; executableSha256=(Get-FileHash -LiteralPath $executable).Hash
        gameDirectory=$game; workingDirectory=$workingDirectory; startLevel=$StartLevel
        windowedOverride=$Windowed.IsPresent
        surfaceRolesSha256=$(if ($SurfaceRoles) { (Get-FileHash -LiteralPath $surfaceRoleSource).Hash } else { $null })
        autoSurfaceRoles=$AutoSurfaceRoles.IsPresent
        sceneAudit=$SceneAudit.IsPresent
        materialAudit=$MaterialAudit.IsPresent
        nativeDrawAudit=$NativeDrawAudit.IsPresent
        nativeMeshSource=$NativeMeshSource.IsPresent
        nativeMeshSubmit=$NativeMeshSubmit.IsPresent
        nativeCameraSource=$NativeCameraSource.IsPresent
        nativeCameraSubmit=$NativeCameraSubmit.IsPresent
        nativeMaterialSource=$NativeMaterialSource.IsPresent
        nativeMaterialSubmit=$NativeMaterialSubmit.IsPresent
        nativeOwnerSource=($NativeOwnerSource.IsPresent -or $GeometrySnapshotObserver.IsPresent)
        nativeSkinSource=$NativeSkinSource.IsPresent
        nativeSkinPackets=$NativeSkinPackets.IsPresent
        skinDrawAudit=$SkinDrawAudit.IsPresent
        skinSubmit=$SkinSubmit.IsPresent
        skinShaderContractsSha256=$(if ($SkinDrawAudit) { (Get-FileHash -LiteralPath (Join-Path $run 'skin-shaders.wsf')).Hash } else { $null })
        sceneObserveOnly=$skinPacketSystemCapture
        nativeUpdateSource=$NativeUpdateSource.IsPresent
        lightWorldObserver=$LightWorldObserver.IsPresent
        geometrySnapshotObserver=$GeometrySnapshotObserver.IsPresent
        independentSceneSource=$IndependentSceneSource.IsPresent
        independentSceneSubmit=$IndependentSceneSubmit.IsPresent
        selectedSceneSubmit=$SelectedSceneSubmit.IsPresent
        bridgeInstanceAudit=$BridgeInstanceAudit.IsPresent
        remixClientSha256=$(if ($Backend -eq 'remix') { (Get-FileHash -LiteralPath (Join-Path $game 'd3d9.remix-original.dll')).Hash } else { $null })
        remixServerSha256=$(if ($Backend -eq 'remix') { (Get-FileHash -LiteralPath (Join-Path $game '.trex/NvRemixBridge.exe')).Hash } else { $null })
        remixRendererSha256=$(if ($Backend -eq 'remix') { (Get-FileHash -LiteralPath (Join-Path $game '.trex/d3d9.dll')).Hash } else { $null })
        materialChannels=$MaterialChannels.IsPresent
        shaderSemantics=$ShaderSemantics.IsPresent
        sceneLights=$SceneLights.IsPresent
        nativeLightSource=$NativeLightSource.IsPresent
        nativeLightSubmit=$NativeLightSubmit.IsPresent
        sceneGeometry=$SceneGeometry.IsPresent
        sceneLightGain=$LightGain
        bridgeConfigSha256=$bridgeConfigSha256
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $run 'launch.json') -Encoding UTF8
    $launch=Get-Content -LiteralPath (Join-Path $run 'launch.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    Write-Output "Game=$game"
    Write-Output "Adapter=$($launch.proxySha256) Client=$($launch.remixClientSha256)"
    Write-Output "Renderer=$($launch.remixRendererSha256) Server=$($launch.remixServerSha256)"
    Write-Output "PID=$($gameProcess.Id) Run=$run"
} catch {
    $launchError=$_
    if (-not $gameProcess) {
        $rollbackError=$null
        $configState=Join-Path $run 'bridge-config-state.json'
        if (Test-Path -LiteralPath $configState) {
            try { & (Join-Path $PSScriptRoot 'scripts/runtime/Restore-LiveConfig.ps1') -Run $run }
            catch {
                $rollbackError=$_.Exception.ToString()
                $launchError.Exception.Data['WinxRemixConfigRollbackError']=$rollbackError
                Write-Warning ('Launch failed and config rollback was refused/failed: '+$_.Exception.Message) -WarningAction Continue
            }
        }
        try {
            @{ schema=1; gameProcessCreated=$false; error=$launchError.Exception.ToString(); rollbackAttempted=(Test-Path -LiteralPath $configState);
               rollbackError=$rollbackError; restored=(Test-Path -LiteralPath (Join-Path $run 'bridge-config-restored.json')) } |
                ConvertTo-Json | Set-Content -LiteralPath (Join-Path $run 'launch-failure.json') -Encoding UTF8
        } catch { $launchError.Exception.Data['WinxRemixFailureReceiptError']=$_.Exception.Message }
    }
    throw $launchError
} finally {
    foreach ($key in $savedEnvironment.Keys) { [Environment]::SetEnvironmentVariable($key,$savedEnvironment[$key],'Process') }
}
