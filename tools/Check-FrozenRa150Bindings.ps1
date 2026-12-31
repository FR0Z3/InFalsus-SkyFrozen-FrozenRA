param(
  [string]$Root = (Split-Path $PSScriptRoot -Parent),
  [string]$GameDir = 'E:\Misc\DSH-InFalsus-CHN-Translation\InFalsus-CHN-Translation\gameFolder',
  [string]$Dll = ''
)
# Offline binding check for FrozenRA (1.2.1 decompiled, retargeted to In Falsus 1.5.0 interop).
# Pure metadata: does not load Unity or the game.
$ErrorActionPreference = 'Stop'
if (-not $Dll) { $Dll = Join-Path $Root 'src\FrozenRA\bin\Debug\net6.0\FrozenRA.dll' }
$interop = Join-Path $GameDir 'BepInEx\interop'
$core = Join-Path $GameDir 'BepInEx\core'
Add-Type -Path (Join-Path $core 'Mono.Cecil.dll')

if (-not (Test-Path -LiteralPath $Dll)) { throw "built DLL not found: $Dll" }
$asm = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($Dll)

$idx = @{}
function Add-TypesRecursive($types) {
  foreach ($t in $types) {
    $idx[$t.FullName] = $t
    # Also index generic type definitions by name without instantiation args.
    if ($t.HasGenericParameters) {
      $idx[($t.FullName -replace '`\d+$', '')] = $t
    }
    if ($t.HasNestedTypes) { Add-TypesRecursive $t.NestedTypes }
  }
}
foreach ($refName in 'Game.dll','Game.Data.dll','Game.Common.dll','Game.UI.Common.dll','Game.Input.dll','Il2Cppmscorlib.dll') {
  $p = Join-Path $interop $refName
  if (-not (Test-Path -LiteralPath $p)) { continue }
  $a = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($p)
  Add-TypesRecursive $a.MainModule.Types
}

$missing = @()
$checked = 0
foreach ($mr in $asm.MainModule.GetMemberReferences()) {
  $dn = $mr.DeclaringType.FullName
  if ($dn -notmatch '^ifapp\.|^_l\.|^_K\.|^_b\.') { continue }
  $checked++
  $t = $idx[$dn]
  if (-not $t) { $t = $idx[($dn -replace '<.*$','') + '`1'] }
  if (-not $t) { $t = $idx[($dn -replace '<.*$','')] }
  if (-not $t) { $t = $idx[($dn -replace '`1$','')] }
  if (-not $t) { $t = $idx[($dn -replace '`\d+$','')] }
  if (-not $t) { $t = $idx[($dn -replace '<.*$','') -replace '`\d+$',''] }
  if (-not $t) { $missing += "TYPE MISSING: $dn"; continue }
  $names = New-Object System.Collections.Generic.HashSet[string]
  foreach ($f in $t.Fields) { [void]$names.Add($f.Name) }
  foreach ($m in $t.Methods) { [void]$names.Add($m.Name) }
  foreach ($p in $t.Properties) { [void]$names.Add($p.Name); [void]$names.Add("get_$($p.Name)"); [void]$names.Add("set_$($p.Name)") }
  if (-not $names.Contains($mr.Name)) { $missing += "MEMBER MISSING: $dn::$($mr.Name)" }
}

# Expected 1.5.0 remaps must be present in the built DLL.
$expected = @(
  '_l._qI::get__gOb', '_l._qI::_oAb', '_l._qI::_pAb', '_l._qI::_Vbb', '_l._qI::_eBb',
  'ifapp.Game.PackData::_kxA', 'ifapp.Game.Scenes.GameScene::get__QL',
  'ifapp.Game.Scenes.GameScene::get__Em', 'ifapp.Game.Data.DataAccess::_fYA',
  'ifapp.Game.Data.DataAccess::_GYA'
)
$actual = New-Object System.Collections.Generic.HashSet[string]
foreach ($mr in $asm.MainModule.GetMemberReferences()) {
  $dn = $mr.DeclaringType.FullName
  if ($dn -match '^ifapp\.|^_l\.|^_K\.|^_b\.') { [void]$actual.Add("$dn::$($mr.Name)") }
}
$notRemapped = @($expected | Where-Object { -not $actual.Contains($_) })

# No old (1.4.x) obfuscated symbols may remain referenced.
$stale = @('_K._NH', 'ifapp.Game.Scenes.GameScene::_xn', 'ifapp.Game.Scenes.GameScene::_lN',
  'ifapp.Game.Data.DataAccess::_oLA', 'ifapp.Game.Data.DataAccess::_PLA', 'ifapp.Game.PackData::_WkA',
  '_l._qI::_vNA', '_l._qI::_VNA', '_l._qI::_ToA', '_l._qI::_bOA')
$staleHits = @($stale | Where-Object { $actual.Contains($_) })

Write-Output "built dll: $Dll"
Write-Output "game refs checked: $checked; unresolved: $($missing.Count)"
foreach ($m in ($missing | Sort-Object -Unique)) { Write-Output "  $m" }
Write-Output "expected 1.5.0 remaps present: $($expected.Count - $notRemapped.Count)/$($expected.Count)"
foreach ($m in $notRemapped) { Write-Output "  MISSING REMAP: $m" }
Write-Output "stale 1.4.x symbols still referenced: $($staleHits.Count)"
foreach ($m in $staleHits) { Write-Output "  STALE: $m" }

$resources = @($asm.MainModule.Resources | ForEach-Object { $_.Name })
$hasEditor = $resources -contains 'FrozenRA.Editor.html.gz'
Write-Output "embedded editor resource present: $hasEditor"

# Unity 6000.6: SceneHandle -> int implicit conversion throws NotImplementedException at runtime
# (runtime evidence: BepInEx LogOutput 2026-12-31 18:40, EntityId.op_Implicit stack).
# The built DLL must use SceneHandle.GetRawData() instead of the conversion.
$unityRefs = @()
foreach ($mr in $asm.MainModule.GetMemberReferences()) {
  $dn = $mr.DeclaringType.FullName
  if ($dn -eq 'UnityEngine.SceneManagement.SceneHandle' -or $dn -eq 'UnityEngine.EntityId') {
    $unityRefs += "$dn::$($mr.Name)"
  }
}
$badSceneConv = @($unityRefs | Where-Object { $_ -eq 'UnityEngine.SceneManagement.SceneHandle::op_Implicit' -or $_ -eq 'UnityEngine.EntityId::op_Implicit' })
$hasRawData = @($unityRefs | Where-Object { $_ -eq 'UnityEngine.SceneManagement.SceneHandle::GetRawData' }).Count -gt 0
Write-Output "SceneHandle/EntityId refs: $((@($unityRefs | Sort-Object -Unique)) -join ', ')"
Write-Output "deprecated SceneHandle/EntityId implicit conversion refs: $($badSceneConv.Count)"
Write-Output "uses SceneHandle.GetRawData(): $hasRawData"

$ok = ($missing.Count -eq 0 -and $notRemapped.Count -eq 0 -and $staleHits.Count -eq 0 -and $hasEditor -and $badSceneConv.Count -eq 0 -and $hasRawData)
if ($ok) { Write-Output 'RESULT: PASS' } else { Write-Output 'RESULT: FAIL' }
if (-not $ok) { exit 1 }
