using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace AmeLauncher
{
    // Based on the local launcher's DevicesAudio endpoint query. Capability queries
    // never open a stream, take exclusive ownership or change the system mix format.
    internal static class AudioEndpoint
    {
        internal sealed class AudioOutputInfo
        {
            internal string Identity;
            public string name { get; set; }
            public int sampleRate { get; set; }
            public int channels { get; set; }
            public bool bluetooth { get; set; }
            public int MinimumPeriodUs;
            public bool EightChannel, Stereo24, Stereo16, Plain16;
            public string OutputFormat(bool exclusive)
            {
                if (!exclusive || bluetooth) return "shared";
                if (channels >= 8 && EightChannel) return "native8";
                // The cabinet polls for free space. On the stock Realtek driver the
                // 16-bit endpoint has twice the reserve at the same device period.
                if (Plain16) return "pcm16";
                if (Stereo16) return "ext16";
                if (Stereo24) return "ext24";
                return "shared";
            }
        }

        private static readonly Guid PkeyDeviceProps = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0");
        private static readonly Guid PkeyDeviceInterfaceProps = new Guid("026e516e-b814-414b-83cd-856d6fef4822");
        private static readonly Regex BtAudioPattern = new Regex(
            @"bluetooth|hands-free|ag audio|airpods|蓝牙|藍牙|\bbth(enum|hfenum|le)?\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        internal static AudioOutputInfo DefaultOutputInfo()
        {
            IMMDevice device = null;
            IPropertyStore store = null;
            IAudioClient client = null;
            var fmtPtr = IntPtr.Zero;
            try
            {
                device = DefaultOutput();
                string friendly = null, iface = null, enumerator = null;
                if (device.OpenPropertyStore(0, out store) == 0 && store != null)
                {
                    friendly = ReadStringProp(store, PkeyDeviceProps, 14);
                    iface = ReadStringProp(store, PkeyDeviceInterfaceProps, 2);
                    enumerator = ReadStringProp(store, PkeyDeviceProps, 24);
                }

                var output = new AudioOutputInfo();
                IntPtr key=IntPtr.Zero;
                try
                {
                    if (device.GetId(out key)==0 && key!=IntPtr.Zero)
                    {
                        string identity=Marshal.PtrToStringUni(key);
                        if (!string.IsNullOrWhiteSpace(identity)) output.Identity=LocalStore.Hash(identity.ToUpperInvariant());
                    }
                }
                finally { if (key!=IntPtr.Zero) Marshal.FreeCoTaskMem(key); }
                try
                {
                    var clientIid = typeof(IAudioClient).GUID;
                    if (device.Activate(ref clientIid, 23, IntPtr.Zero, out var obj) == 0 && obj is IAudioClient ac)
                    {
                        client = ac;
                        if (client.GetMixFormat(out fmtPtr) == 0 && fmtPtr != IntPtr.Zero)
                        {
                            output.channels = (ushort)Marshal.ReadInt16(fmtPtr, 2);
                            output.sampleRate = Marshal.ReadInt32(fmtPtr, 4);
                        }
                        if (client.GetDevicePeriod(out var normal, out var minimum) == 0)
                            output.MinimumPeriodUs = (int)(minimum / 10);
                        output.EightChannel = output.channels >= 8 && Supports(client, 8, 32, 24, true);
                        output.Stereo24 = Supports(client, 2, 32, 24, true);
                        output.Stereo16 = Supports(client, 2, 16, 16, true);
                        output.Plain16 = Supports(client, 2, 16, 16, false);
                    }
                }
                catch (Exception) { }

                bool bt = (!string.IsNullOrEmpty(enumerator) && enumerator.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(friendly) && BtAudioPattern.IsMatch(friendly)) ||
                    (!string.IsNullOrEmpty(iface) && BtAudioPattern.IsMatch(iface));

                output.name = friendly ?? iface ?? "";
                output.bluetooth = bt;
                return output;
            }
            catch (Exception) { return null; }
            finally
            {
                if (fmtPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(fmtPtr);
                ReleaseCom(client);
                ReleaseCom(store);
                ReleaseCom(device);
            }
        }

        internal static byte[] Pcm(int channels, int bits, int valid, bool extensible)
        {
            using (var bytes = new System.IO.MemoryStream())
            using (var w = new System.IO.BinaryWriter(bytes))
            {
                int stride = channels * bits / 8;
                w.Write((ushort)(extensible ? 0xfffe : 1));
                w.Write((ushort)channels);
                w.Write(48000);
                w.Write(48000 * stride);
                w.Write((ushort)stride);
                w.Write((ushort)bits);
                w.Write((ushort)(extensible ? 22 : 0));
                if (extensible)
                {
                    w.Write((ushort)valid);
                    w.Write(channels == 8 ? 1599 : 3);
                    w.Write(new Guid("00000001-0000-0010-8000-00aa00389b71").ToByteArray());
                }
                return bytes.ToArray();
            }
        }

        private static bool Supports(IAudioClient client, int channels, int bits, int valid, bool extensible)
        {
            var format = GCHandle.Alloc(Pcm(channels, bits, valid, extensible), GCHandleType.Pinned);
            try { return client.IsFormatSupported(1, format.AddrOfPinnedObject(), IntPtr.Zero) == 0; }
            finally { format.Free(); }
        }

        private static string ReadStringProp(IPropertyStore store, Guid format, int pid)
        {
            var key = new PropertyKey { format = format, id = pid };
            var hr = store.GetValue(ref key, out var value);
            try { return hr == 0 && value.type == 31 && value.pointer != IntPtr.Zero ? Marshal.PtrToStringUni(value.pointer) : null; }
            finally { PropVariantClear(ref value); }
        }

        private static IMMDevice DefaultOutput()
        {
            var enumerator = (IMMDeviceEnumerator)new AudioEnumerator();
            try
            {
                Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(0, 1, out var device));
                return device;
            }
            finally { ReleaseCom(enumerator); }
        }

        private static void ReleaseCom(object value)
        {
            if (value != null) Marshal.ReleaseComObject(value);
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class AudioEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object endpoint);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
            [PreserveSig] int GetId(out IntPtr ppstrId);
            [PreserveSig] int GetState(out int pdwState);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioClient
        {
            [PreserveSig] int Initialize(int shareMode, int streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr format, IntPtr audioSessionGuid);
            [PreserveSig] int GetBufferSize(out uint numBufferFrames);
            [PreserveSig] int GetStreamLatency(out long phnsLatency);
            [PreserveSig] int GetCurrentPadding(out uint numPaddingFrames);
            [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, IntPtr closestMatch);
            [PreserveSig] int GetMixFormat(out IntPtr deviceFormat);
            [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
        }

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetAt(int index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey { public Guid format; public int id; }
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PropVariant { [FieldOffset(0)] public ushort type; [FieldOffset(8)] public IntPtr pointer; }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant value);
    }
}
