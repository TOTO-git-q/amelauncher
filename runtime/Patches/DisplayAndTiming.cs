using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using HarmonyLib;
using Main;
using Manager;
using Manager.UserDatas;
using Monitor;
using UnityEngine;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// Display placement + EXOSKELETON-0 VSync cooperation + Personal Judgement Timing Offset A/B + TouchOffset.
    /// </summary>
    internal static class DisplayAndTiming
    {
        private const float FrameMs = 1000f / 60f;
        private const float NativeAdjustBaseFrames = 3.6f;

        [ThreadStatic]
        private static bool _judgingTouch;

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        // Monitors and the game window straight from user32: the game's Mono ships without WinForms.
        // The game is per-monitor DPI aware, so every rectangle here is in physical pixels.
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFOEX { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT bounds, IntPtr data);
        private delegate bool WindowEnumProc(IntPtr hWnd, IntPtr data);
        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEX info);
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(WindowEnumProc proc, IntPtr data);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        internal static bool IsForeground()
        {
            GetWindowThreadProcessId(GetForegroundWindow(),out uint pid);
            return pid==GetCurrentProcessId();
        }
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassNameW(IntPtr hWnd, StringBuilder name, int max);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint dwFlags);

        private struct MonitorDesc { public string Device; public RECT Bounds; }

        private static List<MonitorDesc> MonitorsLeftToRight()
        {
            var monitors = new List<MonitorDesc>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr dc, ref RECT r, IntPtr d) =>
            {
                var info = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)) };
                GetMonitorInfoW(m, ref info);
                monitors.Add(new MonitorDesc { Device = info.szDevice ?? "", Bounds = r });
                return true;
            }, IntPtr.Zero);
            monitors.Sort((a, b) => a.Bounds.Left.CompareTo(b.Bounds.Left));
            return monitors;
        }

        private static IntPtr FindGameWindow()
        {
            uint self = GetCurrentProcessId();
            IntPtr found = IntPtr.Zero;
            EnumWindows((h, d) =>
            {
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid != self || !IsWindowVisible(h)) return true;
                var cls = new StringBuilder(64);
                GetClassNameW(h, cls, cls.Capacity);
                if (cls.ToString() != "UnityWndClass") return true;
                found = h;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        // Where the game window belongs: the monitor the launcher picked (by its device name), else the
        // configured monitor counted from the left; monitorIndex 0 with no device name leaves the window alone.
        private static bool TargetMonitor(AmeDisplayConfig disp, out MonitorDesc target, out string note)
        {
            target = default(MonitorDesc);
            note = "";
            if (string.IsNullOrEmpty(disp.TargetDisplay) && disp.MonitorIndex <= 0) return false;
            var monitors = MonitorsLeftToRight();
            if (monitors.Count == 0) return false;
            int pick = string.IsNullOrEmpty(disp.TargetDisplay) ? -1
                : monitors.FindIndex(m => string.Equals(m.Device, disp.TargetDisplay, StringComparison.OrdinalIgnoreCase));
            if (pick < 0)
            {
                if (!string.IsNullOrEmpty(disp.TargetDisplay)) return false;
                pick = Math.Max(0, Math.Min(monitors.Count - 1, disp.MonitorIndex - 1));
                note = string.IsNullOrEmpty(disp.TargetDisplay)
                    ? $" (monitor {pick + 1} from the left)"
                    : $" ({disp.TargetDisplay} is not connected; monitor {pick + 1} from the left instead)";
            }
            target = monitors[pick];
            return true;
        }

        private static int _placeChecks;

        // Unity opens its window on the monitor it remembers (the registry's UnitySelectMonitor, normally the main
        // screen), and nothing else moves it: with Singularity on, the kernel's portal only takes over when the window
        // already sits on a portrait-rotated monitor. So the window is put borderless onto the chosen monitor here,
        // and checked again for the first seconds, because Unity applies resolution changes later and may re-center it.
        internal static void PlaceGameWindow(bool firstTime)
        {
            try
            {
                var disp = AmeRuntimeConfig.Current.Display;
                bool dualScreen = disp.DualSide && ExoskeletonLink.TryQuery(out var exo) && exo.IsDualScreen;
                bool dualOffscreen = disp.DualSide && disp.MonitorIndex <= 0 && string.IsNullOrEmpty(disp.TargetDisplay) &&
                    string.Equals(disp.SecondDisplay, "offscreen", StringComparison.OrdinalIgnoreCase);
                if (dualOffscreen)
                {
                    IntPtr oh = FindGameWindow();
                    if (oh == IntPtr.Zero) return;
                    if (firstTime)
                    {
                        SetWindowPos(oh, IntPtr.Zero, -4200, 40, 0, 0, 0x0001 /* NOSIZE */ | 0x0010 /* NOACTIVATE */ | 0x0004 /* NOZORDER */);
                        return;
                    }
                    ExoskeletonLink.LockDualCanvas(true);
                    SetWindowPos(oh, IntPtr.Zero, -4200, 40, 1080, 1920, 0x0010 /* NOACTIVATE */ | 0x0004 /* NOZORDER */);
                    return;
                }
                MonitorDesc target; string note;
                if (!TargetMonitor(disp, out target, out note)) return;
                // In DualScreen mode, let frame 1 finish Unity's 9:8 Screen.SetResolution before locking the shadow canvas and fitting Monitor 1!
                if (dualScreen)
                {
                    IntPtr dh = FindGameWindow();
                    if (dh == IntPtr.Zero) return;
                    if (firstTime)
                    {
                        SetWindowPos(dh, IntPtr.Zero, target.Bounds.Left, target.Bounds.Top, 0, 0, 0x0001 /* NOSIZE */ | 0x0010 /* NOACTIVATE */ | 0x0004 /* NOZORDER */);
                        return;
                    }
                    ExoskeletonLink.LockDualCanvas(true);
                }
                // Never fight the portal while its worker changes desktop orientation. The launcher only asks for it on
                // a portrait monitor; with two screens Width x Height is the 9:8 canvas, not that monitor.
                if (disp.Singularity && (dualScreen || disp.Height > disp.Width) &&
                    target.Bounds.Right-target.Bounds.Left > target.Bounds.Bottom-target.Bounds.Top) return;
                IntPtr hwnd = FindGameWindow();
                if (hwnd == IntPtr.Zero)
                {
                    if (firstTime) AmeLog.Warn("[Display] no game window yet; it stays where Unity opens it");
                    return;
                }
                RECT b = target.Bounds, now;
                GetWindowRect(hwnd, out now);
                const int GWL_STYLE = -16, CaptionAndFrame = 0x00C40000;
                int style = GetWindowLong(hwnd, GWL_STYLE);
                bool placed = now.Left == b.Left && now.Top == b.Top && now.Right == b.Right && now.Bottom == b.Bottom && (style & CaptionAndFrame) == 0;
                if (placed) return;
                SetWindowLong(hwnd, GWL_STYLE, style & ~CaptionAndFrame);
                bool ok = SetWindowPos(hwnd, IntPtr.Zero, b.Left, b.Top, b.Right - b.Left, b.Bottom - b.Top, 0x0040 /* SHOWWINDOW */ | 0x0020 /* FRAMECHANGED */);
                string where = $"{target.Device} ({b.Right - b.Left}x{b.Bottom - b.Top} at {b.Left},{b.Top}){note}";
                if (!ok) AmeLog.Warn($"[Display] could not move the game window to {where}");
                else if (firstTime) AmeLog.Info($"[Display] game window on {where}, moved from [{now.Left},{now.Top},{now.Right},{now.Bottom}]");
                else if (++_placeChecks <= 5) AmeLog.Info($"[Display] game window had moved to [{now.Left},{now.Top},{now.Right},{now.Bottom}]; put back on {target.Device}");
            }
            catch (Exception ex) { AmeLog.Warn("[Display] window placement failed", ex); }
        }

        internal static void Install(Harmony h)
        {
            try
            {
                var startM = AccessTools.Method(typeof(GameMainObject), "Start");
                if (startM != null)
                    h.Patch(startM, postfix: new HarmonyMethod(typeof(DisplayAndTiming), nameof(ConfigureDisplayAndPacing)));

                var adjustM = AccessTools.Method(typeof(UserOption), nameof(UserOption.GetAdjustMSec));
                if (adjustM != null)
                    h.Patch(adjustM, prefix: new HarmonyMethod(typeof(DisplayAndTiming), nameof(AdjustMsPrefix)));

                var judgeM = AccessTools.Method(typeof(UserOption), nameof(UserOption.GetJudgeTimingFrame));
                if (judgeM != null)
                    h.Patch(judgeM, prefix: new HarmonyMethod(typeof(DisplayAndTiming), nameof(JudgeFramePrefix)));

                var touchPre = new HarmonyMethod(typeof(DisplayAndTiming), nameof(BeginTouch));
                var touchFin = new HarmonyMethod(typeof(DisplayAndTiming), nameof(EndTouch));
                var tnJudge = AccessTools.DeclaredMethod(typeof(TouchNoteB), "Judge");
                if (tnJudge != null) h.Patch(tnJudge, prefix: touchPre, finalizer: touchFin);
                var thJudge = AccessTools.DeclaredMethod(typeof(TouchHoldC), "JudgeHoldHead");
                if (thJudge != null) h.Patch(thJudge, prefix: touchPre, finalizer: touchFin);

                AmeLog.Info($"DisplayAndTiming installed (A={AmeRuntimeConfig.Current.Timing.AdjustOffsetFrames:0.00}, B={AmeRuntimeConfig.Current.Timing.JudgeOffsetFrames:0.00})");
            }
            catch (Exception ex)
            {
                AmeLog.Error("[DisplayAndTiming] Install failed", ex);
            }
        }

        private static void ConfigureDisplayAndPacing()
        {
            try
            {
                // Yield frame pacing cleanly to EXOSKELETON-0 v6.0 native Waitable SwapChain
                QualitySettings.vSyncCount = 1;
                Application.targetFrameRate = -1;
                Application.runInBackground = true;

                var disp = AmeRuntimeConfig.Current.Display;
                bool dualScreen = disp.DualSide && ExoskeletonLink.TryQuery(out var exo) && exo.IsDualScreen;
                int w = disp.Width > 0 ? disp.Width : 1080;
                int h = disp.Height > 0 ? disp.Height : 1920;
                if (dualScreen)
                {
                    ExoskeletonLink.LockDualCanvas(false);
                    // Pick the largest 9:8 (2 x 9:16 cabinets) render canvas that fits within Monitor 1 so Unity never clamps either axis.
                    int hostW = 2160, hostH = 1920;
                    if (TargetMonitor(disp, out var mon1, out _))
                    {
                        hostW = Math.Max(720, mon1.Bounds.Right - mon1.Bounds.Left);
                        hostH = Math.Max(640, mon1.Bounds.Bottom - mon1.Bounds.Top);
                    }
                    else
                    {
                        IntPtr hw = FindGameWindow();
                        IntPtr hm = hw != IntPtr.Zero ? MonitorFromWindow(hw, 2u) : IntPtr.Zero;
                        if (hm != IntPtr.Zero)
                        {
                            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)) };
                            if (GetMonitorInfoW(hm, ref mi))
                            {
                                hostW = Math.Max(720, mi.rcWork.Right - mi.rcWork.Left);
                                hostH = Math.Max(640, mi.rcWork.Bottom - mi.rcWork.Top);
                            }
                        }
                    }
                    int maxW = Math.Min(2160, hostW), maxH = Math.Min(1920, hostH);
                    if ((long)maxW * 8 <= (long)maxH * 9)
                    {
                        w = (maxW / 2) * 2;
                        h = ((w * 8 + 4) / 9) & ~1;
                    }
                    else
                    {
                        h = maxH & ~1;
                        w = 2 * ((h * 9 + 8) / 16);
                    }
                }

                // Unity re-centers its window whenever it applies a resolution, so only ask when it differs
                if (Screen.width != w || Screen.height != h || Screen.fullScreen) Screen.SetResolution(w, h, false);
                PlaceGameWindow(true);
                // With Singularity on, the kernel's portal takes the presentation over once it sees the window on a
                // portrait-rotated monitor; Unity itself only renders at the logical size.
                AmeLog.Info($"[Display] GPU={SystemInfo.graphicsDeviceName} API={SystemInfo.graphicsDeviceType} target={disp.TargetDisplay} second={disp.SecondDisplay} dualScreen={dualScreen} render={w}x{h} portalRequested={disp.Singularity} vSyncCount={QualitySettings.vSyncCount}");
            }
            catch (Exception ex) { AmeLog.Warn("[DisplayAndTiming] ConfigureDisplay error", ex); }
        }

        // Native OptionDispjudgepos / AdjustTiming steps are 0.1 frame each, centered at step 20 (0.0)
        private static float OptionStepsToFrames(int rawEnumValue) => (rawEnumValue - 20) * 0.1f;

        private static bool AdjustMsPrefix(ref float __result, UserOption __instance)
        {
            float optionFrames = OptionStepsToFrames((int)__instance.AdjustTiming);
            float personal = AmeRuntimeConfig.Current.Timing.AdjustOffsetFrames;
            __result = (optionFrames + NativeAdjustBaseFrames + personal) * FrameMs;
            return false;
        }

        private static bool JudgeFramePrefix(ref float __result, UserOption __instance)
        {
            float optionFrames = OptionStepsToFrames((int)__instance.JudgeTiming);
            float personal = AmeRuntimeConfig.Current.Timing.JudgeOffsetFrames;
            float frames = optionFrames + personal;
            if (_judgingTouch)
                frames += AmeRuntimeConfig.Current.Timing.TouchOffsetMs / FrameMs;
            __result = frames;
            return false;
        }

        private static void BeginTouch(out bool __state) { __state = _judgingTouch; _judgingTouch = true; }
        private static void EndTouch(bool __state) { _judgingTouch = __state; }
    }
}
