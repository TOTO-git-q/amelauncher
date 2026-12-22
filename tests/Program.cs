using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using AmeLauncher;
using AmeRuntime.ModHost;
using SinMod.Api;

namespace AmeTests
{
    internal static class Program
    {
        private const string RootDir = @"E:\dev\amelauncher";
        // AME_TEST_DIST points the kernel and runtime tests at a staged build before it is installed.
        private static readonly string DistDir = Environment.GetEnvironmentVariable("AME_TEST_DIST") ?? @"E:\dev\amelauncher\dist";
        private const string ReferenceSdez = @"D:\maimai2\Package";

        private static int Main()
        {
            AppDomain.CurrentDomain.AssemblyResolve += ResolveTestDeps;

            // Point native AME-ZERO kernel at dist\ and config\ame.json BEFORE loading ame_kernel.dll
            Environment.SetEnvironmentVariable("AME_ROOT_DIR", DistDir);
            Environment.SetEnvironmentVariable("AME_CONFIG_PATH", LauncherPaths.ConfigPath);

            int passed = 0;
            void Run(string name, Action test)
            {
                Console.Write($"[TEST] {name} ... ");
                test();
                passed++;
                Console.WriteLine("PASS");
            }

            try
            {
                Run("1. Live QueueUserAPC(LoadLibraryW, ame_kernel.dll) Injection Proof (v7.0)", TestLiveApcInjection);
                Run("2. Silicon-Boundary 669/669 amdaemon_api + 8/8 Cake + Live Native ALLS Proof", TestSiliconBoundaryAllsAndCake);
                Run("3. AME_PULSE Universal Peripheral Manifold + Native Input Fusion Proof", TestAmePulseUniversalEngine);
                Run("4. Zero-MelonLoader SinMod.Api 1.0 Mod Host Discovery & IPlugin Binding (5 Mods)", TestModHostAllFiveMods);
                Run("5. TopologyProbe + Cartridge Inspection + Unified ame.json Config Proof", TestTopologyAndConfig);
                Run("6. Ultimate Zero-Bloat Hygiene Audit of dist\\ (0 Legacy/Cecil/Cache/INI)", TestZeroBloatHygiene);
                Run("7. Red-Team P0/P1 Remediation + Concierge Assimilator Proof", TestRedTeamP0P1AndConcierge);
                Run("8. Codex Lethal Regressions (4KiB Stack + AimeId + FeliCa17 + BackupFail + Config + DeadPID)", TestCodexLethalRegressions);
                Run("9. JVS Id Width vs Stock AMDaemon.NET + One RequestState per Backup Request", TestJvsWidthAndBackupRequests);

                Console.WriteLine();
                Console.WriteLine($"ALL OK ({passed}/9 tests passed)");
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("FAIL");
                Console.Error.WriteLine(ex.ToString());
                return 1;
            }
        }

        private static Assembly ResolveTestDeps(object sender, ResolveEventArgs args)
        {
            string simple = new AssemblyName(args.Name).Name + ".dll";
            string[] dirs =
            {
                Path.Combine(DistDir, "runtime"),
                Path.Combine(RootDir, "refs", "unity"),
                Path.Combine(RootDir, "refs", "webview2"),
                @"D:\maimai2\Package\Sinmai_Data\Managed"
            };
            foreach (string d in dirs)
            {
                string p = Path.Combine(d, simple);
                if (File.Exists(p)) return Assembly.LoadFrom(p);
            }
            return null;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("ASSERTION FAILED: " + msg);
        }

