using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Windows.Forms;

namespace AmeLauncher
{
    [DataContract]
    public sealed class MonitorInfoDto
    {
        [DataMember(Name = "index")]       public int Index { get; set; }
        [DataMember(Name = "deviceName")]  public string DeviceName { get; set; }
        [DataMember(Name = "left")]        public int Left { get; set; }
        [DataMember(Name = "top")]         public int Top { get; set; }
        [DataMember(Name = "width")]       public int Width { get; set; }
        [DataMember(Name = "height")]      public int Height { get; set; }
        [DataMember(Name = "hz")]          public int Hz { get; set; }
        [DataMember(Name = "orientation")] public int Orientation { get; set; }
        [DataMember(Name = "isPortrait")]  public bool IsPortrait { get; set; }
        [DataMember(Name = "primary")]     public bool Primary { get; set; }
    }

    [DataContract]
    public sealed class CartridgeInfoDto
    {
        [DataMember(Name = "valid")]            public bool Valid { get; set; }
        [DataMember(Name = "packagePath")]      public string PackagePath { get; set; } = "";
        [DataMember(Name = "displayName")]      public string DisplayName { get; set; } = "";
        [DataMember(Name = "optionPackCount")]  public int OptionPackCount { get; set; }
        [DataMember(Name = "hasLegacyClutter")] public bool HasLegacyClutter { get; set; }
        [DataMember(Name = "legacyItems")]      public List<string> LegacyItems { get; set; } = new List<string>();
        [DataMember(Name = "hasLocalAssets")]   public bool HasLocalAssets { get; set; }
        [DataMember(Name = "error")]            public string Error { get; set; } = "";
    }

    [DataContract]
    public sealed class TopologySnapshotDto
    {
        internal AudioEndpoint.AudioOutputInfo Output { get; set; }
        [DataMember(Name = "monitors")]          public List<MonitorInfoDto> Monitors { get; set; } = new List<MonitorInfoDto>();
        [DataMember(Name = "audioDevice")]       public string AudioDevice { get; set; } = "Default Audio";
        [DataMember(Name = "audioIsBluetooth")]  public bool AudioIsBluetooth { get; set; }
        [DataMember(Name = "pulseSummary")]      public string PulseSummary { get; set; } = "UNIVERSAL PULSE";
        [DataMember(Name = "pulseControllers")]  public int PulseControllers { get; set; }
        [DataMember(Name = "kernelReady")]       public bool KernelReady { get; set; }
        [DataMember(Name = "assetsVaultReady")]  public bool AssetsVaultReady { get; set; }
    }

    public static class TopologyProbe
    {
        private const int ENUM_CURRENT_SETTINGS = -1;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODEW
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public ushort dmSpecVersion;
            public ushort dmDriverVersion;
            public ushort dmSize;
            public ushort dmDriverExtra;
            public uint dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public uint dmDisplayOrientation;
            public uint dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel;
            public uint dmPelsWidth;
            public uint dmPelsHeight;
            public uint dmDisplayFlags;
            public uint dmDisplayFrequency;
            public uint dmICMMethod;
            public uint dmICMIntent;
            public uint dmMediaType;
            public uint dmDitherType;
            public uint dmReserved1;
            public uint dmReserved2;
            public uint dmPanningWidth;
            public uint dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettingsW(string lpszDeviceName, int iModeNum, ref DEVMODEW lpDevMode);

        public static MonitorInfoDto Pick(AmeDisplay d,TopologySnapshotDto topo)
        {
            if (topo?.Monitors == null || (d.MonitorIndex<=0 && string.IsNullOrEmpty(d.TargetDisplay))) return null;
            return topo.Monitors.FirstOrDefault(m=>!string.IsNullOrEmpty(d.TargetDisplay) && string.Equals(m.DeviceName,d.TargetDisplay,StringComparison.OrdinalIgnoreCase))
                ?? topo.Monitors.FirstOrDefault(m=>m.IsPortrait)
                ?? topo.Monitors.FirstOrDefault(m=>m.Index==d.MonitorIndex)
                ?? topo.Monitors.FirstOrDefault(m=>m.Primary) ?? topo.Monitors.FirstOrDefault();
        }

