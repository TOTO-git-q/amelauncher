$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$dist = Join-Path (Split-Path -Parent $root) 'dist\runtime'
$build = Join-Path $root 'build'
New-Item -ItemType Directory -Force -Path $build | Out-Null
New-Item -ItemType Directory -Force -Path $dist | Out-Null

$llvm = @($env:LLVM_BIN, 'C:\Program Files\LLVM\bin', 'C:\LLVM\bin') |
    Where-Object { $_ -and (Test-Path (Join-Path $_ 'clang++.exe')) } |
    Select-Object -First 1
if (-not $llvm) { throw 'LLVM toolchain not found.' }

$clang   = Join-Path $llvm 'clang++.exe'
$dlltool = Join-Path $llvm 'llvm-dlltool.exe'
$lld     = Join-Path $llvm 'lld-link.exe'
$readobj = Join-Path $llvm 'llvm-readobj.exe'

@'
LIBRARY kernel32.dll
EXPORTS
    LoadLibraryW
    GetModuleHandleW
    GetProcAddress
    GetSystemDirectoryW
    GetModuleFileNameW
    GetEnvironmentVariableW
    WideCharToMultiByte
    MultiByteToWideChar
    GetFileAttributesW
    CreateDirectoryW
    MoveFileExW
    DeleteFileW
    FindFirstFileW
    FindNextFileW
    FindClose
    GetSystemTimeAsFileTime
    GetFileSizeEx
    VirtualProtect
    InitializeCriticalSection
    EnterCriticalSection
    LeaveCriticalSection
    DeleteCriticalSection
    CreateFileW
    WriteFile
    FlushFileBuffers
    CloseHandle
    WaitForSingleObjectEx
    WaitForMultipleObjects
    CreateThread
    CreateProcessW
    QueryPerformanceCounter
    QueryPerformanceFrequency
    GetProcessHeap
    HeapAlloc
    HeapFree
    GetPrivateProfileIntW
    GetPrivateProfileStringW
    GetCurrentProcessId
    GetCurrentThreadId
    GetCurrentProcess
    SetPriorityClass
    SwitchToThread
    CreateWaitableTimerExW
    SetWaitableTimer
    OpenProcess
    QueryFullProcessImageNameW
    Sleep
    GetCommandLineW
    ExitProcess
    DuplicateHandle
    GetLastError
    GetTickCount64
    CreateEventW
    SetEvent
    ResetEvent
    ReadFile
    GetOverlappedResult
    CancelIoEx
    CreateFileMappingW
    MapViewOfFile
    UnmapViewOfFile
    GetCommState
    SetCommState
    SetCommTimeouts
    PurgeComm
'@ | Set-Content -Encoding Ascii (Join-Path $build 'kernel32.def')

@'
LIBRARY user32.dll
EXPORTS
    GetWindowRect
    GetClientRect
    GetWindowLongW
    SetWindowLongPtrW
    CallWindowProcW
    MonitorFromWindow
    GetMonitorInfoW
    EnumDisplaySettingsW
    ChangeDisplaySettingsExW
    EnumWindows
    IsWindowVisible
    IsIconic
    GetWindowThreadProcessId
    GetClassNameW
    SetWindowPos
    GetForegroundWindow
    RegisterClassExW
    CreateWindowExW
    ShowWindow
    UpdateWindow
    DestroyWindow
    GetMessageW
    TranslateMessage
    DispatchMessageW
    DefWindowProcW
    PostMessageW
    PostQuitMessage
    GetWindow
    SetTimer
    KillTimer
    GetAsyncKeyState
    wsprintfA
'@ | Set-Content -Encoding Ascii (Join-Path $build 'user32.def')

