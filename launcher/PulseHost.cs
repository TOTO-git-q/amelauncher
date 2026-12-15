using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.IO.Ports;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;

namespace AmeLauncher
{
    [DataContract]
    public sealed class PulseDeviceDto
    {
        [DataMember(Name = "vid")]       public string Vid { get; set; } = "";
        [DataMember(Name = "pid")]       public string Pid { get; set; } = "";
        [DataMember(Name = "vidNum")]    public int VidNum { get; set; }
        [DataMember(Name = "pidNum")]    public int PidNum { get; set; }
        [DataMember(Name = "usagePage")] public int UsagePage { get; set; }
        [DataMember(Name = "usage")]     public int Usage { get; set; }
        [DataMember(Name = "inLen")]     public int InLen { get; set; }
        [DataMember(Name = "outLen")]    public int OutLen { get; set; }
        [DataMember(Name = "busKind")]   public string BusKind { get; set; } = "HID";
        [DataMember(Name = "hasLed")]    public bool HasLed { get; set; }
        [DataMember(Name = "open")]      public bool Open { get; set; }
        [DataMember(Name = "name")]      public string Name { get; set; } = "";
    }

    [DataContract]
    public sealed class PulseLiveDto
    {
        [DataMember(Name = "touchLo")]     public uint TouchLo { get; set; }
        [DataMember(Name = "touchHi")]     public uint TouchHi { get; set; }
        [DataMember(Name = "btnMask")]     public uint BtnMask { get; set; }
        [DataMember(Name = "activeBuses")] public uint ActiveBuses { get; set; }
        [DataMember(Name = "seq")]         public uint Seq { get; set; }
        [DataMember(Name = "btnRgb")]      public string[] BtnRgb { get; set; } = new string[8];
        [DataMember(Name = "comPorts")]    public string[] ComPorts { get; set; } = Array.Empty<string>();
        [DataMember(Name = "devices")]     public List<PulseDeviceDto> Devices { get; set; } = new List<PulseDeviceDto>();
    }

    [DataContract]
    public sealed class PulseLearnResultDto
    {
        [DataMember(Name = "ok")]         public bool Ok { get; set; }
        [DataMember(Name = "message")]    public string Message { get; set; } = "";
        [DataMember(Name = "byteOffset")] public int ByteOffset { get; set; }
        [DataMember(Name = "bitMask")]    public int BitMask { get; set; }
        [DataMember(Name = "invert")]     public bool Invert { get; set; }
        [DataMember(Name = "rawHex")]     public string RawHex { get; set; } = "";
    }

