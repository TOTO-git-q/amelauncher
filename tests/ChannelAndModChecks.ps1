param([Parameter(Mandatory=$true)][string]$Dist,[Parameter(Mandatory=$true)][string]$Temp)
$ErrorActionPreference='Stop'
# Only copy manifests/binaries. No live configuration, cards or save files.
$root=Join-Path $Temp ('ame-settings-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path "$root\runtime","$root\mods" -Force|Out-Null
Copy-Item -LiteralPath "$Dist\AmeLauncher.exe" -Destination $root
foreach($mod in Get-ChildItem "$Dist\mods" -Directory|Where-Object Name -in 'ame-hud','maimai-pet','ngo-style'){
  $dir=Join-Path "$root\mods" $mod.Name
  New-Item -ItemType Directory -Path $dir|Out-Null
  foreach($entry in Get-ChildItem $mod.FullName -File){Copy-Item -LiteralPath $entry.FullName -Destination $dir}
}
$asm=[Reflection.Assembly]::LoadFrom("$root\AmeLauncher.exe")
$flags=[Reflection.BindingFlags]'NonPublic,Static'
$profile=$asm.GetType('AmeLauncher.ChannelProfiles')
$select=$profile.GetMethod('Select',$flags)
$setMod=$asm.GetType('AmeLauncher.ModVault').GetMethod('SetEnabled',$flags)
$script:count=0
function Assert-AmeSetting([bool]$ok,[string]$note){if(!$ok){throw $note}; $script:count++}
$fixture='{"network":{"mode":"online","server":"cloud.example","aimeDb":"a.example","keychip":"primary","profiles":[{"id":"local","mode":"online","server":"127.0.0.1","aimeDb":"127.0.0.1","keychip":"test"},{"id":"other","mode":"online","server":"other.example"},{"id":"guest","mode":"offline"}]},"mods":{},"keep":{"v":17}}'
$cfg=[AmeLauncher.ConfigStore]::FromJson($fixture)
Assert-AmeSetting ([AmeLauncher.LauncherPaths]::ConfigPath -eq "$root\ame.json") 'unsafe test path'
foreach($id in @('local','other','online','local','guest','online','local','offline','online')){
 $select.Invoke($null,@($cfg.Network,$id))
 $cfg=[AmeLauncher.ConfigStore]::FromJson([AmeLauncher.ConfigStore]::ToJson($cfg))
 $n=$cfg.Network
 Assert-AmeSetting ($n.ActiveProfile -eq $id) 'channel id'
 if($id -eq 'local'){Assert-AmeSetting ($n.Server -eq '127.0.0.1' -and $n.AimeDb -eq '127.0.0.1' -and $n.Keychip -eq 'test') 'local'}
 elseif($id -eq 'other'){Assert-AmeSetting ($n.Server -eq 'other.example' -and $n.AimeDb -eq 'other.example' -and $n.Keychip -eq 'primary') 'other'}
 else{Assert-AmeSetting ($n.Server -eq 'cloud.example' -and $n.AimeDb -eq 'a.example' -and $n.Keychip -eq 'primary') 'default'}
 Assert-AmeSetting (($n.Mode -eq 'offline') -eq ($id -in 'offline','guest')) 'offline mode'
}
[AmeLauncher.ConfigStore]::Save("$root\ame.json",$cfg)
foreach($id in @('maimai-pet','ngo-style','ame-hud')){
 foreach($on in @($false,$false,$true,$true)){
   $args2=[object[]]@($cfg,$id,$on,$false,'')
   $ok=$setMod.Invoke($null,$args2)
   Write-Output "$id $on $ok $($args2[4])"
   Assert-AmeSetting $ok 'mod toggle failed'
   $cfg=[AmeLauncher.ConfigStore]::LoadChecked("$root\ame.json")
   Assert-AmeSetting ($cfg.Mods[$id]['enable'] -eq [string][int]$on) 'persisted mod state'
 }
}
$args2=[object[]]@($cfg,'ngo-style',$false,$true,'')
Assert-AmeSetting (!$setMod.Invoke($null,$args2)) 'blocked while playing'
Assert-AmeSetting ((Get-Content "$root\ame.json" -Raw -Encoding UTF8|ConvertFrom-Json).keep.v -eq 17) 'unknown config preserved'
Write-Output "PASS settings $script:count"