& $dlltool -m i386:x86-64 -d (Join-Path $build 'kernel32.def') -l (Join-Path $build 'kernel32.lib')
if ($LASTEXITCODE -ne 0) { throw "kernel32 import library failed ($LASTEXITCODE)" }
& $dlltool -m i386:x86-64 -d (Join-Path $build 'user32.def')   -l (Join-Path $build 'user32.lib')
if ($LASTEXITCODE -ne 0) { throw "user32 import library failed ($LASTEXITCODE)" }

# 1. Compile zero-CRT ame_kernel.dll (EXOSKELETON-0 v6.0 + Direct Mono Hypervisor)
# Note: Real __chkstk stack probe is implemented in ame_kernel.cpp (NEVER disable stack probing!)
& $clang --target=x86_64-pc-windows-msvc -O2 -msse2 -Wall -Wextra -masm=intel `
    -fno-exceptions -fno-rtti -ffreestanding -fno-stack-protector -fno-builtin `
    -c (Join-Path $root 'ame_kernel.cpp') -o (Join-Path $build 'ame_kernel.obj')
if ($LASTEXITCODE -ne 0) { throw "clang++ ame_kernel.cpp failed ($LASTEXITCODE)" }

# Content-derived PE timestamps keep a rebuild from looking like a new release.
& $lld /Brepro /DLL /ENTRY:DllMain /SUBSYSTEM:WINDOWS /MACHINE:X64 `
    /NODEFAULTLIB /INCREMENTAL:NO /OPT:REF /OPT:ICF `
    "/DEF:$(Join-Path $root 'ame_kernel.def')" `
    "/OUT:$(Join-Path $build 'ame_kernel.dll')" `
    (Join-Path $build 'ame_kernel.obj') `
    (Join-Path $build 'kernel32.lib') `
    (Join-Path $build 'user32.lib')
if ($LASTEXITCODE -ne 0) { throw "lld-link ame_kernel.dll failed ($LASTEXITCODE)" }

# 2. Compile zero-CRT ame_watchdog.exe (3.5 KB display restore guardian)
& $clang --target=x86_64-pc-windows-msvc -O2 -Wall -Wextra `
    -fno-exceptions -fno-rtti -ffreestanding -fno-stack-protector -mno-stack-arg-probe -fno-builtin `
    -c (Join-Path $root 'ame_watchdog.cpp') -o (Join-Path $build 'ame_watchdog.obj')
if ($LASTEXITCODE -ne 0) { throw "clang++ ame_watchdog.cpp failed ($LASTEXITCODE)" }

& $lld /Brepro /ENTRY:mainCRTStartup /SUBSYSTEM:WINDOWS /MACHINE:X64 `
    /NODEFAULTLIB /INCREMENTAL:NO /OPT:REF /OPT:ICF `
    "/OUT:$(Join-Path $build 'ame_watchdog.exe')" `
    (Join-Path $build 'ame_watchdog.obj') `
    (Join-Path $build 'kernel32.lib') `
    (Join-Path $build 'user32.lib')
if ($LASTEXITCODE -ne 0) { throw "lld-link ame_watchdog.exe failed ($LASTEXITCODE)" }

Copy-Item (Join-Path $build 'ame_kernel.dll')   (Join-Path $dist 'ame_kernel.dll')   -Force
Copy-Item (Join-Path $build 'ame_watchdog.exe') (Join-Path $dist 'ame_watchdog.exe') -Force

$kHash = (Get-FileHash (Join-Path $dist 'ame_kernel.dll') -Algorithm SHA256).Hash
$wHash = (Get-FileHash (Join-Path $dist 'ame_watchdog.exe') -Algorithm SHA256).Hash
Write-Output "BUILT ame_kernel.dll ($((Get-Item (Join-Path $dist 'ame_kernel.dll')).Length) B) SHA256=$kHash"
Write-Output "BUILT ame_watchdog.exe ($((Get-Item (Join-Path $dist 'ame_watchdog.exe')).Length) B) SHA256=$wHash"
& $readobj --coff-exports (Join-Path $dist 'ame_kernel.dll') | Select-String 'Name:'
