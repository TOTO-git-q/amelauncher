using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// A real card reader through its segatools aimeio DLL (Hinata and the like; aime.readerDll, looked up in the game
    /// folder like segatools' [aimeio] path). A card held to the reader goes into the kernel's external tap slot on the
    /// AmePulse page, the slot the launcher's 刷卡 button uses: Core_execute reads it once while a scan runs, and it
    /// is taken off again when the card leaves the reader. An Aime card goes as its 20-digit access code, a FeliCa
    /// card (phone, transit card, Amusement IC) as "F" + its IDm, whose access code the kernel asks the AimeDB for. The reader LED follows the colour the game gives its Aime
    /// unit. Everything runs on one background thread; no USB wait ever reaches the Unity thread.
    /// </summary>
    internal static unsafe class CardReader
    {
        // AmePulseShm (native/ame_pulse.h): live_out at 128 with aime_rgb 30 bytes in; ext_aime_card 216, ext_aime_seq 240.
        private const int AimeRgb = 128 + 30, ExtCard = 216, ExtSeq = 240, PageSize = 4096;
        private const int PollMs = 50;
        private const int VkReturn = 0x0D;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate ushort VersionFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int InitFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PollFn(byte unit);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AimeFn(byte unit, [Out] byte[] id, UIntPtr size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FelicaFn(byte unit, out ulong idm);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void LedFn(byte unit, byte r, byte g, byte b);

        private static PollFn _poll;
        private static AimeFn _aime;
        private static FelicaFn _felica;
        private static LedFn _led;
        private static byte* _page;

        internal static void Install()
        {
            string name = AmeRuntimeConfig.Current.Aime?.ReaderDll;
            if (string.IsNullOrWhiteSpace(name)) { AmeLog.Info("[Aime] card reader off (aime.readerDll is empty)"); return; }
            string path = Path.IsPathRooted(name) ? name : Path.Combine(AmeRuntimeConfig.Current.CartridgePath ?? "", name);
            if (!File.Exists(path)) { AmeLog.Info($"[Aime] no card reader driver at {path}"); return; }
            new Thread(() => Run(path)) { IsBackground = true, Name = "AME card reader" }.Start();
        }

        private static void Run(string path)
        {
            try { Open(path); }
            catch (Exception ex) { AmeLog.Warn($"[Aime] card reader {Path.GetFileName(path)} not started", ex); return; }

            int lastRgb = Rgb();            // the reader keeps its own idle light until the game changes the colour
            string held = null;             // what is on the reader now: an access code, "F" + IDm, "?", or nothing
            uint tapSeq = 0;                // the slot step this reader wrote, so only its own card is taken off
            int lastError = 0;
            try
            {
                while (true)
                {
                    try
                    {
                        int rgb = Rgb();
                        if (rgb != lastRgb) { _led(0, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); lastRgb = rgb; }

                        string now = Read();
                        lastError = 0;
                        if (now != held)
                        {
                            if (held != null && tapSeq != 0 && *(uint*)(_page + ExtSeq) == tapSeq) TakeOff();
                            held = now;
                            if (now != null) tapSeq = Tap(now);
                        }
                    }
                    catch (ExternalException ex) when (ex.ErrorCode != lastError)
                    {
                        lastError = ex.ErrorCode;   // a driver error is logged once, then retried every second
                        AmeLog.Warn("[Aime] card reader: " + ex.Message);
                    }
                    catch (ExternalException) { }
                    Thread.Sleep(lastError == 0 ? PollMs : 1000);
                }
            }
            catch (Exception ex) { AmeLog.Warn("[Aime] card reader stopped", ex); }
        }

        private static void Open(string path)
        {
            IntPtr module = LoadLibraryExW(path, IntPtr.Zero, 0x8); // LOAD_WITH_ALTERED_SEARCH_PATH: its own folder first
            if (module == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "cannot load " + path);
            IntPtr v = GetProcAddress(module, "aime_io_get_api_version");
            ushort version = v == IntPtr.Zero ? (ushort)0x0100 : Bind<VersionFn>(v)();
            if (version < 0x0100 || version >= 0x0200) throw new NotSupportedException("aimeio API " + version.ToString("X4"));
            _poll = Bind<PollFn>(Export(module, "aime_io_nfc_poll"));
            _aime = Bind<AimeFn>(Export(module, "aime_io_nfc_get_aime_id"));
            _felica = Bind<FelicaFn>(Export(module, "aime_io_nfc_get_felica_id"));
            _led = Bind<LedFn>(Export(module, "aime_io_led_set_color"));
            Check(Bind<InitFn>(Export(module, "aime_io_init"))(), "init");

            // The kernel opened the page while loading; it is there long before this thread runs.
            IntPtr map = OpenFileMappingW(0x0006 /* FILE_MAP_READ | FILE_MAP_WRITE */, false, "Local\\AmePulse_v1");
            if (map == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "AmePulse page missing");
            _page = (byte*)MapViewOfFile(map, 0x0006, 0, 0, new UIntPtr(PageSize));
            if (_page == null) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "AmePulse page not mapped");
            AmeLog.Info($"[Aime] card reader {Path.GetFileName(path)} ready (aimeio {version:X4})");
        }

        /// <summary>The card on the reader: its 20-digit access code, "F" + its IDm in 16 hex digits for a FeliCa card,
        /// "?" for an Aime card whose id is not an access code, null for none.</summary>
        private static string Read()
        {
            Check(_poll(0), "poll");
            var id = new byte[10];
            int hr = _aime(0, id, new UIntPtr(10));
            Check(hr, "get_aime_id");
            if (hr == 0)
            {
                var digits = new char[20];
                for (int i = 0; i < 10; i++)
                {
                    int hi = id[i] >> 4, lo = id[i] & 15;
                    if (hi > 9 || lo > 9) return "?";     // not a BCD access code: nothing the AimeDB can look up
                    digits[2 * i] = (char)('0' + hi);
                    digits[2 * i + 1] = (char)('0' + lo);
                }
                return new string(digits);
            }
            hr = _felica(0, out ulong idm);
            Check(hr, "get_felica_id");
            return hr == 0 ? "F" + idm.ToString("X16") : null;  // the numeric IDm is the card's bytes big-endian
        }

        private static uint Tap(string card)
        {
            // Drivers stand in for a reader with a keyboard key, Enter by default (segatools' [aime] scan). Enter is
            // the kernel's own swipe, and only while the game is in front; a card that comes with Enter held is that
            // stand-in, wherever the focus is, so it does not get to log anyone in.
            if ((GetAsyncKeyState(VkReturn) & 0x8000) != 0)
            {
                AmeLog.Info("[Aime] card reader: card with Enter held left to the kernel (driver's keyboard stand-in)");
                return 0;
            }
            if (card == "?")
            {
                AmeLog.Info("[Aime] card reader: card id is not an access code, ignored");
                ScoreSaveTip.Notice("这张卡读不出卡号，换一张 Aime 卡或 FeliCa 卡试试");
                return 0;
            }
            for (int i = 0; i < 24; i++) _page[ExtCard + i] = i < card.Length ? (byte)card[i] : (byte)0;
            Thread.MemoryBarrier();         // the code is on the slot before the step that announces it
            uint seq = *(uint*)(_page + ExtSeq) + 1;
            if (seq == 0) seq = 1;
            *(uint*)(_page + ExtSeq) = seq;
            AmeLog.Info(card[0] == 'F' ? "[Aime] card reader: FeliCa card tapped" : "[Aime] card reader: Aime card tapped");
            return seq;
        }

        private static void TakeOff()
        {
            for (int i = 0; i < 24; i++) _page[ExtCard + i] = 0;
        }

        private static int Rgb() => _page[AimeRgb] << 16 | _page[AimeRgb + 1] << 8 | _page[AimeRgb + 2];

        private static void Check(int hr, string what)
        {
            if (hr < 0) throw new ExternalException($"aimeio {what} failed (0x{hr:X8})", hr);
        }

        private static IntPtr Export(IntPtr module, string name)
        {
            IntPtr p = GetProcAddress(module, name);
            if (p == IntPtr.Zero) throw new EntryPointNotFoundException(name);
            return p;
        }

        private static T Bind<T>(IntPtr p) where T : class => Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenFileMappingW(uint access, bool inherit, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr MapViewOfFile(IntPtr map, uint access, uint offsetHigh, uint offsetLow, UIntPtr bytes);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vkey);
    }
}
