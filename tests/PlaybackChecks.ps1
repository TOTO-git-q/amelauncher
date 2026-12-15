# Windows PowerShell / .NET Framework. No audio stream or game is opened.
# No user config, registry, display, power or input state is changed.
param([string]$Dist=(Join-Path (Split-Path -Parent $PSScriptRoot) 'dist'))
$ErrorActionPreference='Stop'
$asm=[Reflection.Assembly]::LoadFrom((Join-Path $Dist 'AmeLauncher.exe'))
$static=[Reflection.BindingFlags]'Static,NonPublic,Public'
$instance=[Reflection.BindingFlags]'Instance,Public,NonPublic'
$script:passed=0
function Assert-Playback([bool]$condition,[string]$reason) {
    if (!$condition) {throw $reason}
    $script:passed++
}
$type=$asm.GetType('AmeLauncher.AudioEndpoint+AudioOutputInfo',$true)
$device=[Activator]::CreateInstance($type,$true)
Assert-Playback ($device.OutputFormat($true) -eq 'shared') 'No compatible format should use the shared mixer'
$device.Stereo24=$true
Assert-Playback ($device.OutputFormat($true) -eq 'ext24') '24-bit fallback failed'
$device.Stereo16=$true
Assert-Playback ($device.OutputFormat($true) -eq 'ext16') '16-bit stereo fallback failed'
$device.Plain16=$true
Assert-Playback ($device.OutputFormat($true) -eq 'pcm16') 'Polling stereo should prefer PCM16'
$device.EightChannel=$true
$device.channels=2
Assert-Playback ($device.OutputFormat($true) -eq 'pcm16') 'Do not select surround for a stereo endpoint'
$device.channels=8
Assert-Playback ($device.OutputFormat($true) -eq 'native8') 'Native endpoint lost its channel layout'
Assert-Playback ($device.OutputFormat($false) -eq 'shared') 'Shared preference ignored'
$device.bluetooth=$true
Assert-Playback ($device.OutputFormat($true) -eq 'shared') 'Do not request exclusive Bluetooth output'
$device.bluetooth=$false
$topology=New-Object AmeLauncher.TopologySnapshotDto
$topology.GetType().GetProperty('Output',$instance).SetValue($topology,$device,$null)
$cfg=[AmeLauncher.ConfigStore]::FromJson('{"display":{"monitorIndex":2,"targetDisplay":"portrait","pacer":"singularity","rtBoost":false,"singularity":true,"exoskeletonV6":true,"singlePlayer":true},"audio":{"mode":"off","bufferMs":4,"extra":17}}')
$format=$cfg.Audio.GetType().GetMethod('SessionFormat',$instance)
Assert-Playback ($format.Invoke($cfg.Audio,@($topology.psobject.BaseObject)) -eq 'off') 'Disabled output management changed'
$cfg.Audio.Mode='exclusive'
Assert-Playback ($format.Invoke($cfg.Audio,@($topology.psobject.BaseObject)) -eq 'native8') 'Device not carried into session'
Assert-Playback ($format.Invoke($cfg.Audio,@([AmeLauncher.TopologySnapshotDto]::new())) -eq 'shared') 'Missing default device not handled'
$original=[AmeLauncher.ConfigStore]::ToJson($cfg)
$session=[AmeLauncher.ConfigStore]::FromJson($original)
$topology.Monitors.Add([AmeLauncher.MonitorInfoDto]@{Index=1;DeviceName='laptop';Width=2880;Height=1800;Hz=60;Primary=$true})
$command=[AmeLauncher.TopologyProbe]::GameArguments($session.Display,$topology)
Assert-Playback ($command -match '-monitor 1 ' -and !$session.Display.Singularity -and !$session.Display.RotateFlip180) 'Disconnected portrait display should not rotate the laptop'
Assert-Playback ($session.Display.TargetDisplay -eq 'laptop' -and $cfg.Display.TargetDisplay -eq 'portrait' -and $original -eq [AmeLauncher.ConfigStore]::ToJson($cfg)) 'Session modified preferences'
$displayJson=$asm.GetType('AmeLauncher.TopologyProbe').GetMethod('SessionDisplay',$static)
$geometry=$displayJson.Invoke($null,@($session.Display))|ConvertFrom-Json
Assert-Playback ($geometry.selfHealW -eq 2880 -and $geometry.selfHealHz -eq 60 -and !$geometry.singularity -and $geometry.rtBoost -eq $false) 'Bad display session override'
Assert-Playback ($geometry.pacer -eq 'waitable') 'Missing vertical display should use ordinary synchronized presentation'
$topology.Monitors.Add([AmeLauncher.MonitorInfoDto]@{Index=2;DeviceName='portrait';Width=2160;Height=3840;Hz=60;IsPortrait=$true;Orientation=3})
$session=[AmeLauncher.ConfigStore]::FromJson($original)
$command=[AmeLauncher.TopologyProbe]::GameArguments($session.Display,$topology)
Assert-Playback ($session.Display.Singularity -and $session.Display.RotateFlip180 -and $session.Display.SelfHealOrient -eq 3 -and $command -match '-monitor 2 ') 'Reconnect must keep right portrait orientation'
$geometry=$displayJson.Invoke($null,@($session.Display))|ConvertFrom-Json
Assert-Playback ($geometry.singularity -and $geometry.rotateFlip180 -and $geometry.width -eq 2160 -and $geometry.height -eq 3840) 'Session lost logical portrait dimensions'
Assert-Playback ($geometry.pacer -eq 'singularity') 'Explicit portal request lost'
foreach($spec in @(
    @{pacer=$null; hz=59; exo=$true; expected='singularity'},
    @{pacer=$null; hz=60; exo=$true; expected='singularity'},
    @{pacer='vblank'; hz=60; exo=$true; expected='vblank'},
    @{pacer=$null; hz=120; exo=$true; expected='waitable'},
    @{pacer=$null; hz=60; exo=$false; expected='native'},
    @{pacer='native'; hz=60; exo=$true; expected='native'},
    @{pacer='waitable'; hz=60; exo=$true; expected='waitable'},
    @{pacer='scanline'; hz=60; exo=$true; expected='scanline'},
    @{pacer='stale'; hz=60; exo=$true; expected='waitable'}
)) {
    $trial=[AmeLauncher.ConfigStore]::FromJson($original)
    $trial.Display.Pacer=$spec.pacer
    $trial.Display.ExoskeletonV6=$spec.exo
    $topology.Monitors[1].Hz=$spec.hz
    $null=[AmeLauncher.TopologyProbe]::GameArguments($trial.Display,$topology)
    Assert-Playback (($trial.Display.Singularity -eq ($spec.expected -eq 'singularity')) -and $trial.Display.Pacer -eq $spec.expected) "Pacing error at $($spec.hz) Hz for $($spec.pacer)"
}
$topology.Monitors[1].Hz=60
Assert-Playback ($cfg.Display.Singularity -and $original -eq [AmeLauncher.ConfigStore]::ToJson($cfg)) 'Saved display preferences were modified'
$topology.Monitors[1].Orientation=1
$null=[AmeLauncher.TopologyProbe]::GameArguments($session.Display,$topology)
Assert-Playback ($session.Display.Singularity -and !$session.Display.RotateFlip180 -and $session.Display.SelfHealOrient -eq 1) 'Left portrait direction incorrect'
$unmanaged=[AmeLauncher.ConfigStore]::FromJson($original)
$null=[AmeLauncher.TopologyProbe]::GameArguments($unmanaged.Display,(New-Object AmeLauncher.TopologySnapshotDto))
$geometry=$displayJson.Invoke($null,@($unmanaged.Display)) |ConvertFrom-Json
Assert-Playback (!$geometry.singularity -and !$geometry.targetDisplay -and !$geometry.monitorIndex -and !$geometry.selfHealW) 'Missing monitors should disable rotation and recovery'
$report=$asm.GetType('AmeLauncher.PlaybackReport',$true)
$build=$report.GetMethod('Build',$static)
function Read-SampleReport([string[]]$kernel,[string[]]$game,[bool]$restored,[uint32]$exitCode) {
    $argsList=New-Object object[] 5
    $argsList[0]=$session
    $argsList[1]=$kernel
    $argsList[2]=$game
    $argsList[3]=$restored
    $argsList[4]=$exitCode
    $result=$build.Invoke($null,$argsList)
    $lines=$report.GetProperty('Lines',$instance).GetValue($result,$null)
    return ($lines -join ' ')
}
$audio=@('AudioExo Ready mode=EXCL rate=48000 channels=2 frames=1024 latencyUs=4000','AudioExo Start mode=EXCL hr=0x00000000','private-card-value')
$game=@('[Timing] game present=601 over25=8 failed=0 portal=1','[Timing] active present=600 over25=1 reports=8895 gaps16=0 emptyPolls=0 writeFailures=0','[Flow] ResultProcess','[Timing] game present=301 over25=5 failed=0 portal=1','[Timing] active present=300 over25=2 reports=4451 gaps16=0 emptyPolls=1 writeFailures=0','[Flow] ResultProcess','session-token-do-not-expose')
$txt=Read-SampleReport $audio $game $true 0
Assert-Playback ($txt.Contains('已恢复') -and $txt.Contains('竖屏接管') -and $txt.Contains('独占音频') -and $txt.Contains('4 ms') -and $txt.Contains('1024 帧')) 'Actual audio stream and buffer capacity not distinguished'
Assert-Playback ($txt.Contains('完成 2 首') -and $txt.Contains('900 次') -and $txt.Contains('有 3 次') -and $txt.Contains('缓冲已空 1 次')) 'Incorrect active-song aggregation'
Assert-Playback ($txt -notmatch 'private-card-value|session-token-do-not-expose') 'Raw log content leaked'
$txt=Read-SampleReport $audio @('[Library] selection local=118 mounted=118 charts=131') $true 0
Assert-Playback ($txt.Contains('118 / 118 首') -and $txt.Contains('131 张谱面')) 'Missing in-game selection confirmation'
$txt=Read-SampleReport $audio @('[Library] selection local=117 mounted=118 charts=130') $true 0
Assert-Playback ($txt.Contains('117 / 118 首') -and $txt.Contains('未进入选曲列表')) 'Missing chart not reported'
$txt=Read-SampleReport @('AudioExo Ready mode=SHARED rate=48000 channels=2 frames=1056 latencyUs=0','AudioExo Start mode=SHARED hr=0x00000000') @('[Flow] GameProcess') $false 1
Assert-Playback ($txt.Contains('共享音频') -and !$txt.Contains('流延迟') -and $txt.Contains('记录不完整') -and $txt.Contains('意外退出') -and $txt.Contains('未能确认屏幕恢复')) 'Bad interrupted-session status'
$txt=Read-SampleReport @('AudioExo Start mode=EXCL hr=0x88890008') @() $true 0
Assert-Playback ($txt.Contains('声音输出失败') -and !$txt.Contains('独占音频')) 'Failed audio start reported as success'
$session.Display.Singularity=$false
$txt=Read-SampleReport @() @('[Timing] game present=100 over25=4 failed=2 portal=0','[Timing] active present=98 over25=2 reports=996 gaps16=1 emptyPolls=0 writeFailures=3') $true 0
Assert-Playback ($txt.Contains('画面提交失败 2 次') -and $txt.Contains('16 ms 共 1 次') -and $txt.Contains('音频写入失败 3 次')) 'Lost timing or device failures'
Assert-Playback ($txt.Contains('原生竖屏') -and $txt.Contains('方向正常') -and !$txt.Contains('接管')) 'Incorrect native portrait summary'
$session.Display.Singularity=$true
$txt=Read-SampleReport $audio @('[Timing] game present=100 over25=3 portal=1 focusChecks=21 background=5') $true 0
Assert-Playback ($txt.Contains('5 次游戏在后台') -and $txt.Contains('回到游戏')) 'Background warning was not shown'
$txt=Read-SampleReport $audio @('[Timing] game present=100 over25=3 portal=1 focusChecks=21 background=0') $true 0
Assert-Playback (!$txt.Contains('回到游戏') -and $txt.Contains('浮窗')) 'Foreground stalls incorrectly attributed to background'
$txt=Read-SampleReport $audio @('[Timing] game present=100 over25=3 portal=1 focusChecks=21 background=1','[Timing] focus frontTicks=93 frontLate=3 backTicks=7 backLate=0 longestLate=2') $true 0
Assert-Playback (!$txt.Contains('回到游戏') -and $txt.Contains('前台约 3 次')) 'One prior focus change is not evidence that the stalls were in the background'
$handoff=@('[Timing] game present=301 over25=1 failed=0 portal=1','[Timing] entry present=1 over25=1','[Timing] active present=300 over25=0 reports=4999 gaps16=0 emptyPolls=0 writeFailures=0')
$txt=Read-SampleReport $audio ($handoff + '[Timing] pipeline hidRemoved=1 audioLost=1 audioRecovered=0 audioActive=0') $true 0
Assert-Playback ($txt.Contains('300 次画面提交中有 0 次') -and $txt.Contains('进歌交接另有 1 次')) 'Loading stalls must be preserved and distinguished from gameplay'
Assert-Playback ($txt.Contains('手台断开 1 次') -and !$txt.Contains('持续上报')) 'Unplugged controller shown as continuously connected'
Assert-Playback ($txt.Contains('设备尚未恢复') -and $txt.Contains('设备失效 1 次')) 'Unrecovered audio not surfaced'
$txt=Read-SampleReport $audio ($handoff + '[Timing] pipeline hidRemoved=0 audioLost=1 audioRecovered=1 audioActive=1') $true 0
Assert-Playback ($txt.Contains('原设备恢复共享播放 1 次') -and !$txt.Contains('设备尚未恢复') -and $txt.Contains('持续上报')) 'Recovered audio was reported as a permanent outage'
$txt=Read-SampleReport $audio ($handoff + '[Timing] pipeline hidRemoved=0 audioLost=0 audioRecovered=0 audioActive=1') $true 0
Assert-Playback (!$txt.Contains('设备失效') -and !$txt.Contains('手台断开')) 'Normal game should not show recovery notices'
$pending=@($audio[0],'AudioExo Start mode=RECOVERY hr=0x00000000')
$txt=Read-SampleReport $pending @() $true 0
Assert-Playback ($txt.Contains('已请求') -and !$txt.Contains('共享音频') -and !$txt.Contains('流延迟')) 'Recovery pending was reported as a working stream'
$lostAtEntry=$handoff + '[Timing] pipeline audioLost=0 audioRecovered=0 audioLostTotal=1 audioRecoveredTotal=0 audioActive=0'
$txt=Read-SampleReport $pending $lostAtEntry $true 0
Assert-Playback ($txt.Contains('设备尚未恢复') -and $txt.Contains('设备失效 1 次')) 'Startup loss not counted'
$reconnected=$lostAtEntry + $handoff + '[Timing] pipeline audioLost=0 audioRecovered=0 audioLostTotal=1 audioRecoveredTotal=1 audioActive=1'
$txt=Read-SampleReport $pending $reconnected $true 0
Assert-Playback ($txt.Contains('设备失效 1 次') -and $txt.Contains('原设备恢复共享播放 1 次') -and !$txt.Contains('尚未恢复')) 'Loss and recovery between songs must be counted once'
$txt=Read-SampleReport $audio @('[Artwork] song=12087 movie=2087 background=jacket size=400x400 surfaces=2','[Artwork] song=2025 movie=2025 background=video','[Artwork] song=5001 movie=5001 background=default (no jacket)','[Artwork] decoded ui_jacket_005001 400x400') $true 0
Assert-Playback ($txt.Contains('歌曲封面 1 首') -and $txt.Contains('视频 1 首') -and $txt.Contains('未找到封面 1 首') -and !$txt.Contains('12087')) 'Background summary should count one outcome per start'
$mask=$asm.GetType('AmeLauncher.GameSession',$true).GetMethod('PerformanceMask',$static)
$allowed=[Diagnostics.Process]::GetCurrentProcess().ProcessorAffinity.ToInt64()
$selected=$mask.Invoke($null,@($allowed))
Assert-Playback (($selected -band $allowed) -eq $selected) 'Selected cores exceed process affinity'
Assert-Playback ($mask.Invoke($null,@([long]3)) -eq 0) 'Affinity must not restrict machines with too few available cores'
"Playback checks=$script:passed mask=0x$($selected.ToString('X'))"
