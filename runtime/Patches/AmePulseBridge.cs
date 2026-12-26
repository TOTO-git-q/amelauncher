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

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int PulseReadDelegate(uint player, ref AmePulseInputNative input, uint cbSize, uint consumeFlags);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int PulseWriteLedDelegate(uint player, ref AmePulseOutputNative output, uint cbSize, uint fieldMask);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate ulong PulseProjectPolarDelegate(float nx, float ny);

        private static PulseReadDelegate _read;
        private static PulseWriteLedDelegate _writeLed;
        private static PulseProjectPolarDelegate _projectPolar;

        private static bool _installed;
        private static AmePulseInputNative _live;
        private static AmePulseInputNative _live2;      // player 2's controller; blank unless DualSide runs
        private static readonly Lights[] _lights = { new Lights(0), new Lights(1) };
        private static ulong _polarTouchMask;
        private static ulong _polarTouchMask2;
        private static uint _lastAimeSeq;

        internal static bool IsActive => _installed && _read != null;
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
                IntPtr pRead  = ExoskeletonLink.GetKernelProc("AmePulseReadPlayer");
                IntPtr pLed   = ExoskeletonLink.GetKernelProc("AmePulseWriteLedPlayer");
                IntPtr pPolar = ExoskeletonLink.GetKernelProc("AmePulseProjectPolar");
                if (pRead == IntPtr.Zero)
                {
                    AmeLog.Warn("[AmePulse] ame_kernel.dll!AmePulseReadPlayer not found; keyboard-only mode.");
                    return;
                }
                _read = (PulseReadDelegate)Marshal.GetDelegateForFunctionPointer(pRead, typeof(PulseReadDelegate));
                if (pLed != IntPtr.Zero)
                    _writeLed = (PulseWriteLedDelegate)Marshal.GetDelegateForFunctionPointer(pLed, typeof(PulseWriteLedDelegate));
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
                ReadControllers();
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
            if (!_installed || _writeLed == null) return;
            try
            {
                var dark = default(AmePulseOutputNative);
                foreach (var lights in _lights) _writeLed(lights.Player, ref dark, (uint)Marshal.SizeOf(typeof(AmePulseOutputNative)), 0x1Fu);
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

        // Consume ONLY touch latch here; Core_execute consumes ONLY button latch (zero mutual stealing!)
        private static void ReadControllers()
        {
            uint size = (uint)Marshal.SizeOf(typeof(AmePulseInputNative));
            _read(0, ref _live, size, CONSUME_TOUCH);
            if (AmeRuntimeConfig.Current.Display.DualSide) _read(1, ref _live2, size, CONSUME_TOUCH);
        }

        private static unsafe void GameMainUpdatePrefix(bool ____isInitialize)
        {
            if (!____isInitialize || _read == null) return;
            ReadControllers();

            // 1) Native Polar Multi-Touch Screen Projector (zero drivers: projects Windows touch fingers -> 34 zones)
            //    When DualScreen portals are active, WM_POINTER on each monitor projects directly in ame_kernel.dll;
            //    on a single window (1P or single-screen dualSide), project Unity touches into 1P / 2P circles here.
            _polarTouchMask = 0UL;
            _polarTouchMask2 = 0UL;
            bool dualScreen = AmeRuntimeConfig.Current.Display.DualSide && ExoskeletonLink.TryQuery(out var exo) && exo.IsDualScreen;
            if ((AmeRuntimeConfig.Current.Pulse == null || AmeRuntimeConfig.Current.Pulse.PolarTouch) &&
                !dualScreen && _projectPolar != null && UnityEngine.Input.touchCount > 0)
            {
                float w = Math.Max(Screen.width, 1);
                float h = Math.Max(Screen.height, 1);
                if (AmeRuntimeConfig.Current.Display.DualSide)
                {
                    // Two 9:16 cabinets side-by-side (2160:1920 = 9:8) centered inside the window
                    float fitH = Math.Min(h, w * (1920f / 2160f));
                    float fitW = fitH * (2160f / 1920f);
                    float sideW = fitW * 0.5f;
                    float leftX = (w - fitW) * 0.5f;
                    float bottomY = (h - fitH) * 0.5f;
                    float rad = Math.Max(sideW * 0.5f, 1f);
                    float cx0 = leftX + rad, cx1 = leftX + sideW + rad, cy = bottomY + rad;
                    int tc = UnityEngine.Input.touchCount;
                    for (int i = 0; i < tc; i++)
                    {
                        var tp = UnityEngine.Input.GetTouch(i);
                        if (tp.phase == TouchPhase.Ended || tp.phase == TouchPhase.Canceled) continue;
                        if (tp.position.x < leftX + sideW)
                            _polarTouchMask |= _projectPolar((tp.position.x - cx0) / rad, (tp.position.y - cy) / rad);
                        else
                            _polarTouchMask2 |= _projectPolar((tp.position.x - cx1) / rad, (tp.position.y - cy) / rad);
                    }
                }
                else
                {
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
            }

            // 2) Live cross-process Aime card tap (NFC reader / mobile phone / launcher over Local\AmePulse_v1)
            //    Note: coin rising edge is handled directly inside ame_kernel.dll!Core_execute().
            if (_live.AimeSeq != _lastAimeSeq && _live.AimeSeq != 0)
            {
                _lastAimeSeq = _live.AimeSeq;
                fixed (byte* p = _live.AimeCard)
                {
                    int len = 0;
                    while (len < 23 && p[len] != 0) len++;
                    if (len >= 16)
                    {
                        // Core_execute reads the tap itself while a scan runs. The card is not made the active card:
                        // a friend's card on the reader must not become what Enter swipes afterwards.
                        AmeLog.Info($"[AmePulse] Live card tap received via manifold ({(p[0] == (byte)'F' ? "FeliCa" : "access code")}).");
                    }
                }
            }
        }

        private static bool ReadPulseButtonForSubKey(KeyCode k)
        {
            uint m = _live.BtnMask, m2 = _live2.BtnMask, any = m | m2;
            switch (k)
            {
                case KeyCode.Keypad8:        return (m2 & (1u << 0)) != 0;
                case KeyCode.Keypad9:        return (m2 & (1u << 1)) != 0;
                case KeyCode.Keypad6:        return (m2 & (1u << 2)) != 0;
                case KeyCode.Keypad3:        return (m2 & (1u << 3)) != 0;
                case KeyCode.Keypad2:        return (m2 & (1u << 4)) != 0;
                case KeyCode.Keypad1:        return (m2 & (1u << 5)) != 0;
                case KeyCode.Keypad4:        return (m2 & (1u << 6)) != 0;
                case KeyCode.Keypad7:        return (m2 & (1u << 7)) != 0;
                case KeyCode.KeypadMultiply: return (m2 & BTN_SELECT) != 0;
                case KeyCode.W:          return (m & (1u << 0)) != 0;
                case KeyCode.E:          return (m & (1u << 1)) != 0;
                case KeyCode.D:          return (m & (1u << 2)) != 0;
                case KeyCode.C:          return (m & (1u << 3)) != 0;
                case KeyCode.X:          return (m & (1u << 4)) != 0;
                case KeyCode.Z:          return (m & (1u << 5)) != 0;
                case KeyCode.A:          return (m & (1u << 6)) != 0;
                case KeyCode.Q:          return (m & (1u << 7)) != 0;
                case KeyCode.Alpha3:     return (m & BTN_SELECT) != 0;
                case KeyCode.ScrollLock: return (any & BTN_TEST) != 0;
                case KeyCode.Pause:      return (any & BTN_SERVICE) != 0;
                case KeyCode.Alpha5:
                case KeyCode.CapsLock:   return (any & BTN_COIN) != 0;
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
        private static readonly ulong[] _panelTouch = new ulong[2];       // the game's own panel, as of its last packet
        private static readonly uint[] _publishedCounter = new uint[2];   // TpCounterNow value of PULSE's last publication
        private static uint _publishSeq;

        private static void UpdateTouchPanelPrefix()
        {
            ulong[] now = InputManager.TpNow;
            uint[] counter = InputManager.TpCounterNow;
            if (now == null || counter == null || now.Length < 1 || counter.Length < 1) return;
            bool captured = ModHost.AmePluginHost.FocusStack?.AnyCaptured == true;
            Publish(0, now, counter, captured ? 0UL : _live.TouchMask | _polarTouchMask, captured);
            if (DualSide.Enabled && now.Length > 1 && counter.Length > 1) Publish(1, now, counter, _live2.TouchMask | _polarTouchMask2, false);
        }

        private static void Publish(int player, ulong[] now, uint[] counter, ulong pulse, bool captured)
        {
            if (MAI2.Util.Singleton<MAI2System.SystemConfig>.Instance.config.IsDummyTouchPanel)
            {
                // dummy panel: the game ORs the mouse into TpNow and publishes every frame itself, and
                // nothing else ever clears TpNow, so PULSE sets it rather than ORing into it
                now[player] = pulse;
                return;
            }
            if (counter[player] != _publishedCounter[player]) _panelTouch[player] = now[player];
            ulong fused = captured ? 0UL : (_panelTouch[player] | pulse);
            if (fused == now[player]) return;
            now[player] = fused;
            _publishedCounter[player] = counter[player] = 0x80000000u | ++_publishSeq;
        }

        // ---- lights: the board the game addresses is the controller they go to

        private static Lights Of(int index) =>
            index == 0 || index == 1 && AmeRuntimeConfig.Current.Display.DualSide ? _lights[index] : null;

        private static void JvsPwmSetPrefix(byte index, Color32 color) => Of(index)?.Billboard(color);
        private static void LedPreExecutePostfix(Bd15070_4IF.InitParam ____initParam) => Of(____initParam.index)?.Step(Time.unscaledTime);
        private static void LedSetColorPrefix(byte ledPos, Color32 color, Bd15070_4IF.InitParam ____initParam) => Of(____initParam.index)?.Button(ledPos, color);
        private static void LedSetColorMultiPrefix(Color32 color, Bd15070_4IF.InitParam ____initParam) => Of(____initParam.index)?.Buttons(color);
        private static void LedSetColorMultiFadePrefix(Color32 color, byte speed, Bd15070_4IF.InitParam ____initParam) => Of(____initParam.index)?.Fade(color, speed);
        private static void LedSetColorMultiFetPrefix(Color32 color, Bd15070_4IF.InitParam ____initParam) => Of(____initParam.index)?.Body(color.r, color.g, color.b);
        private static void LedSetColorFetPrefix(byte ledPos, byte color, Bd15070_4IF.InitParam ____initParam) => Of(____initParam.index)?.Body(ledPos, color);
        private static void LedAllOffPrefix(Bd15070_4IF.InitParam ____initParam) => Of(____initParam.index)?.Off();

        /// <summary>One controller's lamps, with the button fades the LED board would do itself.</summary>
        private sealed unsafe class Lights
        {
            internal readonly uint Player;
            private AmePulseOutputNative _out;
            private bool _dirty;
            private readonly Color32[] _from = new Color32[8], _to = new Color32[8];
            private readonly float[] _since = new float[8], _takes = new float[8];

            internal Lights(uint player) => Player = player;

            internal void Billboard(Color32 c)
            {
                fixed (byte* b = _out.BillboardRgb) { b[0] = c.r; b[1] = c.g; b[2] = c.b; }
                _dirty = true;
                Flush();
            }

            internal void Button(int at, Color32 c)
            {
                if (at < 0 || at >= 8) return;
                Paint(at, c);
                _takes[at] = 0f;
            }

            internal void Buttons(Color32 c) { for (int i = 0; i < 8; i++) Button(i, c); }

            internal void Fade(Color32 c, byte speed)
            {
                float takes = Math.Max((float)(4095.0 / Math.Max((int)speed, 1) * 0.008), 0.016f), now = Time.unscaledTime;
                fixed (byte* p = _out.BtnRgb)
                    for (int i = 0; i < 8; i++)
                    {
                        _from[i] = new Color32(p[i * 3], p[i * 3 + 1], p[i * 3 + 2], 255);
                        _to[i] = c;
                        _since[i] = now;
                        _takes[i] = takes;
                    }
            }

            internal void Body(byte circle, byte body, byte side)
            {
                _out.CircleLum = circle; _out.BodyLum = body; _out.SideLum = side;
                _dirty = true;
            }

            internal void Body(int at, byte lum)
            {
                if (at == 8) _out.CircleLum = lum;
                else if (at == 9) _out.BodyLum = lum;
                else if (at == 10) _out.SideLum = lum;
                _dirty = true;
            }

            internal void Off()
            {
                Buttons(new Color32(0, 0, 0, 255));
                Body(0, 0, 0);
            }

            internal void Step(float now)
            {
                for (int i = 0; i < 8; i++)
                {
                    if (_takes[i] <= 0f) continue;
                    float t = Mathf.Clamp01((now - _since[i]) / _takes[i]);
                    Paint(i, Color32.Lerp(_from[i], _to[i], t));
                    if (t >= 1f) _takes[i] = 0f;
                }
                Flush();
            }

            private void Paint(int at, Color32 c)
            {
                fixed (byte* p = _out.BtnRgb) { p[at * 3] = c.r; p[at * 3 + 1] = c.g; p[at * 3 + 2] = c.b; }
                _dirty = true;
            }

            private void Flush()
            {
                if (!_dirty || _writeLed == null) return;
                _dirty = false;
                if (AmeRuntimeConfig.Current.Pulse != null && !AmeRuntimeConfig.Current.Pulse.LedSync) return;
                _writeLed(Player, ref _out, (uint)Marshal.SizeOf(typeof(AmePulseOutputNative)), LED_MASK_CABINET);
            }
        }
    }
}
