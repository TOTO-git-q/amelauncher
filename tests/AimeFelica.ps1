# FeliCa card login through the kernel (AimeFelica.cpp) against a local AimeDB stand-in (aimedb_mock.py).
# Needs LLVM and Python with the cryptography package. No game, no server, no sign-in.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$llvm = @($env:LLVM_BIN, 'C:\Program Files\LLVM\bin', 'C:\LLVM\bin') |
    Where-Object { $_ -and (Test-Path (Join-Path $_ 'clang++.exe')) } | Select-Object -First 1
if (!$llvm) { throw 'LLVM toolchain not found' }
$work = Join-Path ([IO.Path]::GetTempPath()) ('ame-felica-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$mock = $null
try {
    $source = [IO.File]::ReadAllText((Join-Path $root 'native\build_native.ps1'))
    foreach ($lib in 'kernel32', 'user32') {
        $def = [regex]::Match($source, "(?ms)^LIBRARY $lib\.dll\r?\nEXPORTS\r?\n.*?(?=^'@)").Value
        if (!$def) { throw "missing import definitions for $lib" }
        [IO.File]::WriteAllText("$work\$lib.def", $def, [Text.Encoding]::ASCII)
        & "$llvm\llvm-dlltool.exe" -m i386:x86-64 -d "$work\$lib.def" -l "$work\$lib.lib"
        if ($LASTEXITCODE) { throw "import failed $lib" }
    }
    & "$llvm\clang++.exe" --target=x86_64-pc-windows-msvc -O2 -msse2 -Wall -Wextra -masm=intel -fno-exceptions -fno-rtti -ffreestanding -fno-stack-protector -fno-builtin -c "$PSScriptRoot\AimeFelica.cpp" -o "$work\felica.obj"
    if ($LASTEXITCODE) { throw "compile failed $LASTEXITCODE" }
    & "$llvm\lld-link.exe" /entry:checkFelica /subsystem:console /nodefaultlib /machine:x64 /opt:ref "/out:$work\felica.exe" "$work\felica.obj" "$work\kernel32.lib" "$work\user32.lib"
    if ($LASTEXITCODE) { throw "link failed $LASTEXITCODE" }

    $mock = Start-Process python -ArgumentList "`"$PSScriptRoot\aimedb_mock.py`"", "`"$work\port.txt`"", "`"$work\mock.log`"" -PassThru -WindowStyle Hidden
    for ($i = 0; $i -lt 50 -and !(Test-Path "$work\port.txt"); $i++) { Start-Sleep -Milliseconds 100 }
    if (!(Test-Path "$work\port.txt")) { throw 'AimeDB stand-in did not start' }
    $env:AME_CHECK_AIMEDB_PORT = (Get-Content "$work\port.txt").Trim()
    & "$work\felica.exe"
    $code = $LASTEXITCODE
    Get-Content "$work\mock.log" | ForEach-Object { "  aimedb: $_" }
    if ($code) { throw "AimeFelica.cpp assertion failed at line $code" }
    'PASS FeliCa tap parse, AimeDB felica_lookup_ex -> confirm -> register -> found again, cancelled scan, ScanOffline, offline mode, no AimeDB'
} finally {
    if ($mock -and !$mock.HasExited) { & taskkill /PID $mock.Id /F | Out-Null }
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