    /// <summary>
    /// Direct managed host into ame_kernel.dll's AME_PULSE engine + Local\AmePulse_v1 Shared Memory.
    /// Zero vendor DLLs; powers the Live 34-Zone Ring Radar, Test-Pulse Injector, and Auto-Learn Any Controller Wizard.
    /// </summary>
    public static class PulseHost
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct NativeBitRule
        {
            public ushort Vid;
            public ushort Pid;
            public byte ByteOffset;
            public byte BitMask;
            public byte Invert;
            public byte TargetKind;
            public byte TargetBit;
            public byte R0, R1, R2;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct NativeDeviceInfo
        {
            public ushort Vid;
            public ushort Pid;
            public ushort UsagePage;
            public ushort Usage;
            public ushort InLen;
            public ushort OutLen;
            public uint BusKind;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)]  public byte[] Name;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public byte[] Path;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct NativePulseInput
        {
            public ulong TouchMask;
            public uint BtnMask;
            public uint ActiveBuses;
            public ulong LastEdgeQpc;
            public uint Seq;
            public uint AimeSeq;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 24)] public byte[] AimeCard;
            public uint R0, R1;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int EnumDevicesDelegate(IntPtr outBuf, int maxCount);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CaptureRawDelegate(ushort vid, ushort pid, ushort usagePage, byte[] outReport, int maxLen, int timeoutMs);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetCustomRulesDelegate(IntPtr rules, int count);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int PulseReadDelegate(ref NativePulseInput input, uint cbSize);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int PulseStopDelegate();

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int PulseConfigureDelegate(
            int keyboardEnabled, int polarEnabled,
            [MarshalAs(UnmanagedType.LPStr)] string serialTouchPort, uint serialTouchBaud,
            [MarshalAs(UnmanagedType.LPStr)] string serialLedPort, uint serialLedBaud);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string path);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
        private static extern IntPtr GetProcAddress(IntPtr mod, string name);

        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        private static bool IsProcessAlive(uint pid)
        {
            if (pid == 0u) return false;
            IntPtr h = OpenProcess(0x1000u /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
            if (h == IntPtr.Zero)
            {
                // ERROR_ACCESS_DENIED (5) means the process exists at a higher privilege; otherwise it's gone
                return Marshal.GetLastWin32Error() == 5;
            }
            try
            {
                return GetExitCodeProcess(h, out uint code) && code == 259u /* STILL_ACTIVE */;
            }
            finally
            {
                CloseHandle(h);
            }
        }

        private static readonly uint _selfPid = (uint)Process.GetCurrentProcess().Id;
        private static volatile bool _gameRunning;
        private static bool _loaded;
        private static EnumDevicesDelegate _enumDevices;
        private static CaptureRawDelegate _captureRaw;
        private static SetCustomRulesDelegate _setRules;
        private static PulseReadDelegate _pulseRead;
        private static PulseStopDelegate _pulseStop;
        private static PulseConfigureDelegate _pulseConfigure;
        private static MemoryMappedFile _shm;
        private static MemoryMappedViewAccessor _shmView;
        private static byte[] _learnBaseline;
        private static int _learnBaselineLen;

        private static void EnsureLoaded()
        {
            if (!_loaded)
            {
                _loaded = true;
                try
                {
                    string dll = Path.Combine(LauncherPaths.RuntimeDir, "ame_kernel.dll");
                    if (File.Exists(dll))
                    {
                        IntPtr h = LoadLibraryW(dll);
                        if (h != IntPtr.Zero)
                        {
                            IntPtr p1 = GetProcAddress(h, "AmePulseEnumDevices");
                            IntPtr p2 = GetProcAddress(h, "AmePulseCaptureRaw");
                            IntPtr p3 = GetProcAddress(h, "AmePulseSetCustomRules");
                            IntPtr p4 = GetProcAddress(h, "AmePulseRead");
                            IntPtr p5 = GetProcAddress(h, "AmePulseStop");
                            IntPtr p6 = GetProcAddress(h, "AmePulseConfigure");
                            if (p1 != IntPtr.Zero) _enumDevices    = (EnumDevicesDelegate)Marshal.GetDelegateForFunctionPointer(p1, typeof(EnumDevicesDelegate));
                            if (p2 != IntPtr.Zero) _captureRaw     = (CaptureRawDelegate)Marshal.GetDelegateForFunctionPointer(p2, typeof(CaptureRawDelegate));
                            if (p3 != IntPtr.Zero) _setRules       = (SetCustomRulesDelegate)Marshal.GetDelegateForFunctionPointer(p3, typeof(SetCustomRulesDelegate));
                            if (p4 != IntPtr.Zero) _pulseRead      = (PulseReadDelegate)Marshal.GetDelegateForFunctionPointer(p4, typeof(PulseReadDelegate));
                            if (p5 != IntPtr.Zero) _pulseStop      = (PulseStopDelegate)Marshal.GetDelegateForFunctionPointer(p5, typeof(PulseStopDelegate));
                            if (p6 != IntPtr.Zero) _pulseConfigure = (PulseConfigureDelegate)Marshal.GetDelegateForFunctionPointer(p6, typeof(PulseConfigureDelegate));
                        }
                    }
                }
                catch { }
            }

            if (_shmView == null)
            {
                try
                {
                    _shm = MemoryMappedFile.CreateOrOpen("Local\\AmePulse_v1", 4096);
                    _shmView = _shm.CreateViewAccessor(0, 4096);
                    uint magic = _shmView.ReadUInt32(0);
                    if (magic != 0x50454D41u)
                    {
                        _shmView.Write(0, 0x50454D41u); // "AMEP"
                        _shmView.Write(4, 1u);          // version 1
                    }
                }
                catch { }
            }
        }

        /// <summary>
        /// Cleanly stops the launcher's in-process AME_PULSE worker thread and closes all HID/COM handles
        /// BEFORE spawning Sinmai.exe, guaranteeing zero cross-process handle contention on COM ports or exclusive HID devices.
        /// </summary>
        public static void ReleaseHardwareForGame()
        {
            _gameRunning = true;
            try
            {
                if (_loaded && _pulseStop != null)
                    _pulseStop();
            }
            catch { }
        }

        /// <summary>
        /// Re-enables direct hardware probing in the launcher's PULSE radar after Sinmai.exe exits.
        /// </summary>
        public static void NotifyGameExited()
        {
            _gameRunning = false;
        }

        public static void SyncRulesToKernel(AmePulseConfig pulseCfg)
        {
            EnsureLoaded();
            if (pulseCfg != null && _pulseConfigure != null)
            {
                try
                {
                    _pulseConfigure(
                        pulseCfg.KeyboardMatrix ? 1 : 0,
                        pulseCfg.PolarTouch ? 1 : 0,
                        pulseCfg.SerialTouchPort ?? "",
                        (uint)(pulseCfg.SerialTouchBaud > 0 ? pulseCfg.SerialTouchBaud : 115200),
                        pulseCfg.SerialLedPort ?? "",
                        (uint)(pulseCfg.SerialLedBaud > 0 ? pulseCfg.SerialLedBaud : 115200));
                }
                catch { }
            }
            if (_setRules == null) return;
            var list = pulseCfg?.CustomRules;
            if (list == null || list.Count == 0)
            {
                _setRules(IntPtr.Zero, 0);
                return;
            }
            int sz = Marshal.SizeOf(typeof(NativeBitRule));
            IntPtr mem = Marshal.AllocHGlobal(sz * list.Count);
            try
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var r = list[i];
                    var nr = new NativeBitRule
                    {
                        Vid = (ushort)r.Vid,
                        Pid = (ushort)r.Pid,
                        ByteOffset = (byte)r.ByteOffset,
                        BitMask = (byte)r.BitMask,
                        Invert = (byte)(r.Invert ? 1 : 0),
                        TargetKind = (byte)(string.Equals(r.TargetKind, "touch", StringComparison.OrdinalIgnoreCase) ? 1 : 0),
                        TargetBit = (byte)r.TargetBit
                    };
                    Marshal.StructureToPtr(nr, IntPtr.Add(mem, i * sz), false);
                }
                _setRules(mem, list.Count);
            }
            finally
            {
                Marshal.FreeHGlobal(mem);
            }
        }

        public static List<PulseDeviceDto> EnumerateDevices()
        {
            EnsureLoaded();
            var result = new List<PulseDeviceDto>();
            if (_enumDevices == null) return result;

            const int max = 32;
            int sz = Marshal.SizeOf(typeof(NativeDeviceInfo));
            IntPtr mem = Marshal.AllocHGlobal(sz * max);
            try
            {
                int n = _enumDevices(mem, max);
                for (int i = 0; i < n; i++)
                {
                    var info = (NativeDeviceInfo)Marshal.PtrToStructure(IntPtr.Add(mem, i * sz), typeof(NativeDeviceInfo));
                    string kind = info.BusKind == 1 ? (info.Vid==0x0e8f && info.Pid==0x1224 ? "Maimoller" : "ADX")
                                : info.BusKind == 2 ? "SEGA IO4"
                                : info.BusKind == 3 ? "CUSTOM MANIFOLD"
                                : "USB HID";
                    result.Add(new PulseDeviceDto
                    {
                        Vid = $"0x{info.Vid:X4}",
                        Pid = $"0x{info.Pid:X4}",
                        VidNum = info.Vid,
                        PidNum = info.Pid,
                        UsagePage = info.UsagePage,
                        Usage = info.Usage,
                        InLen = info.InLen,
                        OutLen = info.OutLen,
                        BusKind = kind,
                        Open = (info.Flags & 1u) != 0,
                        HasLed = (info.Flags & 2u) != 0,
                        Name = DecodeAsciiZ(info.Name)
                    });
                }
            }
            catch { }
            finally
            {
                Marshal.FreeHGlobal(mem);
            }
            return result;
        }

        public static string SummarizeConnectedBuses(out int controllerCount)
        {
            var devs = EnumerateDevices();
            controllerCount = devs.Count(d => d.BusKind != "USB HID");
            var adx = devs.FirstOrDefault(d => d.BusKind == "Maimoller") ?? devs.FirstOrDefault(d => d.BusKind == "ADX");
            if (adx != null) return adx.BusKind;
            var io4 = devs.FirstOrDefault(d => d.BusKind == "SEGA IO4");
            if (io4 != null) return "SEGA IO4 HID";
            var custom = devs.FirstOrDefault(d => d.BusKind == "CUSTOM MANIFOLD");
            if (custom != null) return "CUSTOM HID";
            return "UNIVERSAL PULSE";
        }

        public static PulseLiveDto SampleLive(bool includeDevices)
        {
            EnsureLoaded();
            var dto = new PulseLiveDto();
            for (int i = 0; i < 8; i++) dto.BtnRgb[i] = "#1B1530";

            ulong touch = 0;
            uint btn = 0;
            uint buses = 0;
            uint seq = 0;

            uint shmHostPid = 0;
            if (_shmView != null)
            {
                try { shmHostPid = _shmView.ReadUInt32(8); } catch { }
            }
            bool remoteOwnerAlive = false;
            if (!_gameRunning && shmHostPid != 0u && shmHostPid != _selfPid)
            {
                remoteOwnerAlive = IsProcessAlive(shmHostPid);
                if (!remoteOwnerAlive && _shmView != null)
                {
                    // Stale dead PID (e.g. Sinmai.exe exited without calling AmePulseStop) -> reclaim SHM ownership cleanly!
                    try { _shmView.Write(8, 0u); } catch { }
                    shmHostPid = 0u;
                }
            }
            bool remoteGameOwnsBus = _gameRunning || remoteOwnerAlive;

            // When Sinmai.exe owns the hardware bus, NEVER call _pulseRead (which would open COM/HID handles in-process).
            // Instead, passively mirror zero-copy SHM live_in (offset 64) + live_out (offset 128)!
            if (!remoteGameOwnsBus && _pulseRead != null)
            {
                var input = new NativePulseInput { AimeCard = new byte[24] };
                if (_pulseRead(ref input, 64u) != 0)
                {
                    touch = input.TouchMask;
                    btn   = input.BtnMask;
                    buses = input.ActiveBuses;
                    seq   = input.Seq;
                }
            }

            if (_shmView != null)
            {
                try
                {
                    // Also read live_out RGB (offset 128) so game's button lights mirror onto the SVG ring!
                    for (int i = 0; i < 8; i++)
                    {
                        byte r = _shmView.ReadByte(128 + i * 3 + 0);
                        byte g = _shmView.ReadByte(128 + i * 3 + 1);
                        byte b = _shmView.ReadByte(128 + i * 3 + 2);
                        if (r != 0 || g != 0 || b != 0)
                            dto.BtnRgb[i] = $"#{r:X2}{g:X2}{b:X2}";
                    }
                    // Merge live_in from SHM if game process is actively driving it
                    ulong shmTouch = _shmView.ReadUInt64(64);
                    uint shmBtn    = _shmView.ReadUInt32(72);
                    uint shmBuses  = _shmView.ReadUInt32(76);
                    uint shmSeq    = _shmView.ReadUInt32(88);
                    touch |= shmTouch;
                    btn   |= shmBtn;
                    buses |= shmBuses;
                    if (remoteGameOwnsBus) seq = shmSeq;
                }
                catch { }
            }

            dto.TouchLo = (uint)(touch & 0xFFFFFFFFUL);
            dto.TouchHi = (uint)((touch >> 32) & 0x3UL);
            dto.BtnMask = btn;
            dto.ActiveBuses = buses;
            dto.Seq = seq;

            if (includeDevices)
            {
                dto.Devices = EnumerateDevices();
                try { dto.ComPorts = SerialPort.GetPortNames().OrderBy(s => s).ToArray(); }
                catch { dto.ComPorts = Array.Empty<string>(); }
            }
            return dto;
        }

        /// <summary>
        /// Injects a live zero-copy button/touch state into Local\AmePulse_v1 Shared Memory
        /// (works both standalone in the PULSE radar and live while SDEZ is running!).
        /// </summary>
        public static void InjectExternalPulse(ulong touchMask, uint btnMask)
        {
            EnsureLoaded();
            if (_shmView == null) return;
            try
            {
                // External injection slot starts at offset 192 in AmePulseShm
                _shmView.Write(192, touchMask);
                _shmView.Write(200, btnMask);
                uint seq = _shmView.ReadUInt32(204) + 1;
                _shmView.Write(204, seq);
                _shmView.Write(208, GetTickCount64()); // ext_heartbeat_ms
            }
            catch { }
        }

        public static bool InjectAimeCardTap(string accessCode20)
        {
            if (string.IsNullOrWhiteSpace(accessCode20)) return false;
            string clean = accessCode20.Trim();
            if (clean.Length < 16 || clean.Length > 23) return false;
            EnsureLoaded();
            if (_shmView == null) return false;
            try
            {
                byte[] raw = new byte[24];
                byte[] ascii = Encoding.ASCII.GetBytes(clean);
                Array.Copy(ascii, raw, Math.Min(ascii.Length, 23));
                _shmView.WriteArray(216, raw, 0, 24);
                uint seq = _shmView.ReadUInt32(240) + 1;
                if (seq == 0) seq = 1;
                _shmView.Write(240, seq);
                _shmView.Write(208, GetTickCount64());
                return true;
            }
            catch { return false; }
        }

        public static PulseLearnResultDto CaptureBaseline(int vid, int pid, int usagePage)
        {
            if (_gameRunning)
                return new PulseLearnResultDto { Ok = false, Message = "Close SDEZ before capturing raw HID packets." };
            EnsureLoaded();
            if (_captureRaw == null)
                return new PulseLearnResultDto { Ok = false, Message = "ame_kernel.dll unavailable." };

            byte[] buf = new byte[64];
            int n = _captureRaw((ushort)vid, (ushort)pid, (ushort)usagePage, buf, buf.Length, 1200);
            if (n <= 0)
                return new PulseLearnResultDto { Ok = false, Message = "No HID report received (release all buttons or touch controller once)." };

            _learnBaseline = buf;
            _learnBaselineLen = n;
            return new PulseLearnResultDto
            {
                Ok = true,
                Message = $"Baseline captured ({n} bytes). Now HOLD the target button and click DETECT BIT.",
                RawHex = BitConverter.ToString(buf, 0, Math.Min(n, 16))
            };
        }

        public static PulseLearnResultDto DetectChangedBit(int vid, int pid, int usagePage)
        {
            if (_gameRunning)
                return new PulseLearnResultDto { Ok = false, Message = "Close SDEZ before detecting HID bits." };
            EnsureLoaded();
            if (_captureRaw == null)
                return new PulseLearnResultDto { Ok = false, Message = "ame_kernel.dll unavailable." };
            if (_learnBaseline == null || _learnBaselineLen <= 0)
                return new PulseLearnResultDto { Ok = false, Message = "Capture baseline first!" };

            byte[] buf = new byte[64];
            int n = _captureRaw((ushort)vid, (ushort)pid, (ushort)usagePage, buf, buf.Length, 1800);
            if (n <= 0)
                return new PulseLearnResultDto { Ok = false, Message = "No HID report received while button held." };

            int len = Math.Min(n, _learnBaselineLen);
            for (int i = 1; i < len; i++) // skip byte 0 (ReportID) first
            {
                byte diff = (byte)(buf[i] ^ _learnBaseline[i]);
                if (diff == 0) continue;
                // Find lowest set bit in diff
                byte bit = (byte)(diff & (byte)(-diff));
                bool activeLow = (buf[i] & bit) == 0;
                return new PulseLearnResultDto
                {
                    Ok = true,
                    ByteOffset = i,
                    BitMask = bit,
                    Invert = activeLow,
                    RawHex = BitConverter.ToString(buf, 0, Math.Min(n, 16)),
                    Message = $"Locked! byte[{i}] & 0x{bit:X2} ({(activeLow ? "active-low" : "active-high")})"
                };
            }
            return new PulseLearnResultDto
            {
                Ok = false,
                RawHex = BitConverter.ToString(buf, 0, Math.Min(n, 16)),
                Message = "Report matched baseline identically — hold the button while clicking DETECT."
            };
        }

        private static string DecodeAsciiZ(byte[] bytes)
        {
            if (bytes == null) return "";
            int n = 0;
            while (n < bytes.Length && bytes[n] != 0) n++;
            return Encoding.ASCII.GetString(bytes, 0, n);
        }
    }
}
