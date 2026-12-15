using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Linq;
using System.Text;

namespace AmeLauncher
{
    // GetRawInputDeviceList is an inventory query. No new HID handle,
    // registration, input read, serial port open or keyboard subscription.
    internal static class DeviceInventory
    {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        private struct Display
        {
            internal int Size;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] internal string Name;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] internal string Description;
            internal int State;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] internal string Interface;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] internal string Key;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Device { internal IntPtr Handle; internal uint Kind; }
        [StructLayout(LayoutKind.Sequential,Size=32)]
        private struct Info
        {
            internal uint Size,Kind,Vendor,Product,Version;
            internal ushort Page,Usage;
        }

        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        private static extern bool EnumDisplayDevices(string source,uint index,ref Display target,uint flags);
        [DllImport("user32.dll")]
        private static extern uint GetRawInputDeviceList([Out] Device[] devices,ref uint count,uint size);
        [DllImport("user32.dll",EntryPoint="GetRawInputDeviceInfoW",ExactSpelling=true)]
        private static extern uint GetInfo(IntPtr handle,uint what,ref Info info,ref uint bytes);
        [DllImport("user32.dll",EntryPoint="GetRawInputDeviceInfoW",ExactSpelling=true,CharSet=CharSet.Unicode)]
        private static extern uint GetName(IntPtr handle,uint what,StringBuilder info,ref uint chars);

        internal static string Panel(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string key=null;
            for(uint i=0;i<16;i++)
            {
                var item=new Display{Size=Marshal.SizeOf(typeof(Display))};
                if (!EnumDisplayDevices(name,i,ref item,1)) break;
                if ((item.State&1)==0) continue;
                if (key!=null || string.IsNullOrWhiteSpace(item.Interface) ||
                    item.Interface.Length>=127) return null; // Clone or truncated.
                key=LocalStore.Hash(item.Interface.ToUpperInvariant());
            }
            return key;
        }

        private static bool Relevant(Info info,AmePulseConfig mapping) =>
            (info.Page==0xff41 && info.Usage==0x4458) || (info.Vendor==0x0ca3 && info.Product==0x0021) ||
            mapping?.CustomRules?.Any(rule=>rule!=null && rule.Vid==info.Vendor && rule.Pid==info.Product)==true;

        internal static string Controllers(AmePulseConfig mapping,out int count)
        {
            count=0;
            if (mapping==null || !string.IsNullOrWhiteSpace(mapping.SerialTouchPort)) return null;
            uint n=0,size=(uint)Marshal.SizeOf(typeof(Device));
            if (GetRawInputDeviceList(null,ref n,size)!=0 || n>2048) return null;
            var items=new Device[n+8];
            n=(uint)items.Length;
            uint used=GetRawInputDeviceList(items,ref n,size);
            if (used>items.Length) return null;
            var keys=new List<string>();
            for (int i=0;i<used;i++)
            {
                var dev=items[i];
                if (dev.Kind!=2) continue; // RIM_TYPEHID only
                uint bytes=(uint)Marshal.SizeOf(typeof(Info));
                var data=new Info{Size=bytes};
                if (GetInfo(dev.Handle,0x2000000b,ref data,ref bytes)!=bytes) return null;
                if (data.Kind!=2 || !Relevant(data,mapping)) continue;
                uint chars=1024;
                var path=new StringBuilder((int)chars);
                if (GetName(dev.Handle,0x20000007,path,ref chars)>=1024 || path.Length==0) return null;
                string key=LocalStore.Hash(path.ToString().ToUpperInvariant());
                keys.Add($"{key}-{data.Vendor:x4}{data.Product:x4}-{data.Page:x4}{data.Usage:x4}");
            }
            keys.Sort(StringComparer.Ordinal);
            count=keys.Count;
            if (count==0 && !mapping.KeyboardMatrix) return null;
            return LocalStore.Hash(string.Join("|",keys)+(mapping.KeyboardMatrix?"|keys":""));
        }
    }
}
