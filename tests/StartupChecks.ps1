# Windows PowerShell. Pure checks on release code. Never starts the game,
# opens a controller or writes an account, library or display preference.
param([switch]$Loopback,[string]$Root=(Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
$dist=Join-Path $Root 'dist'
$asm=[Reflection.Assembly]::LoadFrom((Join-Path $dist 'AmeLauncher.exe'))
$rt=[Reflection.Assembly]::LoadFrom((Join-Path $dist 'runtime\AmeRuntime.dll'))
$flags=[Reflection.BindingFlags]'Static,NonPublic,Public'
$direct=$asm.GetType('AmeLauncher.DirectPlay',$true)
$request=$direct.GetMethod('Requested',$flags)
$owns=$direct.GetMethod('Owns',$flags)
$modem=$rt.GetType('AmeRuntime.Patches.PanelPorts',$true).GetMethod('IsModem',$flags)
$script:count=0
# The last two requests stay in flight when the source queue has drained.
# Complete out of order and reject one request. Each must resolve once.
$window=$rt.GetType('AmeRuntime.Patches.BundleWindow`1',$true).MakeGenericType([object])
$pump=$window.GetMethod('Pump',[Reflection.BindingFlags]'NonPublic,Instance')
$script:completedRequests=@{}
$script:finished=New-Object 'Collections.Generic.List[string]'
$start=[Func[string,object]]{param($name) if($name -ne 'bad'){return $name}}
$ready=[Func[object,bool]]{param($value) return [bool]$script:completedRequests[$value]}
$finish=[Action[string,object]]{param($name,$value) $script:finished.Add($name)}
function New-TestWindow([string[]]$names,[int]$depth) {
    $queue=New-Object 'Collections.Generic.Queue[string]'
    foreach($item in $names){$queue.Enqueue($item)}
    $argsList=New-Object object[] 5
    $argsList[0]=$queue.PSObject.BaseObject
    $argsList[1]=$depth.PSObject.BaseObject
    $argsList[2]=$start.PSObject.BaseObject
    $argsList[3]=$ready.PSObject.BaseObject
    $argsList[4]=$finish.PSObject.BaseObject
    return $window.GetConstructors([Reflection.BindingFlags]'NonPublic,Instance')[0].Invoke($argsList)
}
function Assert-Startup([bool]$ok,[string]$reason){
 if (!$ok){throw $reason}
 $script:count++
}
# Drive only the queue ownership logic. The Unity reference supplies the type
# of the prefab array. Do not advance a real file request or create a player.
$null=[Reflection.Assembly]::LoadFrom((Join-Path $Root 'refs\unity\UnityEngine.CoreModule.dll'))
$null=[Reflection.Assembly]::LoadFrom((Join-Path $Root 'refs\unity\Assembly-CSharp.dll'))
# Exercise the exact stock unload + pop + collect + return shape without
# calling Unity, Harmony.Patch or GC. Any unknown use of the return value
# must be rejected instead of skipping unrelated work.
$null=[Reflection.Assembly]::LoadFrom((Join-Path $dist 'runtime\0Harmony.dll'))
$cleanup=$rt.GetType('AmeRuntime.Patches.MemoryMaintenance',$true).GetMethod('ObserveUnload',$flags)
$stub=[Reflection.Emit.DynamicMethod]::new('AmeUnloadPolicy',[void],[Type[]]@())
$generator=$stub.GetILGenerator()
$instructions=New-Object 'Collections.Generic.List[HarmonyLib.CodeInstruction]'
$unload=[UnityEngine.Resources].GetMethod('UnloadUnusedAssets',[Type[]]@())
$collect=[GC].GetMethod('Collect',[Type[]]@())
$instructions.Add([HarmonyLib.CodeInstruction]::new([Reflection.Emit.OpCodes]::Call,$unload))
$instructions.Add([HarmonyLib.CodeInstruction]::new([Reflection.Emit.OpCodes]::Pop,$null))
$instructions.Add([HarmonyLib.CodeInstruction]::new([Reflection.Emit.OpCodes]::Call,$collect))
$instructions.Add([HarmonyLib.CodeInstruction]::new([Reflection.Emit.OpCodes]::Ret,$null))
$policyArgs=New-Object object[] 2
$policyArgs[0]=$instructions.PSObject.BaseObject
$policyArgs[1]=$generator.PSObject.BaseObject
$body=@($cleanup.Invoke($null,$policyArgs))
Assert-Startup ($body.Count -eq 7 -and $body[3].operand -eq $collect) 'Original GC call lost'
Assert-Startup ($body[1].operand.Name -eq 'Begin' -and $body[5].operand.Name -eq 'Collected' -and
    $body[2].opcode -eq [Reflection.Emit.OpCodes]::Brfalse -and $body[6].labels.Contains($body[2].operand)) 'Cleanup branch or result tracking'
$instructions[3].labels.Clear()
$instructions[1].opcode=[Reflection.Emit.OpCodes]::Dup
$rejected=$false
try { $null=@($cleanup.Invoke($null,$policyArgs)) }
catch { $rejected=$_.Exception.ToString().Contains('Unrecognized cleanup method') }
Assert-Startup $rejected 'Unexpected cleanup layout accepted'
$plans=$rt.GetType('AmeRuntime.Patches.ScreenAssets',$true)
$priv=[Reflection.BindingFlags]'NonPublic,Instance'
$enabled=$plans.GetProperty('Enabled',$flags)
$startPlan=$plans.GetMethod('Begin',$priv)
$endPlan=$plans.GetMethod('Stop',$priv)
$releasePlan=$plans.GetMethod('Release',$priv)
$queueField=$plans.GetField('_work',$priv)
$sourceField=$plans.GetField('_source',$priv)
$song=$plans.GetField('Song',$flags).GetValue($null)
$selection=$plans.GetField('Selection',$flags).GetValue($null)
$entry=$plans.GetField('Entry',$flags).GetValue($null)
$oldScreen=New-Object object
$newScreen=New-Object object
try {
 $startPlan.Invoke($song,@($oldScreen))
 Assert-Startup ($null -eq $queueField.GetValue($song)) 'Disabled plan started'
 $enabled.SetValue($null,$true)
 $startPlan.Invoke($entry,[object[]]@(,$null))
 $startPlan.Invoke($selection,[object[]]@(,$null))
 Assert-Startup ($null -ne $queueField.GetValue($selection)) 'Selection plan missing'
 # The Windows CLR cannot run an iterator containing Unity native calls.
 # Substitute ordinary enumerators and observe exactly one advance per frame.
 $steps=New-Object System.Collections.Queue
 $steps.Enqueue(1)
 $steps.Enqueue(2)
 $a=$steps.GetEnumerator()
 $b=$steps.GetEnumerator()
 $queueField.SetValue($entry,$a)
 $queueField.SetValue($selection,$b)
 $tick=$plans.GetMethod('Tick',$flags)
 # A denied frame must leave both cursors on the same element for resume.
 $tick.Invoke($null,@($false))
 $tick.Invoke($null,@($true))
 Assert-Startup ($a.Current -eq 1 -and $b.Current -eq 1) 'Expected one step for each queued screen'
 $tick.Invoke($null,@($false))
 Assert-Startup ($a.Current -eq 1 -and $b.Current -eq 1) 'Prefetch advanced under pressure'
 $releasePlan.Invoke($selection,@())
 Assert-Startup ($null -eq $queueField.GetValue($selection)) 'Selection queue retained on cancellation'
 $tick.Invoke($null,@($true))
 Assert-Startup ($a.Current -eq 2 -and $b.Current -eq 1) 'Cancelled selection advanced or stopped entry'
 $startPlan.Invoke($song,@($oldScreen))
 Assert-Startup ($null -ne $queueField.GetValue($song)) 'Song plan missing'
 $startPlan.Invoke($song,@($newScreen))
 $endPlan.Invoke($song,@($oldScreen))
 Assert-Startup ([object]::ReferenceEquals($sourceField.GetValue($song),$newScreen)) 'Old release cancelled the new plan'
 Assert-Startup ($null -ne $queueField.GetValue($song)) 'Old release dropped the pending iterator'
 $endPlan.Invoke($song,@($newScreen))
 Assert-Startup ($null -eq $sourceField.GetValue($song) -and $null -eq $queueField.GetValue($song)) 'Released page retained'
 Assert-Startup ($null -ne $queueField.GetValue($entry)) 'Song release affected entry'
 $tick.Invoke($null,@($true))
 Assert-Startup ($null -eq $queueField.GetValue($entry)) 'Completed iterator still scheduled'
 $releasePlan.Invoke($entry,@())
 $releasePlan.Invoke($entry,@())
 Assert-Startup ($null -eq $queueField.GetValue($entry)) 'Entry not released'
} finally {
 $releasePlan.Invoke($selection,@())
 $releasePlan.Invoke($entry,@())
 $releasePlan.Invoke($song,@())
 $enabled.SetValue($null,$false)
}
$choose=$rt.GetType('AmeRuntime.Patches.PackPaths',$true).GetMethod('Choose',$flags)
$slotPath='C:\test\dist\slot\Sinmai_Data\StreamingAssets\A000'
$base='D:\game\Package'
$sourcePath="$base\Sinmai_Data\StreamingAssets\A000"
Assert-Startup ($choose.Invoke($null,@($slotPath,$sourcePath,$base)) -ceq 'D:/game/Package/Sinmai_Data/StreamingAssets/A000') 'Base content link'
Assert-Startup ($choose.Invoke($null,@('C:\test\dist\slot\option\N100',"$base\option\N100",$base)) -ceq 'D:/game/Package/option/N100') 'Option content link'
foreach ($test in @(
 @($slotPath,$null), @($slotPath,"$base\option\A000"),
 @('C:\test\dist\slot\option\A949','C:\test\dist\charts\Sinmai_Data\StreamingAssets\A950'),
 @('C:\test\dist\slot\saves\A000',$sourcePath), @($slotPath,'D:\other\Sinmai_Data\StreamingAssets\A000')
)) {
    Assert-Startup ($choose.Invoke($null,@($test[0],$test[1],$base)) -ceq $test[0]) 'Different source or alias changed'
}
$none=New-TestWindow @() 0
Assert-Startup ($pump.Invoke($none,@())) 'Empty queue'
$batch=New-TestWindow @('a','b','bad','c') 2
Assert-Startup (!$pump.Invoke($batch,@())) 'Only queued'
$script:completedRequests['b']=$true
Assert-Startup (!$pump.Invoke($batch,@())) 'Out-of-order completion'
Assert-Startup (!$pump.Invoke($batch,@())) 'Missing request and source drained'
Assert-Startup (($script:finished -join ',') -eq 'b,bad') 'Damaged entry must count once'
$script:completedRequests['c']=$true
Assert-Startup (!$pump.Invoke($batch,@())) 'A late cover still outstanding'
$script:completedRequests['a']=$true
Assert-Startup ($pump.Invoke($batch,@())) 'Last cover resolved'
Assert-Startup ($pump.Invoke($batch,@())) 'Repeated completion'
Assert-Startup (($script:finished -join ',') -eq 'b,bad,c,a') 'Repeated or missing completion'
function Test-DirectRequest([string[]]$argv,[Windows.Forms.Keys]$keys) {
 $parameters=New-Object object[] 2
 $parameters[0]=$argv
 $parameters[1]=$keys
 $request.Invoke($null,$parameters)
}
Assert-Startup (!(Test-DirectRequest @() None)) 'Desktop launch opens Windose 20 frontend by default'
Assert-Startup (Test-DirectRequest @('--play') None) 'Explicit direct play launch'
Assert-Startup (Test-DirectRequest @('--play') Shift) 'Explicit launch must be independent of a held Shift key'
Assert-Startup (!(Test-DirectRequest @() Shift)) 'Shift also opens frontend'
Assert-Startup (!(Test-DirectRequest @('--manage') None)) 'Manager flag'
Assert-Startup (!(Test-DirectRequest @('--play','--manage') None)) 'Unrecognized flags must not start'
Assert-Startup (!(Test-DirectRequest @('--mcp') None)) 'MCP must not start a game'
Assert-Startup (!(Test-DirectRequest @('unknown.file') None)) 'File association silently launched game'
$slot=[IO.Path]::Combine([AmeLauncher.LauncherPaths]::DistRoot,'slot','Sinmai.exe')
Assert-Startup ($owns.Invoke($null,@($slot))) 'Local slot'
Assert-Startup ($owns.Invoke($null,@($slot.ToUpperInvariant()))) 'Windows path case'
Assert-Startup (!$owns.Invoke($null,@($slot.Replace('\slot\','\other\')))) 'A different installation took focus'
Assert-Startup (!$owns.Invoke($null,@($slot+'.bak'))) 'Unexpected filename took focus'
Assert-Startup ($modem.Invoke($null,@('\Device\BthModem0','COM3',''))) 'Unconfigured Bluetooth virtual serial'
Assert-Startup ($modem.Invoke($null,@('\device\bthmodem12','COM5','COM10'))) 'Other Bluetooth virtual serial'
Assert-Startup (!$modem.Invoke($null,@('\Device\BthModem0','COM3',' com3 '))) 'Explicit serial preference'
foreach ($path in @('\Device\Serial0','\Device\USBSER000','\Device\BthModem','\Device\BthModem2X','\Device\NotBthModem0','')){
 Assert-Startup (!$modem.Invoke($null,@($path,'COM3',''))) "Should keep $path"
}
$cfg=[AmeLauncher.ConfigStore]::FromJson('{"network":{"mode":"online"},"gameplay":{"freeplay":false,"infiniteFreedomTime":false,"freedomTimeSeconds":390,"scoreAutoSave":true},"display":{"monitorIndex":1},"futureKey":"untouched"}')
$topology=New-Object AmeLauncher.TopologySnapshotDto
$topology.Monitors.Add([AmeLauncher.MonitorInfoDto]@{Index=1;DeviceName='screen';Primary=$true;Width=1920;Height=1080;Hz=60})
$null=[AmeLauncher.TopologyProbe]::GameArguments($cfg.Display,$topology)
$check=[AmeLauncher.ConfigStore]::ToJson($cfg)|ConvertFrom-Json
Assert-Startup ($check.network.mode -eq 'online' -and $check.gameplay.scoreAutoSave -and !$check.gameplay.freeplay) 'Network / score mode changed'
Assert-Startup (!$check.gameplay.infiniteFreedomTime -and $check.gameplay.freedomTimeSeconds -eq 390 -and $check.futureKey -eq 'untouched') 'Play preferences changed'
if ($Loopback) {
    # A local listener proves that offline preflight never connects. The positive
    # control also uses loopback and contacts no configured service.
    $services=$asm.GetType('AmeLauncher.ConciergeService',$true).GetMethod('ProbeServicesAsync',$flags)
    $listener=New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback,0)
    try {
        $listener.Start()
        $local='127.0.0.1:'+$listener.LocalEndpoint.Port
        $net=New-Object AmeLauncher.AmeNetwork
        $net.Server=$net.AimeDb=$local
        $net.Mode='OFFLINE'
        $state=New-Object AmeLauncher.ConciergePreflightDto
        $task=$services.Invoke($null,@($net.PSObject.BaseObject,$state.PSObject.BaseObject))
        Assert-Startup ($task.Result -and !$listener.Pending() -and $state.ServerRttMs -eq -1 -and $state.AimeRttMs -eq -1) 'Offline made a connection'
        $net.Mode='online'
        $task=$services.Invoke($null,@($net.PSObject.BaseObject,$state.PSObject.BaseObject))
        Assert-Startup (!$task.Result -and $listener.Pending() -and $state.ServerRttMs -ge 0 -and $state.AimeRttMs -ge 0) 'Online preflight did not reach both local endpoints'
    } finally { $listener.Stop() }
}
"PASS $script:count page ownership, direct, manager, already running, Bluetooth / serial, network and mode checks"