        public static MonitorInfoDto PickSecond(AmeDisplay d, TopologySnapshotDto topo, MonitorInfoDto primary)
        {
            if (!d.DualSide || topo?.Monitors == null || primary == null) return null;
            string wanted = (d.SecondDisplay ?? "").Trim();
            if (string.Equals(wanted, "same", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(wanted, "none", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(wanted, "single", StringComparison.OrdinalIgnoreCase)) return null;
            var others = topo.Monitors.Where(m => !string.Equals(m.DeviceName, primary.DeviceName, StringComparison.OrdinalIgnoreCase)).ToList();
            if (others.Count == 0) return null;
            if (!string.IsNullOrEmpty(wanted))
                return others.FirstOrDefault(m => string.Equals(m.DeviceName, wanted, StringComparison.OrdinalIgnoreCase));
            if (d.SecondMonitorIndex > 0)
                return others.FirstOrDefault(m => m.Index == d.SecondMonitorIndex);
            return others.FirstOrDefault(m => m.IsPortrait)
                ?? others.OrderByDescending(m => (long)m.Width * m.Height).FirstOrDefault();
        }

        /// <summary>The screen "automatic" stands for: a portrait one, else a second one, else the only one.</summary>
        internal static MonitorInfoDto Best(TopologySnapshotDto topo) =>
            topo?.Monitors.FirstOrDefault(m=>m.IsPortrait) ?? topo?.Monitors.FirstOrDefault(m=>!m.Primary) ?? topo?.Monitors.FirstOrDefault();

        /// <summary>How a launch now would put the picture on screen: native, waitable, vblank, scanline or singularity.</summary>
        internal static string Plan(AmeDisplay d,TopologySnapshotDto topo) => SessionPacer(d,Pick(d,topo));

        // Resolve the user's choice before substituting a fallback monitor.
        // A stale screen name must never rotate another panel at the same index.
        private static string SessionPacer(AmeDisplay d,MonitorInfoDto monitor)
        {
            if (!d.ExoskeletonV6 || string.Equals(d.Pacer,"native",StringComparison.OrdinalIgnoreCase))
                return "native";
            if (monitor==null || string.Equals(d.Pacer,"waitable",StringComparison.OrdinalIgnoreCase))
                return "waitable";
            if (string.Equals(d.Pacer,"vblank",StringComparison.OrdinalIgnoreCase))
                return "vblank";
            if (string.Equals(d.Pacer,"scanline",StringComparison.OrdinalIgnoreCase))
                return "scanline";
            bool requested=string.Equals(d.Pacer,"singularity",StringComparison.OrdinalIgnoreCase);
            if (!d.Singularity || (!requested && !string.IsNullOrWhiteSpace(d.Pacer))) return "waitable";
            bool named=!string.IsNullOrWhiteSpace(d.TargetDisplay);
            bool same=named ? string.Equals(monitor.DeviceName,d.TargetDisplay,StringComparison.OrdinalIgnoreCase)
                            : d.MonitorIndex>0 && d.MonitorIndex==monitor.Index;
            bool portrait=monitor.IsPortrait && monitor.Width>0 && monitor.Height>monitor.Width;
            bool sixty=monitor.Hz==59 || monitor.Hz==60;
            if (!same || !portrait || string.IsNullOrWhiteSpace(monitor.DeviceName) ||
                (monitor.Orientation!=1 && monitor.Orientation!=3)) return "waitable";
            return sixty || (requested && monitor.Hz>0) ? "singularity" : "waitable";
        }

        public static string GameArguments(AmeDisplay d,TopologySnapshotDto topo)
        {
            var monitor = Pick(d,topo);
            d.Pacer=SessionPacer(d,monitor);
            d.Singularity=d.Pacer=="singularity";
            d.RotateFlip180=d.Singularity && monitor.Orientation==3;
            if (monitor==null)
            {
                // No managed display. Never let a stale portal request rotate
                // whatever monitor Windows picks for a regular window.
                d.MonitorIndex=0;
                d.TargetDisplay="";
                d.SelfHealW=d.SelfHealH=d.SelfHealHz=d.SelfHealOrient=0;
                return "-screen-fullscreen 0";
            }
            // Unity always renders at the original portrait dimensions.
            // Only the final presentation surface can use the panel's native axis.
            if (d.Singularity)
            {
                bool sixty = monitor.Hz == 59 || monitor.Hz == 60;
                bool automatic = !d.SingularityTearing.HasValue;
                d.SingularityTearing = d.SingularityTearing ?? sixty;
                d.SingularityQueueAhead = sixty && d.SingularityTearing == true &&
                    (d.SingularityQueueAhead ?? automatic);
            }
            d.TargetDisplay=monitor.DeviceName;
            d.MonitorIndex=monitor.Index;
            d.SelfHealW=monitor.Width;
            d.SelfHealH=monitor.Height;
            d.SelfHealOrient=monitor.Orientation;
            d.SelfHealHz=Math.Max(1,monitor.Hz);
            if (d.DualSide)
            {
                var second = PickSecond(d, topo, monitor);
                if (second != null)
                {
                    d.SecondDisplay = second.DeviceName;
                    d.SecondMonitorIndex = second.Index;
                    int maxW = Math.Min(2160, Math.Max(720, monitor.Width));
                    int maxH = Math.Min(1920, Math.Max(640, monitor.Height));
                    if ((long)maxW * 8 <= (long)maxH * 9)
                    {
                        d.Width = (maxW / 2) * 2;
                        d.Height = ((d.Width * 8 + 4) / 9) & ~1;
                    }
                    else
                    {
                        d.Height = maxH & ~1;
                        d.Width = 2 * ((d.Height * 9 + 8) / 16);
                    }
                    return $"-screen-fullscreen 0 -monitor {monitor.Index} -popupwindow -screen-width {d.Width} -screen-height {d.Height}";
                }
                d.SecondDisplay = "same";
                d.SecondMonitorIndex = 0;
            }
            d.Width=monitor.Width;
            d.Height=monitor.Height;
            return $"-screen-fullscreen 0 -monitor {monitor.Index} -popupwindow -screen-width {d.Width} -screen-height {d.Height}";
        }

        // Only the game process sees this geometry. A disconnected display is a
        // temporary fallback, never a reason to discard the saved preference.
        internal static string SessionDisplay(AmeDisplay d)
        {
            var json = ConfigStore.ToJson(d);
            if (System.Text.Encoding.UTF8.GetByteCount(json) >= 1024)
                throw new InvalidDataException("显示配置过长，请检查显示器设置。");
            return json;
        }

        public static TopologySnapshotDto Probe() => ProbeCore(true);

        // Only the manager needs a controller inventory. During direct play
        // the game is the sole owner of the physical controller.
        internal static TopologySnapshotDto ProbeForPlay() => ProbeCore(false);

        private static TopologySnapshotDto ProbeCore(bool controllers)
        {
            var snap = new TopologySnapshotDto();
            var screens = Screen.AllScreens.OrderByDescending(s=>s.Primary).ToArray();
            for (int i = 0; i < screens.Length; i++)
            {
                var sc = screens[i];
                var dm = new DEVMODEW { dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODEW)) };
                int hz = 60, orient = 0, w = sc.Bounds.Width, h = sc.Bounds.Height;
                if (EnumDisplaySettingsW(sc.DeviceName, ENUM_CURRENT_SETTINGS, ref dm))
                {
                    if (dm.dmDisplayFrequency > 0) hz = (int)dm.dmDisplayFrequency;
                    orient = (int)dm.dmDisplayOrientation;
                    if (dm.dmPelsWidth > 0 && dm.dmPelsHeight > 0)
                    {
                        w = (int)dm.dmPelsWidth;
                        h = (int)dm.dmPelsHeight;
                    }
                }
                snap.Monitors.Add(new MonitorInfoDto
                {
                    Index = i + 1,
                    DeviceName = sc.DeviceName,
                    Left = sc.Bounds.Left,
                    Top = sc.Bounds.Top,
                    Width = w,
                    Height = h,
                    Hz = hz,
                    Orientation = orient,
                    IsPortrait = h > w,
                    Primary = sc.Primary
                });
            }

            snap.Output = AudioEndpoint.DefaultOutputInfo();
            if (snap.Output != null)
            {
                snap.AudioDevice = snap.Output.name;
                snap.AudioIsBluetooth = snap.Output.bluetooth;
            }

            snap.KernelReady = File.Exists(Path.Combine(LauncherPaths.RuntimeDir, "ame_kernel.dll")) &&
                               File.Exists(Path.Combine(LauncherPaths.RuntimeDir, "AmeRuntime.dll")) &&
                               File.Exists(Path.Combine(LauncherPaths.RuntimeDir, "Ame.Api.dll"));
            if (controllers)
            {
                int cnt = 0;
                snap.PulseSummary = snap.KernelReady ? PulseHost.SummarizeConnectedBuses(out cnt) : "KERNEL MISSING";
                snap.PulseControllers = cnt;
            }
            snap.AssetsVaultReady = Directory.Exists(Path.Combine(LauncherPaths.AssetsDir, "LocalAssets"));
            return snap;
        }

