param([string]$Root=(Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference='Stop'
$assembly=[Reflection.Assembly]::LoadFrom("$Root\dist\AmeLauncher.exe")
$flags=[Reflection.BindingFlags]'Public,NonPublic,Instance'
function New-ItemModel([string]$Type) {
    [Activator]::CreateInstance($assembly.GetType($Type,$true),$true)
}
function Read-ModelField([object]$Item,[string]$Name) {
    $Item.GetType().GetField($Name,$flags).GetValue($Item)
}
function Assert-Condition([bool]$Condition,[string]$Reason) {
    if (!$Condition) {throw "Bad device result: $Reason"}
}
$c=New-ItemModel AmeLauncher.AmeConfig
$c.Display.TargetDisplay='old'
$c.Display.MonitorIndex=2
$topology=New-ItemModel AmeLauncher.TopologySnapshotDto
$monitor=New-ItemModel AmeLauncher.MonitorInfoDto
$monitor.DeviceName='old';$monitor.Width=2160;$monitor.Height=3840;$monitor.Hz=60
$monitor.Index=2;$monitor.Orientation=3;$monitor.IsPortrait=$true
$topology.Monitors.Add($monitor)
$audio=New-ItemModel 'AmeLauncher.AudioEndpoint+AudioOutputInfo'
$audio.sampleRate=48000;$audio.channels=2
$key=$audio.GetType().GetField('Identity',$flags)
$key.SetValue($audio,('3'*64))
$topology.GetType().GetProperty('Output',$flags).SetValue($topology,$audio)
$book=New-ItemModel AmeLauncher.DeviceFile
$book.schema=1
$book.items=[Activator]::CreateInstance($book.GetType().GetProperty('items').PropertyType)
$panel=[Func[string,string]]{param($name) if ($name -eq 'main') { return ('1'*64)} return ('2'*64)}
$matcher=$assembly.GetType('AmeLauncher.DeviceProfiles').GetMethod('Match',[Reflection.BindingFlags]'Static,NonPublic')
function Get-Combination([string]$Controller='hid') {
    $matcher.Invoke($null,@($c,$topology,$book,$panel,$Controller,1))
}
$initial=Get-Combination
Assert-Condition ((Read-ModelField $initial Status) -eq 'new') 'new pair'
$saved=New-ItemModel AmeLauncher.DeviceProfile
$saved.selector=Read-ModelField $initial Selector
$saved.combination=Read-ModelField $initial Combination
$saved.panel=Read-ModelField $initial Panel
$saved.baseValues=Read-ModelField $initial Base
$saved.offsets=New-ItemModel Ame.Packages.Calibration
$saved.offsets.adjust=1.30;$saved.offsets.touch=2.5;$saved.offsets.judge=0.75
$book.items.Add($saved)
$monitor.DeviceName='renumbered';$monitor.Index=4
$now=Get-Combination
Assert-Condition ((Read-ModelField $now Status) -eq 'matched' -and (Read-ModelField $now Screen).Index -eq 4) 'reordered display'
Assert-Condition ((Read-ModelField $now Offsets).touch -eq 2.5) 'calibration'
$monitor.Hz=120
Assert-Condition ((Read-ModelField (Get-Combination) Status) -eq 'new') 'refresh change'
$monitor.Hz=60
Assert-Condition ((Read-ModelField (Get-Combination newhid) Status) -eq 'new') 'controller change'
$key.SetValue($audio,('4'*64))
Assert-Condition ((Read-ModelField (Get-Combination) Status) -eq 'new') 'endpoint change'
$key.SetValue($audio,('3'*64))
$c.Timing.TouchOffsetMs=1
Assert-Condition ((Read-ModelField (Get-Combination) Status) -eq 'settings-changed') 'user timing wins'
$c.Timing.TouchOffsetMs=0
$monitor.DeviceName='main'
Assert-Condition ((Read-ModelField (Get-Combination) DisableRotation)) 'missing panel'
$monitor.DeviceName='old'
$topology.Monitors.Add($monitor)
Assert-Condition ((Read-ModelField (Get-Combination) DisableRotation)) 'ambiguous panel'
$topology.Monitors.RemoveAt(1)
Assert-Condition ((Read-ModelField (Get-Combination) Status) -eq 'matched') 'reconnected'
$runtime=[Reflection.Assembly]::LoadFrom("$Root\dist\runtime\AmeRuntime.dll")
$env:AME_SESSION_CALIBRATION='{"adjust":0.5,"judge":0.7,"touch":12}'
try {
    [AmeRuntime.AmeRuntimeConfig]::Load($null)
    Assert-Condition ([AmeRuntime.AmeRuntimeConfig]::Current.Timing.TouchOffsetMs -eq 12) 'runtime session calibration'
    $env:AME_SESSION_CALIBRATION='{"adjust":0.5,"judge":0.7,"touch":100000}'
    [AmeRuntime.AmeRuntimeConfig]::Load($null)
    Assert-Condition ([AmeRuntime.AmeRuntimeConfig]::Current.Timing.TouchOffsetMs -eq 0) 'runtime range validation'
    $env:AME_SESSION_CALIBRATION='{"adjust":0.5,"touch":12}'
    [AmeRuntime.AmeRuntimeConfig]::Load($null)
    Assert-Condition ([AmeRuntime.AmeRuntimeConfig]::Current.Timing.TouchOffsetMs -eq 0) 'incomplete calibration'
} finally { [Environment]::SetEnvironmentVariable("AME_SESSION_CALIBRATION",$null) }
'PASS monitor pin, renumber, loss, clone, refresh rate, audio route, controller replacement, settings override, reconnect, session limits'
