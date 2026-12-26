using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace AmeLauncher
{
    public sealed class LaunchResult
    {
        public bool Ok { get; set; }
        public int Pid { get; set; }
        public IntPtr ProcessHandle { get; set; }
        public string Message { get; set; }
        internal bool CanSkipCharts { get; set; }
    }

    /// <summary>
    /// AME-ZERO v7.0 — 0ms Instant Silicon-Boundary Launcher.
    /// Zero IL rewriting, zero disk cache, zero ephemeral INI/MAP files, zero bytes written to SDEZ!
    /// Spawns stock Sinmai.exe CREATE_SUSPENDED -> NtQueueApcThread(LoadLibraryW, ame_kernel.dll) -> ResumeThread.
    /// </summary>
    public static class AmeInjector
    {
        private const uint CREATE_SUSPENDED = 0x00000004;
        private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
        private const uint MEM_COMMIT = 0x1000;
        private const uint MEM_RESERVE = 0x2000;
        private const uint PAGE_READWRITE = 0x04;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFOW
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public int dwProcessId;
            public int dwThreadId;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcessW(
            string lpApplicationName, string lpCommandLine, IntPtr lpProcessAttributes, IntPtr lpThreadAttributes,
            bool bInheritHandles, uint dwCreationFlags, IntPtr lpEnvironment, string lpCurrentDirectory,
            ref STARTUPINFOW lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualAllocEx(IntPtr hProcess, IntPtr lpAddress, UIntPtr dwSize, uint flAllocationType, uint flProtect);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, UIntPtr nSize, out UIntPtr lpNumberOfBytesWritten);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandleW(string lpModuleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        // Not kernel32!QueueUserAPC: that one wraps the routine so it runs inside the *calling* thread's activation
        // context, passing a pointer that only means something in this process. The launcher's WinForms threads carry
        // one (visual styles), so the game read a launcher address in ntdll's activation-context code and died at
        // start (0xC0000005 at ntdll+0x43A33) before ame_kernel.dll ever loaded. The ntdll call queues the bare routine.
        [DllImport("ntdll.dll")]
        private static extern int NtQueueApcThread(IntPtr hThread, IntPtr apcRoutine, IntPtr arg1, IntPtr arg2, IntPtr arg3);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint ResumeThread(IntPtr hThread);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

        public static bool WaitProcessExit(IntPtr hProcess, int timeoutMs, out uint exitCode)
        {
            exitCode = 0xFFFFFFFFu;
            if (hProcess == IntPtr.Zero) return false;
            try
            {
                uint w = WaitForSingleObject(hProcess, timeoutMs < 0 ? 0xFFFFFFFFu : (uint)timeoutMs);
                if (w != 0u) return false;
                return GetExitCodeProcess(hProcess, out exitCode);
            }
            finally
            {
                CloseHandle(hProcess);
            }
        }

        public static LaunchResult LaunchCartridge(AmeConfig cfg, TopologySnapshotDto topo) => LaunchSession(cfg,topo,true);

        internal static LaunchResult LaunchSession(AmeConfig cfg, TopologySnapshotDto topo, bool includeCharts)
        {
            string pkgDir = TopologyProbe.ResolvePackageDir(cfg.CartridgePath);
            if (pkgDir == null)
                return new LaunchResult { Ok = false, Message = "找不到游戏，请在设置中重新选择游戏目录。" };

            string slotDir;
            ModSession mods;
            try
            {
                mods = ModSession.Prepare(pkgDir, cfg);
                slotDir = CartridgeSlot.PrepareWithData(pkgDir,includeCharts,mods.DataRoot);
            }
            catch (ChartMountException ex)
            {
                return new LaunchResult { Message=ex.Message, CanSkipCharts=includeCharts };
            }
            catch (Exception ex)
            {
                return new LaunchResult { Ok = false, Message = "准备游戏目录失败 · " + ex.Message };
            }

            string sinmaiExe = Path.Combine(slotDir, "Sinmai.exe");
            string kernelDll = Path.Combine(LauncherPaths.RuntimeDir, "ame_kernel.dll");
            string runtimeDll = Path.Combine(LauncherPaths.RuntimeDir, "AmeRuntime.dll");
            if (!File.Exists(kernelDll) || !File.Exists(runtimeDll) || !File.Exists(Path.Combine(LauncherPaths.RuntimeDir,"Ame.Api.dll")))
                return new LaunchResult { Ok = false, Message = "游戏运行组件不完整，请检查内核、AmeRuntime 和 Ame.Api。" };

            Directory.CreateDirectory(LauncherPaths.LogsDir);
            // The departure receipt reads these logs after the game exits. A game that dies before AME loads writes
            // none, and the receipt would then report the previous session as this one, so last session's are moved aside.
            foreach (string name in new[] { "ame_kernel.log", "ame_runtime.log" })
            {
                string current = Path.Combine(LauncherPaths.LogsDir, name);
                try
                {
                    if (!File.Exists(current)) continue;
                    File.Copy(current, Path.ChangeExtension(current, ".prev.log"), true);
                    File.Delete(current);
                }
                catch { }
            }

            if (!File.Exists(LauncherPaths.ConfigPath)) ConfigStore.Save(LauncherPaths.ConfigPath, cfg);
            // Earlier saves go into the score book before the game writes to it. A failure is tried again next time
            // and never keeps the game from starting.
            try
            {
                string taken = PlayerCareer.Start(pkgDir, cfg);
                if (taken != null) LauncherLog.Write("[scores] " + taken);
            }
            catch (Exception ex) { LauncherLog.Write("[scores] " + ex); }
            string calibration=DeviceProfiles.Session(cfg,topo);
            string cmdArgs = TopologyProbe.GameArguments(cfg.Display,topo);

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["AME_ROOT_DIR"] = LauncherPaths.DistRoot,
                ["AME_RUNTIME_DIR"] = LauncherPaths.RuntimeDir,
                ["AME_MODS_DIR"] = LauncherPaths.ModsDir,
                ["AME_MODS_SKIPPED"] = mods.Skipped,
                ["AME_ASSETS_DIR"] = LauncherPaths.AssetsDir,
                ["AME_CONFIG_PATH"] = LauncherPaths.ConfigPath,
                ["AME_DIRECT_PLAY"] = "1",
                ["AME_SESSION_NOTE_CLOCK"] = (cfg.Display.Pacer=="vblank" || cfg.Display.Singularity) && (cfg.Display.Height>cfg.Display.Width || (cfg.Display.DualSide && cfg.Display.SelfHealH>cfg.Display.SelfHealW)) &&
                    (cfg.Display.SelfHealHz==59 || cfg.Display.SelfHealHz==60) ? "60" : "off",
                ["AME_SESSION_CALIBRATION"] = calibration,
                ["AME_SESSION_SOUND"] = cfg.Audio.SessionFormat(topo),
                ["AME_SESSION_DISPLAY"] = TopologyProbe.SessionDisplay(cfg.Display),
                ["AME_LOG_PATH"] = Path.Combine(LauncherPaths.LogsDir, "ame_kernel.log"),
                ["PATH"] = LauncherPaths.RuntimeDir + ";" + pathEnv
            };

            return SpawnSuspendedAndInjectApc(sinmaiExe, cmdArgs, slotDir, kernelDll, env);
        }

        public static LaunchResult SpawnSuspendedAndInjectApc(
            string exePath, string arguments, string workingDir, string dllPath,
            IDictionary<string, string> envOverrides)
        {
            if (!File.Exists(exePath))
                return new LaunchResult { Ok = false, Message = "Target exe missing: " + exePath };
            if (!File.Exists(dllPath))
                return new LaunchResult { Ok = false, Message = "Kernel DLL missing: " + dllPath };

            IntPtr envBlock = BuildUnicodeEnvBlock(envOverrides);
            var si = new STARTUPINFOW { cb = Marshal.SizeOf(typeof(STARTUPINFOW)) };
            string cmdLine = string.IsNullOrWhiteSpace(arguments) ? $"\"{exePath}\"" : $"\"{exePath}\" {arguments}";

            PROCESS_INFORMATION pi;
            bool created = CreateProcessW(
                exePath, cmdLine, IntPtr.Zero, IntPtr.Zero, false,
                CREATE_SUSPENDED | CREATE_UNICODE_ENVIRONMENT,
                envBlock, workingDir, ref si, out pi);
            Marshal.FreeHGlobal(envBlock);

            if (!created)
                return new LaunchResult { Ok = false, Message = $"CreateProcessW failed (err={Marshal.GetLastWin32Error()})" };

            try
            {
                byte[] dllBytes = Encoding.Unicode.GetBytes(dllPath + "\0");
                IntPtr remoteBuf = VirtualAllocEx(pi.hProcess, IntPtr.Zero, (UIntPtr)dllBytes.Length, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
                if (remoteBuf == IntPtr.Zero)
                    throw new InvalidOperationException($"VirtualAllocEx failed (err={Marshal.GetLastWin32Error()})");

                if (!WriteProcessMemory(pi.hProcess, remoteBuf, dllBytes, (UIntPtr)dllBytes.Length, out _))
                    throw new InvalidOperationException($"WriteProcessMemory failed (err={Marshal.GetLastWin32Error()})");

                IntPtr hKernel32 = GetModuleHandleW("kernel32.dll");
                IntPtr pLoadLibW = GetProcAddress(hKernel32, "LoadLibraryW");
                if (pLoadLibW == IntPtr.Zero)
                    throw new InvalidOperationException("GetProcAddress(LoadLibraryW) failed");

                int apcStatus = NtQueueApcThread(pi.hThread, pLoadLibW, remoteBuf, IntPtr.Zero, IntPtr.Zero);
                if (apcStatus < 0)
                    throw new InvalidOperationException($"NtQueueApcThread failed (NTSTATUS 0x{apcStatus:X8})");

                if (ResumeThread(pi.hThread) == 0xFFFFFFFFu)
                    throw new InvalidOperationException($"ResumeThread failed (err={Marshal.GetLastWin32Error()})");

                IntPtr keepProc = pi.hProcess;
                pi.hProcess = IntPtr.Zero;
                return new LaunchResult
                {
                    Ok = true,
                    Pid = pi.dwProcessId,
                    ProcessHandle = keepProc,
                    Message = $"AME-ZERO v7.0 injected {Path.GetFileName(dllPath)} via an early APC into PID {pi.dwProcessId} (0ms, 100% stock SDEZ)."
                };
            }
            catch (Exception ex)
            {
                try { TerminateProcess(pi.hProcess, 1); } catch { }
                return new LaunchResult { Ok = false, Message = ex.Message };
            }
            finally
            {
                CloseHandle(pi.hThread);
                if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
            }
        }

        private static IntPtr BuildUnicodeEnvBlock(IDictionary<string, string> overrides)
        {
            var merged = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Collections.DictionaryEntry de in Environment.GetEnvironmentVariables())
                merged[de.Key.ToString()] = de.Value?.ToString() ?? "";
            if (overrides != null)
                foreach (var kv in overrides)
                    merged[kv.Key] = kv.Value ?? "";

            var sb = new StringBuilder();
            foreach (var kv in merged)
            {
                sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\0');
            }
            sb.Append('\0');

            byte[] bytes = Encoding.Unicode.GetBytes(sb.ToString());
            IntPtr ptr = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, ptr, bytes.Length);
            return ptr;
        }
    }
}