        // --------------------------------------------------------------------
        // TEST 1: Live QueueUserAPC(LoadLibraryW, ame_kernel.dll) v7.0
        // --------------------------------------------------------------------
        private static void TestLiveApcInjection()
        {
            string targetExe = Path.Combine(RootDir, "tests", "bin", "AmeInjectTarget.exe");
            string kernelDll = Path.Combine(DistDir, "runtime", "ame_kernel.dll");
            Assert(File.Exists(targetExe), "Missing test target: " + targetExe);
            Assert(File.Exists(kernelDll), "Missing kernel DLL: " + kernelDll);

            string markerPath = Path.Combine(DistDir, "logs", "apc_selftest_marker.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(markerPath));
            if (File.Exists(markerPath)) File.Delete(markerPath);

            var env = new Dictionary<string, string>
            {
                ["AME_SELFTEST_MARKER"] = markerPath,
                ["AME_ROOT_DIR"] = DistDir,
                ["AME_CONFIG_PATH"] = LauncherPaths.ConfigPath,
                ["AME_LOG_PATH"] = Path.Combine(DistDir, "logs", "ame_kernel_selftest.log")
            };

            var res = AmeInjector.SpawnSuspendedAndInjectApc(targetExe, "", Path.GetDirectoryName(targetExe), kernelDll, env);
            Assert(res.Ok, "SpawnSuspendedAndInjectApc failed: " + res.Message);

            Assert(AmeInjector.WaitProcessExit(res.ProcessHandle, 5000, out uint exitCode), "AmeInjectTarget.exe timed out");
            Assert(exitCode == 0u, $"AmeInjectTarget.exe exited with {exitCode} (42 means ame_kernel.dll was NOT loaded before entry point!)");

            Assert(File.Exists(markerPath), "ame_kernel.dll did not write AME_SELFTEST_MARKER!");
            string marker = File.ReadAllText(markerPath).Trim();
            Assert(marker.Contains("AME_KERNEL_V700_INJECTED"), $"Unexpected marker content: '{marker}'");
            Console.Write($"(marker='{marker}') ");
        }

        // --------------------------------------------------------------------
        // Native Win32 & AME-ZERO v7.0 Delegates
        // --------------------------------------------------------------------
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string path);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
        private static extern IntPtr GetProcAddress(IntPtr hMod, string proc);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeBackupRecord
        {
            public IntPtr Address;
            public UIntPtr Size;
            public int Device;
            public int Pad;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate uint   FnKernelVersion();
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void   FnVoid();
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate byte   FnBool();
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int    FnInt();
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate IntPtr FnPtr();
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate IntPtr FnPtrFromInt(int i);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate IntPtr FnPtrFromPtr(IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate uint   FnUintFromPtr(IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate byte   FnBoolFromPtr(IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate byte   FnBoolFromPtrWStr(IntPtr p, [MarshalAs(UnmanagedType.LPWStr)] string s);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate IntPtr FnBackupSetup(NativeBackupRecord[] recs, int count, [MarshalAs(UnmanagedType.LPWStr)] string gameId);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate IntPtr FnBackupSave(int idx);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int    FnIntFromInt(int i);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void   FnAccessMake([MarshalAs(UnmanagedType.LPWStr)] string src, [MarshalAs(UnmanagedType.LPWStr)] string sep, byte[] dst, int dstSize);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate IntPtr FnAccessToStr(byte[] src, int srcSize, [MarshalAs(UnmanagedType.LPWStr)] string sep);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate uint   FnVerMake(uint maj, uint min, uint rel);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate IntPtr FnVerToStr(uint v, byte withoutPatch);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int    FnCakeGetEncSize(int len);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int    FnCakeEncDec(byte[] inData, byte[] outData, int inSize, ref int outSize);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int    FnCakeObfLen(byte[] inData, int len);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int    FnCakeObf([MarshalAs(UnmanagedType.LPStr)] string api, byte[] outData, int len);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int    FnCakeCheckSrv(IntPtr a, IntPtr b);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate byte   FnAimeStart(IntPtr u, int cmd);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void   FnAimeSetLed(IntPtr u, byte r, byte g, byte b);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int    FnPulseReadEx(ref NativePulseInput input, uint cbSize, uint consumeFlags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int    FnPulseWriteLedMasked(ref NativePulseOutput output, uint cbSize, uint fieldMask);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int    FnPulseStop();
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int    FnPulseConfigure(
            int kb, int polar, [MarshalAs(UnmanagedType.LPStr)] string tPort, uint tBaud, [MarshalAs(UnmanagedType.LPStr)] string lPort, uint lBaud);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate uint   FnUint();
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate byte   FnBoolFromUint(uint v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void   FnBytesTransfer(byte[] src, int srcSize, byte[] dst, int dstSize);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int    FnIntFromBytes(byte[] src, int srcSize);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate IntPtr FnPtrFromBytes(byte[] src, int srcSize);

        private static T Bind<T>(IntPtr hMod, string name) where T : class
        {
            IntPtr p = GetProcAddress(hMod, name);
            Assert(p != IntPtr.Zero, $"GetProcAddress('{name}') returned NULL!");
            return Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T;
        }

        private static Dictionary<string, (long Len, long Ticks)> SnapshotDir(string dir)
        {
            var map = new Dictionary<string, (long, long)>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Directory.GetFiles(dir))
            {
                var fi = new FileInfo(f);
                map[f] = (fi.Length, fi.LastWriteTimeUtc.Ticks);
            }
            string managed = Path.Combine(dir, "Sinmai_Data", "Managed");
            if (Directory.Exists(managed))
            {
                foreach (string f in Directory.GetFiles(managed))
                {
                    var fi = new FileInfo(f);
                    map[f] = (fi.Length, fi.LastWriteTimeUtc.Ticks);
                }
            }
            return map;
        }

        // Pure zero-dependency ECMA-335 CLI Metadata ImplMap (0x1C) + ModuleRef (0x1A) reader!
        // Reads raw P/Invoke tables straight from stock PE bytes without CLR loading or Mono.Cecil.
        private static HashSet<string> CollectDllImportEntryPoints(string assemblyPath, params string[] dllNames)
        {
            var wanted = new HashSet<string>(dllNames, StringComparer.OrdinalIgnoreCase);
            var exports = new HashSet<string>(StringComparer.Ordinal);
            byte[] pe = File.ReadAllBytes(assemblyPath);

            uint U32(int o) => BitConverter.ToUInt32(pe, o);
            ushort U16(int o) => BitConverter.ToUInt16(pe, o);
            ulong U64(int o) => BitConverter.ToUInt64(pe, o);

            int peOff = (int)U32(0x3C);
            ushort numSec = U16(peOff + 6);
            ushort optSize = U16(peOff + 20);
            int optOff = peOff + 24;
            bool pe32Plus = U16(optOff) == 0x20B;
            int ddOff = optOff + (pe32Plus ? 112 : 96);
            uint cliRva = U32(ddOff + 14 * 8);
            int secOff = optOff + optSize;

            int RvaToOff(uint rva)
            {
                for (int i = 0; i < numSec; i++)
                {
                    int s = secOff + i * 40;
                    uint vSize = U32(s + 8), vAddr = U32(s + 12), rSize = U32(s + 16), rPtr = U32(s + 20);
                    uint span = Math.Max(vSize, rSize);
                    if (rva >= vAddr && rva < vAddr + span) return (int)(rPtr + (rva - vAddr));
                }
                throw new InvalidOperationException($"RVA 0x{rva:X} not mapped in {assemblyPath}");
            }

            int cliOff = RvaToOff(cliRva);
            int mdOff = RvaToOff(U32(cliOff + 8));
            Assert(U32(mdOff) == 0x424A5342u, "Invalid CLI metadata magic (BSJB)");
            int verLen = (int)U32(mdOff + 12);
            int pos = mdOff + 16 + ((verLen + 3) & ~3);
            ushort streamCount = U16(pos + 2);
            pos += 4;

            int tblOff = 0, strOff = 0;
            for (int i = 0; i < streamCount; i++)
            {
                int sOff = mdOff + (int)U32(pos);
                pos += 8;
                int nameStart = pos;
                while (pe[pos] != 0) pos++;
                string name = Encoding.ASCII.GetString(pe, nameStart, pos - nameStart);
                pos = (pos + 4) & ~3;
                if (name == "#~" || name == "#-") tblOff = sOff;
                else if (name == "#Strings") strOff = sOff;
            }
            Assert(tblOff > 0 && strOff > 0, "Missing #~ or #Strings metadata stream");

            string ReadUtf8Z(int idx)
            {
                int p = strOff + idx, end = p;
                while (end < pe.Length && pe[end] != 0) end++;
                return Encoding.UTF8.GetString(pe, p, end - p);
            }

            byte heapSizes = pe[tblOff + 6];
            int strSz = (heapSizes & 1) != 0 ? 4 : 2;
            int guidSz = (heapSizes & 2) != 0 ? 4 : 2;
            int blobSz = (heapSizes & 4) != 0 ? 4 : 2;
            ulong valid = U64(tblOff + 8);
            int cur = tblOff + 24;

            int[] rows = new int[64];
            for (int t = 0; t < 64; t++)
            {
                if (((valid >> t) & 1UL) != 0) { rows[t] = (int)U32(cur); cur += 4; }
            }

            int TIdx(int t) => rows[t] < 65536 ? 2 : 4;
            int Coded(int bits, params int[] tbls)
            {
                int max = 0;
                foreach (int t in tbls) if (rows[t] > max) max = rows[t];
                return max < (1 << (16 - bits)) ? 2 : 4;
            }

            int ReadIdx(int o, int sz) => sz == 4 ? (int)U32(o) : U16(o);

            // Row sizes for ECMA-335 tables 0x00 .. 0x1C
            int[] rsz = new int[0x1D];
            rsz[0x00] = 2 + strSz + guidSz * 3; // Module
            rsz[0x01] = Coded(2, 0x00, 0x1A, 0x23, 0x01) + strSz * 2; // TypeRef
            rsz[0x02] = 4 + strSz * 2 + Coded(2, 0x02, 0x01, 0x1B) + TIdx(0x04) + TIdx(0x06); // TypeDef
            rsz[0x03] = TIdx(0x04); // FieldPtr
            rsz[0x04] = 2 + strSz + blobSz; // Field
            rsz[0x05] = TIdx(0x06); // MethodPtr
            rsz[0x06] = 4 + 2 + 2 + strSz + blobSz + TIdx(0x08); // MethodDef
            rsz[0x07] = TIdx(0x08); // ParamPtr
            rsz[0x08] = 2 + 2 + strSz; // Param
            rsz[0x09] = TIdx(0x02) + Coded(2, 0x02, 0x01, 0x1B); // InterfaceImpl
            rsz[0x0A] = Coded(3, 0x02, 0x01, 0x1A, 0x06, 0x1B) + strSz + blobSz; // MemberRef
            rsz[0x0B] = 2 + Coded(2, 0x04, 0x08, 0x17) + blobSz; // Constant
            rsz[0x0C] = Coded(5, 0x06, 0x04, 0x01, 0x02, 0x08, 0x09, 0x0A, 0x00, 0x0E, 0x17, 0x14, 0x11, 0x1A, 0x1B, 0x20, 0x23, 0x26, 0x27, 0x28, 0x2A, 0x2C, 0x2B)
                      + Coded(3, 0x06, 0x0A) + blobSz; // CustomAttribute
            rsz[0x0D] = Coded(1, 0x04, 0x08) + blobSz; // FieldMarshal
            rsz[0x0E] = 2 + Coded(2, 0x02, 0x06, 0x20) + blobSz; // DeclSecurity
            rsz[0x0F] = 2 + 4 + TIdx(0x02); // ClassLayout
            rsz[0x10] = 4 + TIdx(0x04); // FieldLayout
            rsz[0x11] = blobSz; // StandAloneSig
            rsz[0x12] = TIdx(0x02) + TIdx(0x14); // EventMap
            rsz[0x13] = TIdx(0x14); // EventPtr
            rsz[0x14] = 2 + strSz + Coded(2, 0x02, 0x01, 0x1B); // Event
            rsz[0x15] = TIdx(0x02) + TIdx(0x17); // PropertyMap
            rsz[0x16] = TIdx(0x17); // PropertyPtr
            rsz[0x17] = 2 + strSz + blobSz; // Property
            rsz[0x18] = 2 + TIdx(0x06) + Coded(1, 0x14, 0x17); // MethodSemantics
            rsz[0x19] = TIdx(0x02) + Coded(1, 0x06, 0x0A) * 2; // MethodImpl
            rsz[0x1A] = strSz; // ModuleRef
            rsz[0x1B] = blobSz; // TypeSpec
            int mfSz = Coded(1, 0x04, 0x06);
            int modRefIdxSz = TIdx(0x1A);
            rsz[0x1C] = 2 + mfSz + strSz + modRefIdxSz; // ImplMap

            string[] modRefs = new string[rows[0x1A] + 1];
            for (int t = 0; t <= 0x1C; t++)
            {
                if (t == 0x1A)
                {
                    for (int r = 1; r <= rows[0x1A]; r++)
                        modRefs[r] = ReadUtf8Z(ReadIdx(cur + (r - 1) * rsz[0x1A], strSz));
                }
                else if (t == 0x1C)
                {
                    for (int r = 0; r < rows[0x1C]; r++)
                    {
                        int ro = cur + r * rsz[0x1C];
                        int nameIdx = ReadIdx(ro + 2 + mfSz, strSz);
                        int scope = ReadIdx(ro + 2 + mfSz + strSz, modRefIdxSz);
                        if (scope > 0 && scope < modRefs.Length && wanted.Contains(modRefs[scope]))
                            exports.Add(ReadUtf8Z(nameIdx));
                    }
                }
                cur += rows[t] * rsz[t];
            }
            return exports;
        }

        // --------------------------------------------------------------------
        // TEST 2: Silicon-Boundary Proof — 669/669 amdaemon_api + 8/8 Cake + Live ALLS
        // --------------------------------------------------------------------
        private static void TestSiliconBoundaryAllsAndCake()
        {
            Assert(Directory.Exists(ReferenceSdez), "Reference SDEZ missing at " + ReferenceSdez);
            var before = SnapshotDir(ReferenceSdez);

            string kernelDll = Path.Combine(DistDir, "runtime", "ame_kernel.dll");
            IntPtr h = LoadLibraryW(kernelDll);
            Assert(h != IntPtr.Zero, "LoadLibraryW(ame_kernel.dll) failed");

            // 1) Inspect REAL STOCK AMDaemon.NET.dll & Assembly-CSharp.dll via System.Reflection (ZERO Cecil!)
            string stockDaemon = Path.Combine(ReferenceSdez, "Sinmai_Data", "Managed", "AMDaemon.NET.dll");
            string stockGame   = Path.Combine(ReferenceSdez, "Sinmai_Data", "Managed", "Assembly-CSharp.dll");
            var amExports   = CollectDllImportEntryPoints(stockDaemon, "amdaemon_api");
            var cakeExports = CollectDllImportEntryPoints(stockGame, "Cake", "Cake.dll");

            Assert(amExports.Count >= 669, $"Expected >=669 amdaemon_api P/Invokes in stock AMDaemon.NET.dll, got {amExports.Count}");
            Assert(cakeExports.Count >= 8, $"Expected >=8 Cake P/Invokes in stock Assembly-CSharp.dll, got {cakeExports.Count}");

            int missingAm = 0;
            foreach (string ep in amExports)
            {
                if (GetProcAddress(h, ep) == IntPtr.Zero)
                {
                    missingAm++;
                    if (missingAm <= 5) Console.WriteLine($"\n  MISSING amdaemon_api: {ep}");
                }
            }
            Assert(missingAm == 0, $"ame_kernel.dll is missing {missingAm}/{amExports.Count} amdaemon_api exports!");

            int missingCake = 0;
            foreach (string ep in cakeExports)
            {
                if (GetProcAddress(h, ep) == IntPtr.Zero)
                {
                    missingCake++;
                    Console.WriteLine($"\n  MISSING Cake: {ep}");
                }
            }
            Assert(missingCake == 0, $"ame_kernel.dll is missing {missingCake}/{cakeExports.Count} Cake exports!");

            // 2) Live native ALLS execution against unified config/ame.json!
            Bind<FnVoid>(h, "AmeAllsInit")();
            Assert(Bind<FnBool>(h, "Core_isReady")() == 1, "Core_isReady() must return 1");
            Assert(Bind<FnInt>(h, "Core_setExceptionHook_count")() == 0, "Core_setExceptionHook_count() must return 0");

            string gameId = Marshal.PtrToStringUni(Bind<FnPtr>(h, "System_getGameId")());
            Assert(gameId == "SDEZ", $"System_getGameId() expected 'SDEZ', got '{gameId}'");

            IntPtr pKeychip = Bind<FnPtr>(h, "System_getKeychipId")();
            string keychipStr = Marshal.PtrToStringUni(Bind<FnPtrFromPtr>(h, "SerialId_id_value")(pKeychip));
            Assert(!string.IsNullOrWhiteSpace(keychipStr) && keychipStr.Length >= 8, $"Expected non-empty keychip from ame.json, got '{keychipStr}'");

            int optCount = Bind<FnInt>(h, "AppImage_getOptionCount")();
            Assert(optCount > 0, $"AppImage_getOptionCount() expected >0 option packs from D:\\maimai2\\Package\\option, got {optCount}");

            // Freedom Mode Credit Engine: 22 credits + FreePlay = false!
            IntPtr pCred0 = Bind<FnPtrFromInt>(h, "Credit_getPlayer")(0);
            uint credits = Bind<FnUintFromPtr>(h, "CreditUnit_getCredit")(pCred0);
            byte isFree  = Bind<FnBoolFromPtr>(h, "CreditUnit_isFreePlay")(pCred0);
            Assert(credits == 22u, $"Expected lockCredits=22, got {credits}");
            Assert(isFree == 0, $"Expected FreePlay=false (Freedom Mode safe!), got {isFree}");

            // Atomic Backup Save + Reload Round-Trip into dist\saves\ (ZERO bytes in SDEZ!)
            var fnSetup   = Bind<FnBackupSetup>(h, "Backup_setupRecords");
            var fnSave    = Bind<FnBackupSave>(h, "Backup_saveRecord");
            var fnRecStat = Bind<FnIntFromInt>(h, "Backup_getRecordStatus");
            var fnReqOk   = Bind<FnBoolFromPtr>(h, "RequestState_isSucceeded");
            string saveFile0 = Path.Combine(DistDir, "saves", "SDEZ_TEST_rec0.bin");
            if (File.Exists(saveFile0)) File.Delete(saveFile0);

            byte[] writeBuf = new byte[64];
            GCHandle hPin = GCHandle.Alloc(writeBuf, GCHandleType.Pinned);
            try
            {
                var recs = new[] { new NativeBackupRecord { Address = hPin.AddrOfPinnedObject(), Size = (UIntPtr)writeBuf.Length, Device = 1 } };
                IntPtr rSetup1 = fnSetup(recs, 1, "SDEZ_TEST");
                Assert(rSetup1 != IntPtr.Zero && fnReqOk(rSetup1) == 1, "Backup_setupRecords(first boot) failed");
                Assert(fnRecStat(0) == 2, $"Expected first-boot BrokenData(2), got {fnRecStat(0)}");

                // Game populates defaults and saves atomically off-thread (P1-2 async I/O!)
                for (int i = 0; i < writeBuf.Length; i++) writeBuf[i] = (byte)(0xA0 ^ i);
                var fnBusy = Bind<FnBool>(h, "Backup_isBusy");
                var fnDone = Bind<FnBoolFromPtr>(h, "RequestState_isDone");
                IntPtr rSave = fnSave(0);
                Assert(rSave != IntPtr.Zero, "Backup_saveRecord(0) returned NULL");
                // AMDaemon.NET syncs the record buffer in Core.PreExecute, so the kernel snapshots in Core_execute:
                // a save request stays pending (busy, not done) until then and must hold the buffer as of that frame.
                Assert(fnDone(rSave) == 0 && fnBusy() != 0, "Backup_saveRecord(0) completed before Core_execute committed it");
                Bind<FnVoid>(h, "Core_execute")();
                int spin = 0;
                while ((fnBusy() != 0 || fnDone(rSave) == 0) && spin++ < 400) Thread.Sleep(5);
                Assert(fnBusy() == 0 && fnDone(rSave) == 1, "Backup_isBusy()/isDone() never completed after async save!");
                Assert(fnReqOk(rSave) == 1, "Backup_saveRecord(0) did not report Succeeded=1 after disk flush!");
                Assert(fnRecStat(0) == 0, $"Expected Valid(0) after save, got {fnRecStat(0)}");
                Assert(File.Exists(saveFile0), "Atomic save file dist\\saves\\SDEZ_TEST_rec0.bin was not created!");

                // Zero buffer and prove reload restores exact bytes + Valid(0)!
                Array.Clear(writeBuf, 0, writeBuf.Length);
                IntPtr rSetup2 = fnSetup(recs, 1, "SDEZ_TEST");
                Assert(rSetup2 != IntPtr.Zero && fnReqOk(rSetup2) == 1, "Backup_setupRecords(reload) failed");
                Assert(fnRecStat(0) == 0, $"Expected Valid(0) after reload, got {fnRecStat(0)}");
                for (int i = 0; i < writeBuf.Length; i++)
                    Assert(writeBuf[i] == (byte)(0xA0 ^ i), $"Backup reload mismatch at byte {i}");
            }
            finally
            {
                hPin.Free();
                if (File.Exists(saveFile0)) File.Delete(saveFile0);
            }

            // AccessCode & Version Round-Trip
            byte[] acBuf = new byte[10];
            Bind<FnAccessMake>(h, "AccessCode_make")("12345678901234567890", null, acBuf, 10);
            string acOut = Marshal.PtrToStringUni(Bind<FnAccessToStr>(h, "AccessCode_toString")(acBuf, 10, null));
            Assert(acOut == "12345678901234567890", $"AccessCode roundtrip mismatch: '{acOut}'");
            uint ver = Bind<FnVerMake>(h, "Version_make_fromParts")(1, 60, 0);
            string verFull = Marshal.PtrToStringUni(Bind<FnVerToStr>(h, "Version_toString")(ver, 0));
            string verShort = Marshal.PtrToStringUni(Bind<FnVerToStr>(h, "Version_toString")(ver, 1));
            Assert(verFull == "1.60.00" && verShort == "1.60", $"Version_toString mismatch: full='{verFull}' short='{verShort}'");

            // Cake 8/8 Live Crypto & Header Proof
            byte[] plain = Encoding.UTF8.GetBytes("{\"userId\":123456,\"ok\":true}");
            int encSz = Bind<FnCakeGetEncSize>(h, "GetEncryptedSize")(plain.Length);
            Assert(encSz >= plain.Length, "Cake GetEncryptedSize invalid");
            byte[] enc = new byte[encSz];
            byte[] dec = new byte[encSz];
            int outEncSz = 0, outDecSz = 0;
            Assert(Bind<FnCakeEncDec>(h, "Encrypt")(plain, enc, plain.Length, ref outEncSz) != 0 && outEncSz == plain.Length, "Cake Encrypt failed");
            Assert(Bind<FnCakeEncDec>(h, "Decrypt")(enc, dec, outEncSz, ref outDecSz) != 0 && outDecSz == plain.Length, "Cake Decrypt failed");
            Assert(Encoding.UTF8.GetString(dec, 0, outDecSz) == Encoding.UTF8.GetString(plain), "Cake Encrypt/Decrypt roundtrip mismatch");

            byte[] apiBytes = Encoding.ASCII.GetBytes("GetUserDataApi");
            int obfLen = Bind<FnCakeObfLen>(h, "GetObfuscatorLength")(apiBytes, apiBytes.Length);
            Assert(obfLen == apiBytes.Length, "Cake GetObfuscatorLength mismatch");
            byte[] obfBuf = new byte[obfLen + 1];
            Assert(Bind<FnCakeObf>(h, "Obfuscator")("GetUserDataApi", obfBuf, obfLen) != 0, "Cake Obfuscator failed");
            Assert(Encoding.ASCII.GetString(obfBuf, 0, obfLen) == "GetUserDataApi", "Cake Obfuscator mismatch");
            string hdr = Marshal.PtrToStringAnsi(Bind<FnPtr>(h, "GetHttpEncryptHeader")());
            string hv  = Marshal.PtrToStringAnsi(Bind<FnPtr>(h, "GetHttpEncryptVersion")());
            Assert(hdr == "Mai-Encoding", $"P0-1 Cake header mismatch: expected 'Mai-Encoding', got '{hdr}'");
            Assert(hv == "1.99", $"P0-1 Cake version mismatch: expected '1.99', got '{hv}'");
            string realCakePath = Path.Combine(ReferenceSdez, "Sinmai_Data", "Plugins", "Cake.dll");
            if (File.Exists(realCakePath))
            {
                IntPtr hRealCake = LoadLibraryW(realCakePath);
                Assert(hRealCake != IntPtr.Zero, "Failed to load reference stock Cake.dll for parity check");
                string realHdr = Marshal.PtrToStringAnsi(Bind<FnPtr>(hRealCake, "GetHttpEncryptHeader")());
                string realHv  = Marshal.PtrToStringAnsi(Bind<FnPtr>(hRealCake, "GetHttpEncryptVersion")());
                Assert(hdr == realHdr && hv == realHv,
                    $"Cake parity mismatch vs real Cake.dll! ame=({hdr},{hv}) real=({realHdr},{realHv})");
            }
            Assert(Bind<FnCakeCheckSrv>(h, "CheckServerParameter")(IntPtr.Zero, IntPtr.Zero) != 0, "Cake CheckServerParameter failed");

            // Confirm ZERO bytes touched in stock SDEZ!
            var after = SnapshotDir(ReferenceSdez);
            Assert(before.Count == after.Count, $"SDEZ file count changed! before={before.Count} after={after.Count}");
            foreach (var kv in before)
                Assert(after.TryGetValue(kv.Key, out var cur) && cur.Len == kv.Value.Len && cur.Ticks == kv.Value.Ticks,
                    $"SDEZ file mutated: {kv.Key}");

            Console.Write($"({amExports.Count}/{amExports.Count} amdaemon_api + {cakeExports.Count}/{cakeExports.Count} Cake, {optCount} packs, cred={credits}, 0B in SDEZ) ");
        }

        // --------------------------------------------------------------------
        // TEST 3: AME_PULSE Universal Peripheral Manifold + Native Input Fusion
        // --------------------------------------------------------------------
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct NativeBitRule
        {
            public ushort Vid, Pid;
            public byte ByteOffset, BitMask, Invert, TargetKind, TargetBit, R0, R1, R2;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct NativePulseInput
        {
            public ulong TouchMask;
            public uint BtnMask, ActiveBuses;
            public ulong LastEdgeQpc;
            public uint Seq, AimeSeq;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 24)] public byte[] AimeCard;
            public uint R0, R1;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct NativePulseOutput
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 24)] public byte[] BtnRgb;
            public byte CircleLum, BodyLum, SideLum;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)] public byte[] BillboardRgb;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)] public byte[] AimeRgb;
            public byte Indicators, Pad0, Pad1;
            public uint OutSeq;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)] public uint[] Reserved;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int   FnTestDecode(int proto, ushort vid, ushort pid, byte[] raw, int len, out ulong touch, out uint btn);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate ulong FnProjectPolar(float nx, float ny);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int   FnSetRules(IntPtr rules, int count);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int   FnPulseRead(ref NativePulseInput input, uint cbSize);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int   FnPulseWriteLed(ref NativePulseOutput output, uint cbSize);

        private static void TestAmePulseUniversalEngine()
        {
            string kernelDll = Path.Combine(DistDir, "runtime", "ame_kernel.dll");
            IntPtr h = LoadLibraryW(kernelDll);
            Assert(h != IntPtr.Zero, "Failed to LoadLibrary ame_kernel.dll");

            var fnVer   = Bind<FnKernelVersion>(h, "AmeKernelVersion");
            var fnDec   = Bind<FnTestDecode>(h, "AmePulseTestDecode");
            var fnPolar = Bind<FnProjectPolar>(h, "AmePulseProjectPolar");
            var fnRules = Bind<FnSetRules>(h, "AmePulseSetCustomRules");
            var fnRead  = Bind<FnPulseRead>(h, "AmePulseRead");
            var fnLed   = Bind<FnPulseWriteLed>(h, "AmePulseWriteLed");

            Assert(fnVer() == 700u, $"Expected AmeKernelVersion 700, got {fnVer()}");

            // 1) Maimoller ADX 8-byte wire decode
            byte[] adx = { 0x01, 0x81, 0x04, 0x03, 0x10, 0x80, 0x55, 0x0F };
            Assert(fnDec(1, 0, 0, adx, adx.Length, out ulong adxT, out uint adxB) != 0, "ADX decode failed");
            ulong expectAdxT = (1UL << 0) | (1UL << 7) | (1UL << 10) | (1UL << 16) | (1UL << 17) | (1UL << 22) | (1UL << 33);
            uint  expectAdxB = 0x55u | (1u << 8) | (1u << 9) | (1u << 10) | (1u << 11);
            Assert(adxT == expectAdxT, $"ADX touch mismatch: got 0x{adxT:X} expected 0x{expectAdxT:X}");
            Assert(adxB == expectAdxB, $"ADX btn mismatch: got 0x{adxB:X} expected 0x{expectAdxB:X}");

            // 2) SEGA IO4 64-byte wire decode
            byte[] io4 = new byte[64];
            ushort sw0 = (1 << 2) | (1 << 3) | (1 << 9); // BTN1 + BTN2 + TEST
            io4[28] = (byte)(sw0 & 0xFF);
            io4[29] = (byte)(sw0 >> 8);
            io4[30] = 0x01; // COIN
            Assert(fnDec(2, 0x0CA3, 0x0021, io4, io4.Length, out _, out uint io4B) != 0, "IO4 decode failed");
            Assert(io4B == ((1u << 0) | (1u << 1) | (1u << 9) | (1u << 11)), $"IO4 btn mismatch: 0x{io4B:X}");

            // 3) Universal Declarative Custom Bit-Manifold
            var rules = new[]
            {
                new NativeBitRule { Vid = 0x1234, Pid = 0x5678, ByteOffset = 2, BitMask = 0x08, Invert = 0, TargetKind = 0, TargetBit = 4 },
                new NativeBitRule { Vid = 0x1234, Pid = 0x5678, ByteOffset = 3, BitMask = 0x02, Invert = 1, TargetKind = 1, TargetBit = 16 }
            };
            int rsz = Marshal.SizeOf(typeof(NativeBitRule));
            IntPtr rmem = Marshal.AllocHGlobal(rsz * rules.Length);
            try
            {
                for (int i = 0; i < rules.Length; i++) Marshal.StructureToPtr(rules[i], IntPtr.Add(rmem, i * rsz), false);
                Assert(fnRules(rmem, rules.Length) != 0, "AmePulseSetCustomRules failed");
                byte[] customRaw = { 0x00, 0x00, 0x08, 0xFD };
                Assert(fnDec(3, 0x1234, 0x5678, customRaw, customRaw.Length, out ulong cT, out uint cB) != 0, "Custom decode failed");
                Assert(cB == (1u << 4), $"Custom btn mismatch: 0x{cB:X}");
                Assert(cT == (1UL << 16), $"Custom touch mismatch: 0x{cT:X}");
                fnRules(IntPtr.Zero, 0);
            }
            finally { Marshal.FreeHGlobal(rmem); }

            // 4) SEGA 34-Zone Serial Touch 9-byte
            byte[] serial9 = { (byte)'(', 0x01, 0x00, 0x00, 0x06, 0x00, 0x00, 0x08, (byte)')' };
            Assert(fnDec(4, 0, 0, serial9, serial9.Length, out ulong sT, out _) != 0, "Serial touch decode failed");
            Assert(sT == ((1UL << 0) | (1UL << 16) | (1UL << 17) | (1UL << 33)), $"Serial touch mismatch: 0x{sT:X}");

            // 5) Polar 34-Zone Touchscreen Projector
            Assert(fnPolar(0.05f, 0.00f) == (1UL << 16), "Polar C1 failed");
            Assert(fnPolar(-0.05f, 0.00f) == (1UL << 17), "Polar C2 failed");
            Assert(fnPolar(0.15f, 0.35f) == (1UL << 8),  "Polar B1 failed");
            Assert(fnPolar(0.35f, 0.85f) == (1UL << 0),  "Polar A1 failed");
            Assert(fnPolar(0.00f, 0.90f) == (1UL << 18), "Polar D1 failed");
            Assert(fnPolar(0.00f, 0.65f) == (1UL << 26), "Polar E1 failed");
            Assert(fnPolar(1.50f, 0.00f) == 0UL,         "Polar outside circle should be 0");

            // 6) Cross-Process SHM IPC + LIVE FUSION INTO NATIVE amdaemon_api SwitchInput!
            PulseHost.InjectExternalPulse(1UL << 16, 0x105u); // C1 + BTN1|BTN3|SELECT
            var liveIn = new NativePulseInput { AimeCard = new byte[24] };
            Assert(fnRead(ref liveIn, 64u) != 0, "AmePulseRead failed");
            Assert((liveIn.TouchMask & (1UL << 16)) != 0, "SHM IPC touch fusion missing C1");
            Assert((liveIn.BtnMask & 0x105u) == 0x105u, "SHM IPC btn fusion missing BTN1|BTN3|SELECT");

            // Tick Core_execute() and read back through amdaemon_api!SwitchInput_isOn. Levels are the IO board's raw
            // bits: the ring buttons are active-low (the game inverts them, JvsButtonTableRecord.Invert = 1), select is not.
            Bind<FnVoid>(h, "Core_execute")();
            IntPtr pIn0 = Bind<FnPtrFromInt>(h, "Input_getPlayer")(0);
            IntPtr pIn1 = Bind<FnPtrFromInt>(h, "Input_getPlayer")(1);
            var fnSwOn = Bind<FnBoolFromPtrWStr>(h, "SwitchInput_isOn");
            Assert(fnSwOn(pIn0, "button_01") == 0, "SwitchInput_isOn(button_01) must be raw 0 while AME_PULSE BTN1 is pressed (active-low)");
            Assert(fnSwOn(pIn0, "button_03") == 0, "SwitchInput_isOn(button_03) must be raw 0 while AME_PULSE BTN3 is pressed (active-low)");
            Assert(fnSwOn(pIn0, "button_02") == 1, "SwitchInput_isOn(button_02) must be raw 1 while released (active-low)");
            Assert(fnSwOn(pIn0, "select") == 1, "SwitchInput_isOn(select) must be 1 while pressed (active-high)");
            Assert(fnSwOn(pIn1, "button_01") == 1, "2P SwitchInput_isOn(button_01) must read released (raw 1), not held");
            PulseHost.InjectExternalPulse(0UL, 0u);
            Bind<FnVoid>(h, "Core_execute")();
            var fnOffNow = Bind<FnBoolFromPtrWStr>(h, "SwitchInput_isOffNow");
            Assert(fnSwOn(pIn0, "button_01") == 1 && fnSwOn(pIn0, "select") == 0, "released buttons must read raw 1, released select 0");
            Assert(fnOffNow(pIn0, "button_01") == 0 && fnOffNow(pIn0, "select") == 1, "release edge: button_01 goes 0->1 (on), select 1->0 (off)");

            // LED Round-Trip
            var ledOut = new NativePulseOutput
            {
                BtnRgb = new byte[24],
                BillboardRgb = new byte[3],
                AimeRgb = new byte[3],
                Reserved = new uint[6]
            };
            ledOut.BtnRgb[0] = 0xFF; ledOut.BtnRgb[1] = 0x2E; ledOut.BtnRgb[2] = 0x88;
            Assert(fnLed(ref ledOut, 64u) != 0, "AmePulseWriteLed failed");
            var radar = PulseHost.SampleLive(false);
            Assert(radar.BtnRgb[0] == "#FF2E88", $"LED SHM mirror mismatch: got '{radar.BtnRgb[0]}'");

            // Clear virtual injection cleanly
            PulseHost.InjectExternalPulse(0UL, 0u);
            Bind<FnVoid>(h, "Core_execute")();
            Console.Write("(v700 · ADX+IO4+Custom+UART+Polar34+SHM/SwitchInput Fusion OK) ");
        }

        // --------------------------------------------------------------------
        // TEST 4: Zero-MelonLoader SinMod.Api 1.0 Mod Host (All 5 Mods)
        // --------------------------------------------------------------------
        private static void TestModHostAllFiveMods()
        {
            string modsDir = Path.Combine(DistDir, "mods");
            var discovered = AmePluginHost.DiscoverAllPlugins(modsDir);
            string[] expected =
            {
                "ngo-style", "partner-live2d", "ngo-plates", "maimai-pet", "hide-perfect-fx",
                "ame-hud", "ame-stats"
            };
            foreach (string id in expected)
                Assert(discovered.Any(d => d.Manifest.Id == id), $"Expected mod '{id}' not discovered in dist\\mods");

            foreach (var item in discovered)
            {
                var asm = Assembly.LoadFrom(item.DllPath);
                var t = asm.GetType(item.Manifest.EntryType, throwOnError: false);
                Assert(t != null, $"EntryType '{item.Manifest.EntryType}' not found in {item.DllPath}");
                bool isNative = typeof(Ame.Api.IPlugin).IsAssignableFrom(t);
                bool isLegacy = typeof(SinMod.Api.IPlugin).IsAssignableFrom(t);
                Assert(isNative || isLegacy, $"Type '{t.FullName}' does not implement Ame.Api.IPlugin or SinMod.Api.IPlugin");
                if (item.Manifest.Contract == "Ame.Api")
                    Assert(isNative && !isLegacy, $"Native Ame.Api plugin '{item.Manifest.Id}' must implement Ame.Api.IPlugin without SinMod.Api");

                bool refsMelon = asm.GetReferencedAssemblies().Any(r => r.Name.IndexOf("MelonLoader", StringComparison.OrdinalIgnoreCase) >= 0);
                Assert(!refsMelon, $"Mod {item.Manifest.Id} unexpectedly references MelonLoader!");
            }

            Console.Write($"({discovered.Count} mods bound to Ame.Api / SinMod.Api with 0 MelonLoader) ");
        }

        // --------------------------------------------------------------------
        // TEST 5: TopologyProbe + Cartridge Inspection + Unified ame.json
        // --------------------------------------------------------------------
        private static void TestTopologyAndConfig()
        {
            var topo = TopologyProbe.Probe();
            Assert(topo.Monitors.Count >= 1, "No monitors detected");
            Assert(topo.KernelReady, "KernelReady should be true");
            Assert(!string.IsNullOrWhiteSpace(topo.PulseSummary), "PulseSummary should be populated");

            var cart = TopologyProbe.InspectCartridge(ReferenceSdez);
            Assert(cart.Valid, "Reference SDEZ cartridge should be valid: " + cart.Error);
            Assert(cart.OptionPackCount > 0, "Expected >0 option packs in SDEZ");

            var cfg = ConfigStore.LoadChecked(LauncherPaths.ConfigPath);
            Assert(!string.IsNullOrWhiteSpace(cfg.Network.Server), "Expected server in ame.json");
            Assert(cfg.Gameplay.LockCredits == 22 && !cfg.Gameplay.Freeplay, "Expected lockCredits=22 and freeplay=false");
            Assert(cfg.Timing != null, "Expected timing section in ame.json");
            Assert(cfg.Pulse != null && cfg.Pulse.PolarTouch && cfg.Pulse.KeyboardMatrix, "Expected pulse defaults in ame.json");

            Console.Write($"({topo.Monitors.Count} monitors, {cart.OptionPackCount} packs, pulse={topo.PulseSummary}, offset={cfg.Timing.AdjustOffsetFrames:0.00}) ");
        }

        // --------------------------------------------------------------------
        // TEST 6: Ultimate Zero-Bloat Hygiene Audit of dist\
        // --------------------------------------------------------------------
        private static void TestZeroBloatHygiene()
        {
            string[] forbidden =
            {
                "MelonLoader.dll", "SinMod.dll", "amdaemon.exe", "version.dll", "dobby.dll",
                "AquaMai.dll", "MCM.dll", "libadxhid.dll", "hidapi.dll", "hinata.dll", "segatools.ini",
                "AmeDaemon.raw.dll", "AmePrep.dll", "ame_exo.ini", "ame_pulse.map"
            };
            var allPathsList = new List<string>();
            void WalkDist(string dir)
            {
                string name = Path.GetFileName(dir);
                if (string.Equals(name, "slot", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "recovery", StringComparison.OrdinalIgnoreCase)) return;
                if ((new DirectoryInfo(dir).Attributes & FileAttributes.ReparsePoint) != 0) return;
                allPathsList.AddRange(Directory.GetFiles(dir));
                foreach (string sub in Directory.GetDirectories(dir)) WalkDist(sub);
            }
            WalkDist(DistDir);
            string[] allPaths = allPathsList.ToArray();
            var allFiles = allPaths.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string bad in forbidden)
                Assert(!allFiles.Contains(bad), $"Forbidden legacy bloat file found in dist\\: {bad}");
            if (Directory.Exists(Path.Combine(DistDir, "cache")))
            {
                var legacyChartCaches = Directory.GetDirectories(Path.Combine(DistDir, "cache"), "charts-*");
                Assert(legacyChartCaches.Length == 0, "Forbidden legacy dist\\cache\\charts-* directory still exists!");
            }

            // Mono.Cecil ships exactly once: dist\runtime\Mono.Cecil.dll, the 0.10.4.0 build HarmonyX 2.10 and MonoMod 22 reference.
            string cecil = Path.Combine(DistDir, "runtime", "Mono.Cecil.dll");
            var cecils = allPaths.Where(f => Path.GetFileName(f).StartsWith("Mono.Cecil", StringComparison.OrdinalIgnoreCase)).ToArray();
            Assert(cecils.Length == 1 && string.Equals(cecils[0], cecil, StringComparison.OrdinalIgnoreCase),
                "Mono.Cecil must exist only as dist\\runtime\\Mono.Cecil.dll, found: " + string.Join(", ", cecils));
            var cecilId = AssemblyName.GetAssemblyName(cecil);
            string cecilToken = BitConverter.ToString(cecilId.GetPublicKeyToken() ?? new byte[0]).Replace("-", "").ToLowerInvariant();
            Assert(cecilId.Version == new Version(0, 10, 4, 0) && cecilToken == "50cebf1cceb9d05e",
                "dist\\runtime\\Mono.Cecil.dll must be 0.10.4.0 / 50cebf1cceb9d05e, found " + cecilId.FullName);

            // Every managed reference of the runtime and the mods must resolve inside the game itself:
            // stock Sinmai_Data\Managed plus dist\runtime. A miss here is a mod that can never load in Sinmai.
            var provided = Directory.GetFiles(Path.Combine(ReferenceSdez, "Sinmai_Data", "Managed"), "*.dll")
                .Concat(Directory.GetFiles(Path.Combine(DistDir, "runtime"), "*.dll"))
                .Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var managed = Directory.GetFiles(Path.Combine(DistDir, "runtime"), "*.dll")
                .Concat(Directory.GetFiles(Path.Combine(DistDir, "mods"), "*.dll", SearchOption.AllDirectories))
                .Where(IsManagedAssembly).ToArray();
            var missing = new List<string>();
            foreach (string dll in managed)
                foreach (AssemblyName r in Assembly.ReflectionOnlyLoadFrom(dll).GetReferencedAssemblies())
                    if (!provided.Contains(r.Name)) missing.Add($"{Path.GetFileName(dll)} -> {r.FullName}");
            Assert(missing.Count == 0, "Managed references the game cannot load:\n  " + string.Join("\n  ", missing));

            Console.Write($"(0/{forbidden.Length} banned legacy/INI files, 0 cache\\ dir, Cecil 0.10.4 only, {managed.Length} assemblies closed over game Managed) ");
        }

        private static bool IsManagedAssembly(string path)
        {
            try { AssemblyName.GetAssemblyName(path); return true; }
            catch (BadImageFormatException) { return false; }
        }

        // --------------------------------------------------------------------
        // TEST 7: Red-Team P0/P1 Remediation + Concierge Assimilator Proof
        // --------------------------------------------------------------------
        private static void TestRedTeamP0P1AndConcierge()
        {
            string kernelDll = Path.Combine(DistDir, "runtime", "ame_kernel.dll");
            IntPtr h = LoadLibraryW(kernelDll);
            Assert(h != IntPtr.Zero, "LoadLibraryW(ame_kernel.dll) failed");

            var fnDec        = Bind<FnTestDecode>(h, "AmePulseTestDecode");
            var fnReadEx     = Bind<FnPulseReadEx>(h, "AmePulseReadEx");
            var fnLedMasked  = Bind<FnPulseWriteLedMasked>(h, "AmePulseWriteLedMasked");
            var fnStop       = Bind<FnPulseStop>(h, "AmePulseStop");
            var fnCfg        = Bind<FnPulseConfigure>(h, "AmePulseConfigure");
            var fnAimeUnit   = Bind<FnPtrFromInt>(h, "Aime_getUnit");
            var fnAimeStart  = Bind<FnAimeStart>(h, "AimeUnit_start");
            var fnAimeHasRes = Bind<FnBoolFromPtr>(h, "AimeUnit_hasResult");
            var fnAimeGetRes = Bind<FnPtrFromPtr>(h, "AimeUnit_getResult");
            var fnAimeValid  = Bind<FnBoolFromPtr>(h, "AimeResult_valid");
            var fnAimeLed    = Bind<FnAimeSetLed>(h, "AimeUnit_setLed");
            var fnTrigScan   = Bind<FnVoid>(h, "AmeAllsTriggerScan");
            var fnExec       = Bind<FnVoid>(h, "Core_execute");

            // 1) P0-7: Active-low SEGA IO4 polarity (idle, single button, 5-button low-byte chord, coin)
            byte[] io4 = new byte[64];
            void SetIo4(ushort sw0, ushort sw1)
            {
                Array.Clear(io4, 0, io4.Length);
                io4[28] = (byte)(sw0 & 0xFF); io4[29] = (byte)(sw0 >> 8);
                io4[30] = (byte)(sw1 & 0xFF); io4[31] = (byte)(sw1 >> 8);
            }
            SetIo4(0xFFFF, 0xFFFF); // Idle active-low -> 0
            Assert(fnDec(2, 0x0CA3, 0x0021, io4, 64, out _, out uint bIdle) != 0 && bIdle == 0u, $"P0-7 IO4 idle expected 0, got 0x{bIdle:X}");
            SetIo4(0xFFFB, 0xFFFF); // Single BTN1 press (bit 2 pulled low) -> ONLY AME_BTN_1!
            Assert(fnDec(2, 0x0CA3, 0x0021, io4, 64, out _, out uint bOne) != 0 && bOne == 1u, $"P0-7 IO4 single BTN1 expected 0x1, got 0x{bOne:X}");
            SetIo4(0xFFB0, 0xFFFF); // 5-button low-byte chord (bits 0,1,2,3,6 pulled low) -> BTN1|BTN2|BTN3|SELECT|SERVICE
            uint expectChord = (1u << 0) | (1u << 1) | (1u << 2) | (1u << 8) | (1u << 10);
            Assert(fnDec(2, 0x0CA3, 0x0021, io4, 64, out _, out uint bChord) != 0 && bChord == expectChord, $"P0-7 IO4 5-btn chord expected 0x{expectChord:X}, got 0x{bChord:X}");
            SetIo4(0xFFFF, 0xFFFE); // Active-low COIN (sw1 bit 0 pulled low)
            Assert(fnDec(2, 0x0CA3, 0x0021, io4, 64, out _, out uint bCoin) != 0 && bCoin == (1u << 11), $"P0-7 IO4 coin expected 0x800, got 0x{bCoin:X}");

            // 2) P0-8: Partial LED Merge (Aime LED must NOT wipe 8-button RGB in SHM!)
            var ledCab = new NativePulseOutput
            {
                BtnRgb = new byte[24],
                BillboardRgb = new byte[3],
                AimeRgb = new byte[3],
                Reserved = new uint[6]
            };
            ledCab.BtnRgb[0] = 0x11; ledCab.BtnRgb[1] = 0xCC; ledCab.BtnRgb[2] = 0xEE;
            Assert(fnLedMasked(ref ledCab, 64u, 0x17u) != 0, "P0-8 AmePulseWriteLedMasked(CABINET) failed");
            IntPtr u0 = fnAimeUnit(0);
            fnAimeLed(u0, 1, 0, 1); // Magenta Aime LED (#FF00FF) via AME_LED_MASK_AIME (0x08)
            using (var mmf = MemoryMappedFile.OpenExisting("Local\\AmePulse_v1"))
            using (var acc = mmf.CreateViewAccessor(0, 4096))
            {
                byte br = acc.ReadByte(128), bg = acc.ReadByte(129), bb = acc.ReadByte(130);
                byte ar = acc.ReadByte(158), ag = acc.ReadByte(159), ab = acc.ReadByte(160);
                Assert(br == 0x11 && bg == 0xCC && bb == 0xEE, $"P0-8 Aime LED wiped btn_rgb[0]! got #{br:X2}{bg:X2}{bb:X2}");
                Assert(ar == 0xFF && ag == 0x00 && ab == 0xFF, $"P0-8 Aime LED not written! got #{ar:X2}{ag:X2}{ab:X2}");
            }

            // 3) P0-6: Aime 2-Round State Reset (start -> scan -> valid -> 2nd start MUST clear hasResult!)
            Assert(fnAimeStart(u0, 0) == 1, "P0-6 first AimeUnit_start(ScanOffline) failed");
            fnTrigScan();
            fnExec();
            Assert(fnAimeHasRes(u0) == 1, "P0-6 first scan should yield hasResult==1");
            Assert(fnAimeValid(fnAimeGetRes(u0)) == 1, "P0-6 first scan AimeResult_valid should be 1");
            Assert(fnAimeStart(u0, 0) == 1, "P0-6 second AimeUnit_start(ScanOffline) failed");
            Assert(fnAimeHasRes(u0) == 0, "P0-6 second AimeUnit_start did NOT clear stale hasResult!");

            // 4) P0-5 + P0-3 + P0-4: AmePulseReadEx, AmePulseConfigure, AmePulseStop + Clean Restart
            Assert(fnCfg(1, 1, "", 115200u, "", 115200u) != 0, "P0-4 AmePulseConfigure failed");
            var snap = new NativePulseInput { AimeCard = new byte[24] };
            Assert(fnReadEx(ref snap, 64u, 2u) != 0, "P0-5 AmePulseReadEx(CONSUME_BTN) failed");
            Assert(fnReadEx(ref snap, 64u, 1u) != 0, "P0-5 AmePulseReadEx(CONSUME_TOUCH) failed");
            Assert(fnStop() != 0, "P0-3 AmePulseStop failed");
            using (var mmf = MemoryMappedFile.OpenExisting("Local\\AmePulse_v1"))
            using (var acc = mmf.CreateViewAccessor(0, 4096))
            {
                uint hostPid = acc.ReadUInt32(8);
                Assert(hostPid == 0u, $"P0-3 AmePulseStop did not release SHM host_pid (still {hostPid})");
            }
            Assert(fnReadEx(ref snap, 64u, 3u) != 0, "P0-3 AmePulseReadEx failed to cleanly restart after AmePulseStop");
            using (var mmf = MemoryMappedFile.OpenExisting("Local\\AmePulse_v1"))
            using (var acc = mmf.CreateViewAccessor(0, 4096))
            {
                uint hostPid = acc.ReadUInt32(8);
                Assert(hostPid == (uint)Process.GetCurrentProcess().Id, "P0-3 SHM host_pid not restored after restart");
            }
            fnStop(); // leave clean

            // 5) Concierge Read-Only Legacy Assimilator Proof (temp synthetic dir, 0 bytes modified)
            string tmpDir = Path.Combine(DistDir, "logs", "_concierge_assim_test");
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
            try
            {
                Directory.CreateDirectory(Path.Combine(tmpDir, "Sinmai_Data", "Managed"));
                Directory.CreateDirectory(Path.Combine(tmpDir, "DEVICE"));
                File.WriteAllText(Path.Combine(tmpDir, "Sinmai.exe"), "stub");
                File.WriteAllText(Path.Combine(tmpDir, "Sinmai_Data", "Managed", "Assembly-CSharp.dll"), "stub");
                File.WriteAllText(Path.Combine(tmpDir, "Sinmai_Data", "Managed", "AMDaemon.NET.dll"), "stub");
                File.WriteAllText(Path.Combine(tmpDir, "segatools.ini"),
                    "[dns]\ndefault=legacy.example.net\n[keychip]\nid=A69E-01A88888888\nsubnet=192.168.50.0\n");
                File.WriteAllText(Path.Combine(tmpDir, "DEVICE", "aime.txt"), "12345678901234567890");
                File.WriteAllText(Path.Combine(tmpDir, "sinmod.cfg"), "AdjustOffset=-0.75\n");

                var testCfg = new AmeConfig();
                var ass = ConciergeService.AssimilateLegacy(tmpDir, testCfg);
                Assert(ass.Ok && ass.ImportedItems.Count == 5, $"Concierge Assimilator expected 5 items, got {ass.ImportedItems.Count}");
                Assert(testCfg.Network.Server == "legacy.example.net", "Assimilator server mismatch");
                Assert(testCfg.Network.Keychip == "A69E-01A88888888", "Assimilator keychip mismatch");
                Assert(testCfg.Network.Subnet == "192.168.50.0", "Assimilator subnet mismatch");
                Assert(testCfg.Aime.Cards.Any(c => c.AccessCode == "12345678901234567890"), "Assimilator Aime card mismatch");
                Assert(Math.Abs(testCfg.Timing.AdjustOffsetFrames - (-0.75f)) < 0.001f, "Assimilator offset mismatch");
            }
            finally
            {
                if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
            }

            Console.Write("(IO4-AL + LED-Merge + Aime-2Rnd + PulseStop + Concierge-Assimilator OK) ");
        }

        // --------------------------------------------------------------------
        // TEST 8: Codex Lethal Regressions (All 6 Hard Assertions)
        // --------------------------------------------------------------------
        private static void TestCodexLethalRegressions()
        {
            string kernelDll = Path.Combine(DistDir, "runtime", "ame_kernel.dll");
            IntPtr h = LoadLibraryW(kernelDll);
            Assert(h != IntPtr.Zero, "LoadLibraryW(ame_kernel.dll) failed");

            // 1) P0-2: AimeId_makeInvalid / AimeId_valid + P0-3: Backup_getMaxRecordCount == 64
            uint invId = Bind<FnUint>(h, "AimeId_makeInvalid")();
            var fnAimeIdValid = Bind<FnBoolFromUint>(h, "AimeId_valid");
            Assert(invId == 0xFFFFFFFFu, $"AimeId_makeInvalid expected 0xFFFFFFFF, got 0x{invId:X}");
            Assert(fnAimeIdValid(1u) == 1, "AimeId_valid(1) MUST be 1");
            Assert(fnAimeIdValid(12345678u) == 1, "AimeId_valid(12345678) MUST be 1");
            Assert(fnAimeIdValid(0u) == 0, "AimeId_valid(0) MUST be 0");
            Assert(fnAimeIdValid(0xFFFFFFFFu) == 0, "AimeId_valid(0xFFFFFFFF) MUST be 0");
            Assert(Bind<FnInt>(h, "Backup_getMaxRecordCount")() == 64, "Backup_getMaxRecordCount expected 64");

            // 2) P1-5: 16-byte FeliCa OfflineId full 17-byte round-trip (last byte non-zero preserved!)
            int offSz = Bind<FnInt>(h, "AimeOfflineId_Size_get")();
            Assert(offSz == 17, $"AimeOfflineId_Size_get expected 17, got {offSz}");
            byte[] felicaIn = { 0x01,0x23,0x45,0x67,0x89,0xAB,0xCD,0xEF,0x10,0x20,0x30,0x40,0x50,0x60,0x70,0xFE };
            byte[] offBuf   = new byte[17];
            byte[] felicaOut = new byte[16];
            Bind<FnBytesTransfer>(h, "AimeOfflineId_make_FeliCaId")(felicaIn, 16, offBuf, 17);
            Assert(Bind<FnIntFromBytes>(h, "AimeOfflineId_getType")(offBuf, 17) == 2, "AimeOfflineId_getType expected 2 (FeliCa)");
            Bind<FnBytesTransfer>(h, "AimeOfflineId_getData_feliCaId_get")(offBuf, 17, felicaOut, 16);
            for (int i = 0; i < 16; i++)
                Assert(felicaOut[i] == felicaIn[i], $"FeliCa OfflineId byte[{i}] mismatch: got 0x{felicaOut[i]:X2} expected 0x{felicaIn[i]:X2}");
            string felicaStr = Marshal.PtrToStringUni(Bind<FnPtrFromBytes>(h, "AimeOfflineId_toString")(offBuf, 17));
            Assert(felicaStr == "0123456789ABCDEF10203040506070FE", $"AimeOfflineId_toString(FeliCa) mismatch: '{felicaStr}'");

            // 3) P0-1 + P0-3: Real 4 KiB initial-stack-commit x64 host (online PowerOn + negative Backup failure test!)
            string smallHost = Path.Combine(RootDir, "tests", "bin", "AmeSmallStackHost.exe");
            Assert(File.Exists(smallHost), "Missing 4 KiB stack test host: " + smallHost);
            string failRoot = Path.Combine(DistDir, "logs", "_small_stack_backup_fail_test");
            if (Directory.Exists(failRoot)) Directory.Delete(failRoot, true);
            try
            {
                Directory.CreateDirectory(failRoot);
                // Block saves\ by creating a regular FILE named "saves" so CreateFileW inside saves\ MUST fail!
                File.WriteAllText(Path.Combine(failRoot, "saves"), "blocking_file");
                string tmpOnlineCfg = Path.Combine(failRoot, "ame_online.json");
                File.WriteAllText(tmpOnlineCfg,
                    "{\"network\":{\"mode\":\"online\",\"server\":\"127.0.0.1:1\",\"aimeDb\":\"127.0.0.1\",\"useHttps\":false}}");

                var psi = new ProcessStartInfo(smallHost)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = failRoot
                };
                psi.EnvironmentVariables["AME_TEST_KERNEL_DLL"] = kernelDll;
                psi.EnvironmentVariables["AME_ROOT_DIR"] = failRoot;
                psi.EnvironmentVariables["AME_CONFIG_PATH"] = tmpOnlineCfg;

                using (var p = Process.Start(psi))
                {
                    Assert(p.WaitForExit(10000), "AmeSmallStackHost.exe timed out!");
                    Assert(p.ExitCode == 0, $"AmeSmallStackHost.exe (4 KiB stack commit + backup fail test) exited with 0x{(uint)p.ExitCode:X8}!");
                }
            }
            finally
            {
                if (Directory.Exists(failRoot)) Directory.Delete(failRoot, true);
            }

            // 4) P1-4: ame.json survives a save by the launcher and one by the game, keys neither knows included.
            //    tests/ConfigContractChecks.py compares the keys and defaults of the three readers.
            string cfgPath = Path.Combine(DistDir, "logs", "_cfg_roundtrip_test.json");
            try
            {
                string seed =
                    "{\"schemaVersion\":1,\"cartridgePath\":\"D:\\\\maimai2\\\\Package\"," +
                    "\"network\":{\"mode\":\"offline\",\"server\":\"s.example.net\",\"aimeDb\":\"a.example.net\",\"keychip\":\"A111-11111111111\",\"subnet\":\"192.168.1.0\",\"platformId\":\"ACA2-00\",\"serialNo\":\"ACAE00\",\"region\":1,\"useHttps\":true}," +
                    "\"display\":{\"monitorIndex\":2,\"width\":2160,\"height\":3840,\"singlePlayer\":true,\"singularity\":true,\"exoskeletonV6\":true,\"targetDisplay\":\"\\\\\\\\.\\\\DISPLAY2\",\"selfHealOrient\":3,\"selfHealW\":2160,\"selfHealH\":3840,\"selfHealHz\":120,\"rotateFlip180\":true}," +
                    "\"pulse\":{\"keyboardMatrix\":false,\"polarTouch\":false,\"serialTouchPort\":\"COM7\",\"serialTouchBaud\":9600,\"serialLedPort\":\"COM8\",\"serialLedBaud\":115200,\"customRules\":[{\"label\":\"B1\",\"vid\":4660,\"pid\":22136,\"byteOffset\":2,\"bitMask\":4,\"invert\":true,\"targetKind\":\"btn\",\"targetBit\":0}]}}";
                File.WriteAllText(cfgPath, seed, new UTF8Encoding(false));

                ConfigStore.Save(cfgPath, ConfigStore.LoadChecked(cfgPath));
                AmeRuntime.AmeRuntimeConfig.Load(cfgPath);
                Assert(AmeRuntime.AmeRuntimeConfig.PatchSection("pulse", new Dictionary<string, string> { ["ledSync"] = "false" }), "AmeRuntimeConfig.PatchSection failed");
                Assert(!AmeRuntime.AmeRuntimeConfig.Current.Pulse.LedSync && AmeRuntime.AmeRuntimeConfig.Current.Pulse.SerialTouchPort == "COM7", "the running game does not see its own change");

                string saved = File.ReadAllText(cfgPath, Encoding.UTF8);
                Assert(saved.Contains("\"serialNo\"") && saved.Contains("ACAE00"), "Config lost a key no reader knows");
                var finalCfg = ConfigStore.LoadChecked(cfgPath);
                Assert(!finalCfg.Pulse.LedSync, "The launcher does not see what the game saved");
                Assert(finalCfg.Network.Mode == "offline", $"Config lost network.mode: '{finalCfg.Network.Mode}'");
                Assert(finalCfg.Display.TargetDisplay == @"\\.\DISPLAY2", $"Config lost display.targetDisplay: '{finalCfg.Display.TargetDisplay}'");
                Assert(finalCfg.Display.SelfHealOrient == 3 && finalCfg.Display.SelfHealW == 2160 && finalCfg.Display.SelfHealH == 3840 && finalCfg.Display.SelfHealHz == 120 && finalCfg.Display.RotateFlip180,
                    "Config lost display.selfHeal* fields!");
                Assert(!finalCfg.Pulse.KeyboardMatrix && !finalCfg.Pulse.PolarTouch, "Config lost pulse boolean flags!");
                Assert(finalCfg.Pulse.SerialTouchPort == "COM7" && finalCfg.Pulse.SerialTouchBaud == 9600 && finalCfg.Pulse.SerialLedPort == "COM8",
                    "Config lost pulse serial port/baud!");
                Assert(finalCfg.Pulse.CustomRules.Count == 1 && finalCfg.Pulse.CustomRules[0].Vid == 4660,
                    "Config lost pulse.customRules!");
            }
            finally
            {
                if (File.Exists(cfgPath)) File.Delete(cfgPath);
            }

            // 5) P1-6: Dead PID SHM reclaim test (write real exited PID into Local\AmePulse_v1 host_pid)
            uint deadPid;
            using (var deadProc = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 0") { UseShellExecute = false, CreateNoWindow = true }))
            {
                deadPid = (uint)deadProc.Id;
                deadProc.WaitForExit(5000);
            }
            PulseHost.NotifyGameExited();
            using (var mmf = MemoryMappedFile.CreateOrOpen("Local\\AmePulse_v1", 4096))
            using (var acc = mmf.CreateViewAccessor(0, 4096))
            {
                acc.Write(8, deadPid);
                PulseHost.SampleLive(false);
                uint reclaimedPid = acc.ReadUInt32(8);
                Assert(reclaimedPid == (uint)Process.GetCurrentProcess().Id,
                    $"P1-6 PulseHost did NOT reclaim SHM from dead PID {deadPid} (host_pid still {reclaimedPid})!");
            }
            Bind<FnPulseStop>(h, "AmePulseStop")();

            Console.Write("(4KiB-Stack + AimeId + FeliCa17 + BackupFail + ConfigRT + DeadPID OK) ");
        }

        // --------------------------------------------------------------------
        // TEST 9: JVS id width (P1-01) + one RequestState per Backup request (P1-02)
        // --------------------------------------------------------------------
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void FnVoidFromByte(byte b);

        private static void TestJvsWidthAndBackupRequests()
        {
            // Stock AMDaemon.NET binds "amdaemon_api", so the kernel is loaded under that name beside a copy of the
            // stock assembly. Outside Sinmai.exe the kernel's attach path is inert, so this second instance is isolated.
            string probeDir = Path.Combine(Path.GetDirectoryName(typeof(Program).Assembly.Location), "jvs-probe");
            Directory.CreateDirectory(probeDir);
            string asDaemon = Path.Combine(probeDir, "amdaemon_api.dll");
            string daemonNet = Path.Combine(probeDir, "AMDaemon.NET.dll");
            File.Copy(Path.Combine(DistDir, "runtime", "ame_kernel.dll"), asDaemon, true);
            File.Copy(Path.Combine(ReferenceSdez, "Sinmai_Data", "Managed", "AMDaemon.NET.dll"), daemonNet, true);
            IntPtr hd = LoadLibraryW(asDaemon);
            Assert(hd != IntPtr.Zero, "LoadLibraryW(ame_kernel as amdaemon_api.dll) failed");

            // P1-01: the real amdaemon_api reports 24; AMDaemon.NET then accepts ids of up to 23 characters.
            Assert(Bind<FnInt>(hd, "InputId_MaxSize_get")() == 24, "InputId_MaxSize_get must return 24");
            Assert(Bind<FnInt>(hd, "OutputId_MaxSize_get")() == 24, "OutputId_MaxSize_get must return 24");
            Assembly amd = Assembly.LoadFrom(daemonNet);
            foreach (string typeName in new[] { "AMDaemon.InputId", "AMDaemon.OutputId" })
            {
                Type t = amd.GetType(typeName, true);
                string Make(string id)
                {
                    try { Activator.CreateInstance(t, id); return "ok"; }
                    catch (TargetInvocationException e) { return e.InnerException.GetType().Name; }
                }
                Assert(Make("button_01") == "ok", $"{typeName}(\"button_01\") was rejected");
                Assert(Make(new string('x', 23)) == "ok", $"{typeName} rejected a 23-character id");
                Assert(Make(new string('x', 24)) == "ArgumentException", $"{typeName} accepted a 24-character id");
            }

            // P1-02: each save request owns its state, so a later request never rewrites an earlier result.
            // A save is made to fail by holding its record file open with FileShare.None.
            var fnSetup = Bind<FnBackupSetup>(hd, "Backup_setupRecords");
            var fnSave = Bind<FnBackupSave>(hd, "Backup_saveRecord");
            var fnSaveAll = Bind<FnPtr>(hd, "Backup_saveAllRecords");
            var fnDone = Bind<FnBoolFromPtr>(hd, "RequestState_isDone");
            var fnOk = Bind<FnBoolFromPtr>(hd, "RequestState_isSucceeded");
            var fnAsync = Bind<FnVoidFromByte>(hd, "Backup_setAsync");
            var fnExec = Bind<FnVoid>(hd, "Core_execute");
            string St(IntPtr r) => $"({fnDone(r)},{fnOk(r)})";
            // saves are committed by Core_execute (the game's frame), so waiting means ticking frames
            void Wait(IntPtr r) { for (int i = 0; i < 2000 && fnDone(r) == 0; i++) { fnExec(); Thread.Sleep(1); } }
            IntPtr WhileLocked(string file, Func<IntPtr> issue)
            {
                using (File.Open(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    IntPtr r = issue();
                    Wait(r);
                    return r;
                }
            }

            const string gameId = "SDEZ_REQTEST";
            string saves = Path.Combine(DistDir, "saves");
            string rec0 = Path.Combine(saves, gameId + "_rec0.bin"), rec1 = Path.Combine(saves, gameId + "_rec1.bin");
            byte[] a = new byte[16], b = new byte[16];
            GCHandle pa = GCHandle.Alloc(a, GCHandleType.Pinned), pb = GCHandle.Alloc(b, GCHandleType.Pinned);
            try
            {
                Directory.CreateDirectory(saves);
                fnSetup(new[] {
                    new NativeBackupRecord { Address = pa.AddrOfPinnedObject(), Size = (UIntPtr)a.Length, Device = 1 },
                    new NativeBackupRecord { Address = pb.AddrOfPinnedObject(), Size = (UIntPtr)b.Length, Device = 1 } }, 2, gameId);
                fnAsync(1);

                IntPtr failed = WhileLocked(rec0, () => fnSave(0));
                IntPtr ok = fnSave(0); Wait(ok);
                Assert(failed != ok, "fail -> success: both requests returned the same RequestState");
                Assert(St(failed) == "(1,0)" && St(ok) == "(1,1)", $"fail -> success: {St(failed)} {St(ok)}, want (1,0) (1,1)");

                IntPtr ok2 = fnSave(0); Wait(ok2);
                IntPtr failed2 = WhileLocked(rec0, () => fnSave(0));
                Assert(St(ok2) == "(1,1)" && St(failed2) == "(1,0)", $"success -> fail: {St(ok2)} {St(failed2)}, want (1,1) (1,0)");

                a[0] = 0x41; IntPtr first = fnSave(0);
                a[0] = 0x42; IntPtr second = fnSave(0);
                Wait(first); Wait(second);
                Assert(first != second && St(first) == "(1,1)" && St(second) == "(1,1)", $"same slot twice: {St(first)} {St(second)}");
                Assert(File.ReadAllBytes(rec0)[0] == 0x42, "same slot twice: the record file does not hold the later snapshot");

                // The snapshot is the buffer at Core_execute, not at Backup_saveRecord: AMDaemon.NET writes the
                // managed record into the buffer (SyncToBuffer) between the two, in Core.PreExecute.
                a[0] = 0x10; IntPtr late = fnSave(0);
                a[0] = 0x55; // what PreExecute's SyncToBuffer would write before the native Core_execute
                Wait(late);
                Assert(St(late) == "(1,1)" && File.ReadAllBytes(rec0)[0] == 0x55,
                    $"save snapshot taken at request time, not at Core_execute: {St(late)} byte0=0x{File.ReadAllBytes(rec0)[0]:X2}");

                IntPtr bad, good;
                using (File.Open(rec1, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    bad = fnSave(1); good = fnSave(0);
                    Wait(bad); Wait(good);
                }
                Assert(St(bad) == "(1,0)" && St(good) == "(1,1)", $"overlapping requests: failing {St(bad)}, clean {St(good)}");

                IntPtr batchBad = WhileLocked(rec1, () => fnSaveAll());
                IntPtr batchOk = fnSaveAll(); Wait(batchOk);
                Assert(batchBad != batchOk && St(batchBad) == "(1,0)" && St(batchOk) == "(1,1)",
                    $"SaveAllRecords: failing batch {St(batchBad)}, later batch {St(batchOk)}");

                fnAsync(0);
                IntPtr syncOk = fnSave(0); fnExec();
                IntPtr syncBad;
                using (File.Open(rec0, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) { syncBad = fnSave(0); fnExec(); }
                Assert(syncOk != syncBad && St(syncOk) == "(1,1)" && St(syncBad) == "(1,0)", $"sync mode: {St(syncOk)} {St(syncBad)}");
            }
            finally
            {
                fnAsync(1);
                pa.Free(); pb.Free();
                foreach (string f in new[] { rec0, rec1 }) if (File.Exists(f)) File.Delete(f);
            }
            Console.Write("(InputId/OutputId 24 -> 23 chars + 6 Backup request-state scenarios OK) ");
        }
    }
}
