# Runs against the built launcher. Reads the supplied package and private chart library only.
param([Parameter(Mandatory=$true)][string]$Package, [int]$ExpectedCustom = -1)
$ErrorActionPreference='Stop'
$dist=Join-Path (Split-Path -Parent $PSScriptRoot) 'dist'
[void][Reflection.Assembly]::LoadFrom((Join-Path $dist 'AmeLauncher.exe'))
$pkg=[AmeLauncher.TopologyProbe]::ResolvePackageDir($Package)
if (!$pkg) { throw 'Game package not found' }
$library=[AmeLauncher.MusicLibrary]::Scan($pkg)
$custom=@($library.Songs | Where-Object custom)
$ids=@($library.Songs | Select-Object -ExpandProperty id -Unique)
if ($ids.Count -ne $library.Songs.Count) { throw 'Duplicate ID in visible list' }
if ($ExpectedCustom -ge 0 -and $custom.Count -ne $ExpectedCustom) { throw "Expected $ExpectedCustom custom tracks, got $($custom.Count)" }
$cfg=[AmeLauncher.ConfigStore]::FromJson('{"audio":{"mode":"off"},"network":{"mode":"offline"},"unknown":{"flag":42},"display":{"targetDisplay":"B","monitorIndex":1,"exoskeletonV6":true,"singularity":true}}')
$topo=New-Object AmeLauncher.TopologySnapshotDto
$topo.Monitors.Add([AmeLauncher.MonitorInfoDto]@{ Index=1;DeviceName='A';Width=1920;Height=1080;Primary=$true;Hz=60 })
$topo.Monitors.Add([AmeLauncher.MonitorInfoDto]@{ Index=2;DeviceName='B';Width=2160;Height=3840;Orientation=3;IsPortrait=$true;Hz=60 })
$line=[AmeLauncher.TopologyProbe]::GameArguments($cfg.Display,$topo)
if ($line -notmatch '-monitor 2 -popupwindow -screen-width 2160 -screen-height 3840' -or !$cfg.Display.RotateFlip180 -or !$cfg.Display.Singularity -or $cfg.Display.SelfHealOrient -ne 3) {throw 'Wrong display'}
$roundtrip=([AmeLauncher.ConfigStore]::ToJson($cfg) | ConvertFrom-Json)
if ($roundtrip.unknown.flag -ne 42 -or $roundtrip.audio.mode -ne 'off' -or $roundtrip.network.mode -ne 'offline') { throw 'Settings lost during save' }
$cfg.Display.MonitorIndex=0
$cfg.Display.TargetDisplay=''
if ([AmeLauncher.TopologyProbe]::GameArguments($cfg.Display,$topo) -ne '-screen-fullscreen 0') {throw 'Unmanaged window placement changed'}
"Songs=$($library.Songs.Count) Custom=$($custom.Count) Levels=$(@($custom.levels).Count) Issues=$($library.Issues.Count) Display=OK Config=OK"