        public static CartridgeInfoDto InspectCartridge(string inputPath)
        {
            var dto = new CartridgeInfoDto();
            if (string.IsNullOrWhiteSpace(inputPath))
            {
                dto.Error = "No cartridge seated.";
                return dto;
            }

            string pkg = ResolvePackageDir(inputPath);
            if (pkg == null)
            {
                dto.Error = "Not a valid SDEZ cartridge (Sinmai.exe + Assembly-CSharp.dll not found).";
                return dto;
            }

            dto.Valid = true;
            dto.PackagePath = pkg;
            dto.DisplayName = new DirectoryInfo(pkg).Name.Equals("Package", StringComparison.OrdinalIgnoreCase)
                ? (Directory.GetParent(pkg)?.Name ?? "SDEZ") + " / Package"
                : new DirectoryInfo(pkg).Name;

            string optDir = Path.Combine(pkg, "option");
            if (Directory.Exists(optDir))
                dto.OptionPackCount = Directory.GetDirectories(optDir).Length;

            string[] legacyProbes = { "version.dll", "dobby.dll", "MelonLoader", "SinMod.dll", "dxgi.dll", "amdaemon.exe" };
            foreach (string name in legacyProbes)
            {
                string full = Path.Combine(pkg, name);
                if (File.Exists(full) || Directory.Exists(full))
                    dto.LegacyItems.Add(name);
            }
            dto.HasLegacyClutter = dto.LegacyItems.Count > 0;
            dto.HasLocalAssets = Directory.Exists(Path.Combine(pkg, "LocalAssets", "PartnerLive2D")) ||
                                 Directory.Exists(Path.Combine(pkg, "LocalAssets", "NgoPlates"));
            return dto;
        }

        public static string ResolvePackageDir(string inputPath)
        {
            try
            {
                string p = inputPath.Trim().Trim('"');
                if (File.Exists(p)) p = Path.GetDirectoryName(p);
                if (string.IsNullOrWhiteSpace(p) || !Directory.Exists(p)) return null;

                if (IsValidPackageDir(p)) return p;
                string sub = Path.Combine(p, "Package");
                if (IsValidPackageDir(sub)) return sub;
            }
            catch { }
            return null;
        }

        private static bool IsValidPackageDir(string dir)
        {
            return File.Exists(Path.Combine(dir, "Sinmai.exe")) &&
                   File.Exists(Path.Combine(dir, "Sinmai_Data", "Managed", "Assembly-CSharp.dll")) &&
                   File.Exists(Path.Combine(dir, "Sinmai_Data", "Managed", "AMDaemon.NET.dll"));
        }
    }
}
