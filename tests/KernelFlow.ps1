# Offline by default. -SilentEndpoint additionally verifies a real shared
# stream with only zero-valued samples. No game or sign-in is required.
param([switch]$SilentEndpoint,[string]$CheckDisplay='',[string]$Dist=(Join-Path (Split-Path -Parent $PSScriptRoot) 'dist'))
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$llvm=@($env:LLVM_BIN,'C:\Program Files\LLVM\bin','C:\LLVM\bin') |
    Where-Object { $_ -and (Test-Path (Join-Path $_ 'clang++.exe')) } | Select-Object -First 1
if (!$llvm) { throw 'LLVM toolchain not found' }
$work=Join-Path ([IO.Path]::GetTempPath()) ('ame-kernel-'+[Guid]::NewGuid().ToString('N'))
$endpoint=$env:AME_CHECK_SILENT_ENDPOINT
$plan=$env:AME_SESSION_SOUND
$display=$env:AME_CHECK_DISPLAY
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $rt=[Reflection.Assembly]::LoadFrom((Join-Path $Dist 'runtime\AmeRuntime.dll'))
    foreach($row in @(@('ExoStateV6',64),@('PlaybackTimeline',160),@('PlaybackSnapshot',256))) {
        $type=$rt.GetType('AmeRuntime.'+$row[0],$true)
        if ([Runtime.InteropServices.Marshal]::SizeOf([type]$type) -ne $row[1]) {throw ('ABI '+$row[0])}
    }
    $source=[IO.File]::ReadAllText((Join-Path $root 'native\build_native.ps1'))
    foreach($lib in 'kernel32','user32') {
        $def=[regex]::Match($source,"(?ms)^LIBRARY $lib\.dll\r?\nEXPORTS\r?\n.*?(?=^'@)").Value
        if(!$def){ throw "missing import definitions for $lib" }
        [IO.File]::WriteAllText("$work\$lib.def",$def,[Text.Encoding]::ASCII)
        & "$llvm\llvm-dlltool.exe" -m i386:x86-64 -d "$work\$lib.def" -l "$work\$lib.lib"
        if ($LASTEXITCODE) { throw "import failed $lib" }
    }
    & "$llvm\clang++.exe" --target=x86_64-pc-windows-msvc -O2 -msse2 -Wall -Wextra -masm=intel -fno-exceptions -fno-rtti -ffreestanding -fno-stack-protector -fno-builtin -c "$PSScriptRoot\KernelFlow.cpp" -o "$work\flow.obj"
    if ($LASTEXITCODE) { throw "compile failed $LASTEXITCODE" }
    & "$llvm\lld-link.exe" /entry:checkFlow /subsystem:console /nodefaultlib /machine:x64 /opt:ref "/out:$work\flow.exe" "$work\flow.obj" "$work\kernel32.lib" "$work\user32.lib"
    if ($LASTEXITCODE) { throw "link failed $LASTEXITCODE" }
    $env:AME_CHECK_SILENT_ENDPOINT=if($SilentEndpoint){'1'}else{'0'}
    $env:AME_SESSION_SOUND='pcm16'
    $env:AME_CHECK_DISPLAY=$CheckDisplay
    & "$work\flow.exe"
    if ($LASTEXITCODE) { throw "KernelFlow.cpp assertion failed at line $LASTEXITCODE" }
    'PASS 64/96/256 ABI, screen restoration ownership, clock discontinuities, audio ring, two clients, 16 disconnects under blocked scanner, separate button/touch reads, stop timeout and restart, two controllers for two players'
    if($CheckDisplay){'PASS selected monitor identity stable'}
    if($SilentEndpoint){'PASS silent shared output after simulated invalidation of a private stream'}
} finally {
    $env:AME_CHECK_SILENT_ENDPOINT=$endpoint
    $env:AME_SESSION_SOUND=$plan
    $env:AME_CHECK_DISPLAY=$display
    foreach($name in 'kernel32.def','kernel32.lib','user32.def','user32.lib','flow.obj','flow.exe') {
        [IO.File]::Delete((Join-Path $work $name))
    }
    [IO.Directory]::Delete($work,$false)
}
