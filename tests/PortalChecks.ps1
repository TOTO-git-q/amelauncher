# No actual screen, controller, game or user configuration is opened.
param([string]$Dist=(Join-Path (Split-Path -Parent $PSScriptRoot) 'dist'))
$ErrorActionPreference='Stop'
$asm=[Reflection.Assembly]::LoadFrom((Join-Path $Dist 'AmeLauncher.exe'))
$sessionDisplay=$asm.GetType('AmeLauncher.TopologyProbe').GetMethod('SessionDisplay',[Reflection.BindingFlags]'Static,NonPublic')
$script:count=0
function Assert-Portal([bool]$ok,[string]$what) {
    if (!$ok) { throw $what }
    $script:count++
}
function Test-PathChoice([int]$hz,[int]$orient,[string]$expected,[string]$extra='', [string]$name='external',[bool]$enabled=$true) {
    $json='{"display":{"exoskeletonV6":true,"singularity":'+$enabled.ToString().ToLowerInvariant()+',"monitorIndex":2,"targetDisplay":"'+$name+'"'+$extra+'}}'
    $prefs=[AmeLauncher.ConfigStore]::FromJson($json)
    $before=[AmeLauncher.ConfigStore]::ToJson($prefs)
    $session=[AmeLauncher.ConfigStore]::FromJson($before)
    $topo=New-Object AmeLauncher.TopologySnapshotDto
    $topo.Monitors.Add([AmeLauncher.MonitorInfoDto]@{Index=1;Primary=$true;DeviceName='internal';Width=2880;Height=1800;Hz=60})
    $topo.Monitors.Add([AmeLauncher.MonitorInfoDto]@{Index=2;DeviceName='external';Width=2160;Height=3840;Hz=$hz;IsPortrait=$true;Orientation=$orient})
    $cmd=[AmeLauncher.TopologyProbe]::GameArguments($session.Display,$topo)
    $result=$sessionDisplay.Invoke($null,@($session.Display))|ConvertFrom-Json
    $label="$name $hz $orient $expected $extra"
    Assert-Portal ($cmd -match '-monitor 2 -popupwindow -screen-width 2160 -screen-height 3840') "Logical resolution changed $label"
    Assert-Portal ($result.pacer -eq $expected -and $result.singularity -eq ($expected -eq 'singularity')) "Path $label"
    Assert-Portal ([bool]$result.rotateFlip180 -eq ($expected -eq 'singularity' -and $orient -eq 3)) "Orientation $label"
    Assert-Portal ([int]$result.selfHealOrient -eq $orient -and $result.selfHealHz -eq [Math]::Max(1,$hz)) "Recovery $label"
    Assert-Portal ($before -ceq [AmeLauncher.ConfigStore]::ToJson($prefs)) "Changed preference $label"
    if($expected -eq 'singularity') {
        $immediate=($hz -in 59,60)
        $early=$immediate -and $extra -notmatch 'singularityTearing|singularityQueueAhead'
        Assert-Portal ($result.singularityQueueAhead -eq $early) "Queue preference $label"
        if($extra -match '"singularityTearing":(true|false)') { $immediate=($Matches[1] -eq 'true') }
        Assert-Portal ($null -ne $result.singularityTearing -and $result.singularityTearing -eq $immediate) "Immediate preference $label"
    }
    if($extra -notmatch 'singularityTearing'){Assert-Portal ($before -notmatch 'singularityTearing') "Absent setting became explicit $label"}
}
foreach($rotation in 1,3) {
    foreach($hz in 59,60) {
        Test-PathChoice $hz $rotation 'singularity'
        Test-PathChoice $hz $rotation 'singularity' ',"singularityTearing":false'
        Test-PathChoice $hz $rotation 'singularity' ',"singularityTearing":true'
        Test-PathChoice $hz $rotation 'singularity' ',"singularityQueueAhead":false'
        Test-PathChoice $hz $rotation 'singularity' '' ''
        Test-PathChoice $hz $rotation 'waitable' '' 'disconnected'
        Test-PathChoice $hz $rotation 'waitable' ',"pacer":"singularity"' 'external' $false
        foreach($path in 'vblank','waitable','native','scanline') {
            Test-PathChoice $hz $rotation $path (',"pacer":"'+$path+'"')
        }
    }
    Test-PathChoice 120 $rotation 'waitable'
    Test-PathChoice 120 $rotation 'singularity' ',"pacer":"singularity"'
    Test-PathChoice 0 $rotation 'waitable'
}
Test-PathChoice 60 0 'waitable'
Test-PathChoice 60 2 'waitable'
Test-PathChoice 60 3 'waitable' ',"pacer":"unknown"'
"PASS Portal $script:count assertions, both portrait orientations, 59/60 and other rates, explicit overrides, disconnected display"
