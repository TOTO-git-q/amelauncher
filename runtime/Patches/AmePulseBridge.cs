using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using AMDaemon;
using HarmonyLib;
using Main;
using Manager;
using Mecha;
using UnityEngine;
using Type = System.Type;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// AME_PULSE Managed Bridge: zero-copy link from ame_kernel.dll's Universal Peripheral Manifold
    /// directly into SDEZ's JvsSwitch, 34-zone TpNow touch panel, and Bd15070_4IF/JvsOutputPwm LEDs.
    /// Zero libadxhid.dll, zero hidapi.dll, zero virtual COM drivers, zero KeyCode spoofing.
    /// </summary>
    internal static class AmePulseBridge
    {
        public const uint BUS_HID_ADX      = 1u << 0;
        public const uint BUS_HID_IO4      = 1u << 1;
        public const uint BUS_HID_CUSTOM   = 1u << 2;
        public const uint BUS_SERIAL_TOUCH = 1u << 3;
        public const uint BUS_SERIAL_LED   = 1u << 4;
        public const uint BUS_POLAR_TOUCH  = 1u << 5;
        public const uint BUS_SHM_IPC      = 1u << 6;
        public const uint BUS_KEYBOARD     = 1u << 7;

        public const uint BTN_SELECT    = 1u << 8;
        public const uint BTN_TEST      = 1u << 9;
        public const uint BTN_SERVICE   = 1u << 10;
        public const uint BTN_COIN      = 1u << 11;
        public const uint BTN_AIME_SCAN = 1u << 12;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private unsafe struct AmePulseInputNative
        {
            public ulong TouchMask;
            public uint  BtnMask;
            public uint  ActiveBuses;
            public ulong LastEdgeQpc;
            public uint  Seq;
            public uint  AimeSeq;
            public fixed byte AimeCard[24];
            public uint  Reserved0;
            public uint  Reserved1;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private unsafe struct AmePulseOutputNative
        {
            public fixed byte BtnRgb[24];      // 8 x RGB
            public byte CircleLum;
            public byte BodyLum;
            public byte SideLum;
            public fixed byte BillboardRgb[3];
            public fixed byte AimeRgb[3];
            public byte Indicators;
            public byte Pad0;
            public byte Pad1;
            public uint OutSeq;
            public fixed uint Reserved[6];
        }

        private const uint CONSUME_TOUCH    = 1u << 0;
        private const uint LED_MASK_CABINET = 0x17u; // Buttons + Body + Billboard + Indicators (preserves Aime LED!)

        [DllImport("ame_kernel.dll", CharSet = CharSet.Unicode)]
        private static extern void AmeAllsSetActiveCard(string accessCode20);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int PulseReadExDelegate(ref AmePulseInputNative input, uint cbSize, uint consumeFlags);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int PulseWriteLedMaskedDelegate(ref AmePulseOutputNative output, uint cbSize, uint fieldMask);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate ulong PulseProjectPolarDelegate(float nx, float ny);

        private static PulseReadExDelegate _readEx;
        private static PulseWriteLedMaskedDelegate _writeLedMasked;
        private static PulseProjectPolarDelegate _projectPolar;

        private static bool _installed;
        private static AmePulseInputNative _live;
        private static AmePulseOutputNative _ledOut;
        private static ulong _polarTouchMask;
        private static uint _lastAimeSeq;

        // Smooth software LED fade state (8 buttons)
        private static readonly Color32[] _fadeStart = new Color32[8];
        private static readonly Color32[] _fadeTarget = new Color32[8];
        private static readonly float[] _fadeStartTime = new float[8];
        private static readonly float[] _fadeDuration = new float[8];
        private static bool _ledDirty;

        internal static bool IsActive => _installed && _readEx != null;
        internal static uint ActiveBuses => _live.ActiveBuses;
        internal static uint RawButtonMask => _live.BtnMask;
        internal static ulong RawTouchMask => _live.TouchMask | _polarTouchMask;
        internal static bool AnyButton => (_live.BtnMask & 0xffu) != 0;
        internal static bool AnyTouch => (_live.TouchMask | _polarTouchMask) != 0;

        internal static string ActiveBusSummary
        {
            get
            {
                if (!IsActive) return "KB";
                uint b = _live.ActiveBuses;
                var sb = new StringBuilder();
                // Multiple controllers implement the ADX protocol, including
                // Maimoller. This bit identifies the transport, not the product.
                if ((b & BUS_HID_ADX) != 0)      sb.Append("USB+");
                if ((b & BUS_HID_IO4) != 0)      sb.Append("IO4+");
                if ((b & BUS_HID_CUSTOM) != 0)   sb.Append("HID+");
                if ((b & BUS_SERIAL_TOUCH) != 0) sb.Append("UART+");
                if ((b & BUS_SHM_IPC) != 0)      sb.Append("IPC+");
                if (sb.Length == 0) return "PULSE";
                sb.Length--;
                return sb.ToString();
            }
        }

        internal static void Install(Harmony h)
        {
            try
            {
                IntPtr pRead  = ExoskeletonLink.GetKernelProc("AmePulseReadEx");
                IntPtr pLed   = ExoskeletonLink.GetKernelProc("AmePulseWriteLedMasked");
                IntPtr pPolar = ExoskeletonLink.GetKernelProc("AmePulseProjectPolar");
                if (pRead == IntPtr.Zero)
                {
                    AmeLog.Warn("[AmePulse] ame_kernel.dll!AmePulseReadEx not found; keyboard-only mode.");
                    return;
                }
                _readEx = (PulseReadExDelegate)Marshal.GetDelegateForFunctionPointer(pRead, typeof(PulseReadExDelegate));
                if (pLed != IntPtr.Zero)
                    _writeLedMasked = (PulseWriteLedMaskedDelegate)Marshal.GetDelegateForFunctionPointer(pLed, typeof(PulseWriteLedMaskedDelegate));
                if (pPolar != IntPtr.Zero)
                    _projectPolar = (PulseProjectPolarDelegate)Marshal.GetDelegateForFunctionPointer(pPolar, typeof(PulseProjectPolarDelegate));

                h.Patch(AccessTools.Method(typeof(GameMain), nameof(GameMain.Update)),
                    prefix: new HarmonyMethod(typeof(AmePulseBridge), nameof(GameMainUpdatePrefix)));

                h.Patch(AccessTools.Method(typeof(InputManager), nameof(InputManager.UpdateTouchPanel)),
                    prefix: new HarmonyMethod(typeof(AmePulseBridge), nameof(UpdateTouchPanelPrefix)));

                var jvsSwitch = typeof(IO.Jvs).GetNestedType("JvsSwitch", BindingFlags.NonPublic | BindingFlags.Instance);
                var jvsExec = jvsSwitch?.GetMethod("Execute", BindingFlags.Instance | BindingFlags.Public);
                if (jvsExec != null)
                    h.Patch(jvsExec, prefix: new HarmonyMethod(typeof(AmePulseBridge), nameof(JvsSwitchExecutePrefix)));

                var jvsPwm = typeof(IO.Jvs).GetNestedType("JvsOutputPwm", BindingFlags.NonPublic | BindingFlags.Instance);
                var pwmSet = jvsPwm?.GetMethod("Set", BindingFlags.Instance | BindingFlags.Public);
                if (pwmSet != null)
                    h.Patch(pwmSet, prefix: new HarmonyMethod(typeof(AmePulseBridge), nameof(JvsPwmSetPrefix)));

                PatchLed(h, nameof(Bd15070_4IF.PreExecute), nameof(LedPreExecutePostfix), false);
                PatchLed(h, "_setColor", nameof(LedSetColorPrefix), true);
                PatchLed(h, "_setColorMulti", nameof(LedSetColorMultiPrefix), true);
                PatchLed(h, "_setColorMultiFade", nameof(LedSetColorMultiFadePrefix), true);
                PatchLed(h, "_setColorMultiFet", nameof(LedSetColorMultiFetPrefix), true);
                PatchLed(h, "_setColorFet", nameof(LedSetColorFetPrefix), true);
                PatchLed(h, "_setLedAllOff", nameof(LedAllOffPrefix), true);

                _installed = true;
                // Prime AME_PULSE worker thread immediately (consume touch only so Core_execute keeps btn edges)
                _readEx(ref _live, (uint)Marshal.SizeOf(typeof(AmePulseInputNative)), CONSUME_TOUCH);
                AmeLog.Info($"[AmePulse] Universal Peripheral Manifold online (buses=0x{_live.ActiveBuses:X2}).");
            }
            catch (Exception ex)
            {
                _installed = false;
                AmeLog.Warn("[AmePulse] Install failed", ex);
            }
        }

        internal static void Shutdown()
        {
            if (!_installed || _writeLedMasked == null) return;
            try
            {
                _ledOut = default;
                _writeLedMasked(ref _ledOut, (uint)Marshal.SizeOf(typeof(AmePulseOutputNative)), 0x1Fu);
            }
            catch { }
        }

        private static void PatchLed(Harmony h, string name, string hook, bool prefix)
        {
            var m = AccessTools.Method(typeof(Bd15070_4IF), name);
            if (m == null) return;
            h.Patch(m,
                prefix: prefix ? new HarmonyMethod(typeof(AmePulseBridge), hook) : null,
                postfix: !prefix ? new HarmonyMethod(typeof(AmePulseBridge), hook) : null);
        }

        private static unsafe void GameMainUpdatePrefix(bool ____isInitialize)
        {
            if (!____isInitialize || _readEx == null) return;
            // Consume ONLY touch latch here; Core_execute consumes ONLY button latch (zero mutual stealing!)
            _readEx(ref _live, (uint)Marshal.SizeOf(typeof(AmePulseInputNative)), CONSUME_TOUCH);

            // 1) Native Polar Multi-Touch Screen Projector (zero drivers: projects Windows touch fingers -> 34 zones)
            _polarTouchMask = 0UL;
            if ((AmeRuntimeConfig.Current.Pulse == null || AmeRuntimeConfig.Current.Pulse.PolarTouch) &&
                _projectPolar != null && UnityEngine.Input.touchCount > 0)
            {
                float w = Math.Max(Screen.width, 1);
                float h = Math.Max(Screen.height, 1);
                // SDEZ portrait window: bottom square (w x w) is the maimai touch circle!
                float circleSize = Math.Min(w, h * 0.5625f);
                float cx = w * 0.5f;
                float cy = circleSize * 0.5f;
                float rad = Math.Max(circleSize * 0.5f, 1f);
                int tc = UnityEngine.Input.touchCount;
                for (int i = 0; i < tc; i++)
                {
                    var tp = UnityEngine.Input.GetTouch(i);
                    if (tp.phase == TouchPhase.Ended || tp.phase == TouchPhase.Canceled) continue;
                    float nx = (tp.position.x - cx) / rad;
                    float ny = (tp.position.y - cy) / rad;
                    _polarTouchMask |= _projectPolar(nx, ny);
                }
            }

            // 2) Live cross-process Aime card tap (NFC reader / mobile phone / launcher over Local\AmePulse_v1)
            //    Note: coin rising edge is handled directly inside ame_kernel.dll!Core_execute().
            if (_live.AimeSeq != _lastAimeSeq && _live.AimeSeq != 0)
            {
                _lastAimeSeq = _live.AimeSeq;
                byte[] buf = new byte[24];
                fixed (byte* p = _live.AimeCard)
                {
                    int len = 0;
                    while (len < 23 && p[len] != 0) { buf[len] = p[len]; len++; }
                    if (len >= 16)
                    {
                        string code = Encoding.ASCII.GetString(buf, 0, len);
                        AmeLog.Info($"[AmePulse] Live Aime card tap received via manifold ({len} digits).");
                        try { AmeAllsSetActiveCard(code); } catch { }
                    }
                }
            }
        }

        private static bool ReadPulseButtonForSubKey(KeyCode k)
        {
            uint m = _live.BtnMask;
            switch (k)
            {
                case KeyCode.W:          return (m & (1u << 0)) != 0;
                case KeyCode.E:          return (m & (1u << 1)) != 0;
                case KeyCode.D:          return (m & (1u << 2)) != 0;
                case KeyCode.C:          return (m & (1u << 3)) != 0;
                case KeyCode.X:          return (m & (1u << 4)) != 0;
                case KeyCode.Z:          return (m & (1u << 5)) != 0;
                case KeyCode.A:          return (m & (1u << 6)) != 0;
                case KeyCode.Q:          return (m & (1u << 7)) != 0;
                case KeyCode.Alpha3:     return (m & BTN_SELECT) != 0;
                case KeyCode.ScrollLock: return (m & BTN_TEST) != 0;
                case KeyCode.Pause:      return (m & BTN_SERVICE) != 0;
                case KeyCode.Alpha5:
                case KeyCode.CapsLock:   return (m & BTN_COIN) != 0;
                default: return false;
            }
        }

        private static bool JvsSwitchExecutePrefix(
            KeyCode ____subKey, SwitchInput ____switchInput, ref bool ____invert,
            ref bool ____isStateOnOld, ref bool ____isStateOnOld2, ref bool ____isStateOn,
            ref bool ____isTriggerOn, ref bool ____isTriggerOff)
        {
            ____isStateOnOld2 = ____isStateOnOld;
            ____isStateOnOld = ____isStateOn;
            bool captured = ModHost.AmePluginHost.FocusStack?.AnyCaptured == true ||
                (____subKey == KeyCode.Alpha3 && ModHost.AmePluginHost.ShouldCaptureSideButton(1)) ||
                (____subKey == KeyCode.Pause && ModHost.AmePluginHost.ShouldCaptureSideButton(2)) ||
                (____subKey == KeyCode.ScrollLock && ModHost.AmePluginHost.ShouldCaptureSideButton(3));
            bool flag = false;
            if (!captured)
            {
                flag = ReadPulseButtonForSubKey(____subKey) || UnityEngine.Input.GetKey(____subKey);
                if (____switchInput.IsValid)
                    flag |= ____invert ? !____switchInput.IsOn : ____switchInput.IsOn;
                if (____isStateOnOld2 && !____isStateOnOld && flag) flag = false;
            }
            ____isStateOn = flag;
            ____isTriggerOn = flag && (flag ^ ____isStateOnOld);
            ____isTriggerOff = !flag && (flag ^ ____isStateOnOld);
            return false;
        }

        // Every touch query reads InputManager.TpLog, and UpdateTouchPanel copies TpNow into it only on a frame
        // where TpCounterNow moved: that is how the game's own panel (NewTouchPanel -> SetNewTouchPanel) says
        // "new packet". Bits ORed into TpNow without moving the counter never reach the game, so PULSE
        // publishes the way a panel does: the fused value plus a fresh counter. Its counters carry the top bit,
        // a range the game's panel (counting up from 0) never reaches, so neither side's next packet is
        // mistaken for one already seen.
        private static ulong _panelTouch;       // the game's own panel, as of its last packet
        private static uint _publishedCounter;  // TpCounterNow value of PULSE's last publication
        private static uint _publishSeq;

        private static void UpdateTouchPanelPrefix()
        {
            ulong[] now = InputManager.TpNow;
            uint[] counter = InputManager.TpCounterNow;
            if (now == null || counter == null || now.Length < 1 || counter.Length < 1) return;
            ulong pulse = ModHost.AmePluginHost.FocusStack?.AnyCaptured == true ? 0UL : (_live.TouchMask | _polarTouchMask);
            if (MAI2.Util.Singleton<MAI2System.SystemConfig>.Instance.config.IsDummyTouchPanel)
            {
                // dummy panel: the game ORs the mouse into TpNow and publishes every frame itself, and
                // nothing else ever clears TpNow, so PULSE sets it rather than ORing into it
                now[0] = pulse;
                return;
            }
            if (counter[0] != _publishedCounter) _panelTouch = now[0];
            ulong fused = ModHost.AmePluginHost.FocusStack?.AnyCaptured == true ? 0UL : (_panelTouch | pulse);
            if (fused == now[0]) return;
            now[0] = fused;
            _publishedCounter = counter[0] = 0x80000000u | ++_publishSeq;
        }

        private static unsafe void JvsPwmSetPrefix(byte index, Color32 color)
        {
            if (index != 0) return;
            fixed (byte* b = _ledOut.BillboardRgb)
            {
                b[0] = color.r; b[1] = color.g; b[2] = color.b;
            }
            _ledDirty = true;
            FlushLed();
        }

        private static unsafe void SetButtonRgb(int idx, Color32 c)
        {
            if (idx < 0 || idx >= 8) return;
            fixed (byte* p = _ledOut.BtnRgb)
            {
                p[idx * 3 + 0] = c.r;
                p[idx * 3 + 1] = c.g;
                p[idx * 3 + 2] = c.b;
            }
            _fadeDuration[idx] = 0f;
            _ledDirty = true;
        }

        private static unsafe Color32 GetButtonRgb(int idx)
        {
            fixed (byte* p = _ledOut.BtnRgb)
            {
                return new Color32(p[idx * 3 + 0], p[idx * 3 + 1], p[idx * 3 + 2], 255);
            }
        }

        private static void FlushLed()
        {
            if (!_ledDirty || _writeLedMasked == null) return;
            _ledDirty = false;
            if (AmeRuntimeConfig.Current.Pulse != null && !AmeRuntimeConfig.Current.Pulse.LedSync) return;
            _writeLedMasked(ref _ledOut, (uint)Marshal.SizeOf(typeof(AmePulseOutputNative)), LED_MASK_CABINET);
        }

        private static unsafe void LedPreExecutePostfix(Bd15070_4IF.InitParam ____initParam)
        {
            if (____initParam.index != 0) return;
            float now = Time.unscaledTime;
            for (int i = 0; i < 8; i++)
            {
                float dur = _fadeDuration[i];
                if (dur <= 0f) continue;
                float t = Mathf.Clamp01((now - _fadeStartTime[i]) / dur);
                Color32 c = Color32.Lerp(_fadeStart[i], _fadeTarget[i], t);
                fixed (byte* p = _ledOut.BtnRgb)
                {
                    p[i * 3 + 0] = c.r; p[i * 3 + 1] = c.g; p[i * 3 + 2] = c.b;
                }
                _ledDirty = true;
                if (t >= 1f) _fadeDuration[i] = 0f;
            }
            FlushLed();
        }

        private static void LedSetColorPrefix(byte ledPos, Color32 color, Bd15070_4IF.InitParam ____initParam)
        {
            if (____initParam.index != 0) return;
            if (ledPos < 8) SetButtonRgb(ledPos, color);
        }

        private static void LedSetColorMultiPrefix(Color32 color, Bd15070_4IF.InitParam ____initParam)
        {
            if (____initParam.index != 0) return;
            for (int i = 0; i < 8; i++) SetButtonRgb(i, color);
        }

        private static void LedSetColorMultiFadePrefix(Color32 color, byte speed, Bd15070_4IF.InitParam ____initParam)
        {
            if (____initParam.index != 0) return;
            float durSec = (float)(4095.0 / Math.Max((int)speed, 1) * 0.008);
            float now = Time.unscaledTime;
            for (int i = 0; i < 8; i++)
            {
                _fadeStart[i] = GetButtonRgb(i);
                _fadeTarget[i] = color;
                _fadeStartTime[i] = now;
                _fadeDuration[i] = Math.Max(durSec, 0.016f);
            }
        }

        private static void LedSetColorMultiFetPrefix(Color32 color, Bd15070_4IF.InitParam ____initParam)
        {
            if (____initParam.index != 0) return;
            _ledOut.CircleLum = color.r;
            _ledOut.BodyLum   = color.g;
            _ledOut.SideLum   = color.b;
            _ledDirty = true;
        }

        private static void LedSetColorFetPrefix(byte ledPos, byte color, Bd15070_4IF.InitParam ____initParam)
        {
            if (____initParam.index != 0) return;
            if (ledPos == 8) _ledOut.CircleLum = color;
            else if (ledPos == 9) _ledOut.BodyLum = color;
            else if (ledPos == 10) _ledOut.SideLum = color;
            _ledDirty = true;
        }

        private static void LedAllOffPrefix(Bd15070_4IF.InitParam ____initParam)
        {
            if (____initParam.index != 0) return;
            for (int i = 0; i < 8; i++) SetButtonRgb(i, new Color32(0, 0, 0, 255));
            _ledOut.CircleLum = _ledOut.BodyLum = _ledOut.SideLum = 0;
            _ledDirty = true;
        }
    }
}
