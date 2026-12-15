$ErrorActionPreference='Stop'
$llvm = @($env:LLVM_BIN, 'C:\Program Files\LLVM\bin', 'C:\LLVM\bin') |
    Where-Object { $_ -and (Test-Path (Join-Path $_ 'clang++.exe')) } | Select-Object -First 1
if (!$llvm) { throw 'LLVM toolchain not found' }
$work=Join-Path ([IO.Path]::GetTempPath()) ("ame-edges-"+[Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    & "$llvm\clang++.exe" --target=x86_64-pc-windows-msvc -O2 -Wall -Wextra -Werror -ffreestanding -fno-exceptions -fno-rtti -c "$PSScriptRoot\PulseEdges.cpp" -o "$work\edges.obj"
    if ($LASTEXITCODE -ne 0) { throw "compile failed $LASTEXITCODE" }
    & "$llvm\lld-link.exe" /entry:checkEdges /subsystem:console /nodefaultlib /machine:x64 "/out:$work\edges.exe" "$work\edges.obj"
    if ($LASTEXITCODE -ne 0) { throw "link failed $LASTEXITCODE" }
    & "$work\edges.exe"
    if ($LASTEXITCODE -ne 0) { throw "Pulse edge invariant failed $LASTEXITCODE" }
    'PASS 34 zones + 8 buttons, independent channels, short taps, slides, press/release/press 111 -> 101, 1679616 report/sampling combinations'
} finally {
    foreach ($name in 'edges.exe','edges.obj') {
        $path = Join-Path $work $name
        if (Test-Path -LiteralPath $path) { [IO.File]::Delete($path) }
    }
    [IO.Directory]::Delete($work, $false)
}
