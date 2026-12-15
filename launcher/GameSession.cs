using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace AmeLauncher
{
    // Scoped to the launched process. No global power plan, clock lock, scheduled
    // task or registry edit. Windows releases the power request if the host dies.
    internal sealed class GameSession : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        private struct Reason { public uint Version, Flags; public string Text; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Throttling { public uint Version, Control, State; }
        [DllImport("kernel32.dll")] private static extern SafeFileHandle PowerCreateRequest(ref Reason reason);
        [DllImport("kernel32.dll")] private static extern bool PowerSetRequest(SafeFileHandle handle, int request);
        [DllImport("kernel32.dll")] private static extern bool PowerClearRequest(SafeFileHandle handle, int request);
        [DllImport("kernel32.dll")] private static extern bool SetProcessInformation(SafeProcessHandle process, int kind, ref Throttling state, int size);
        [DllImport("kernel32.dll")] private static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref uint length);
        private SafeFileHandle _request;
        private bool _display, _system;
        internal bool NoThrottle { get; private set; }
        internal long CoreMask { get; private set; }
        internal string Summary => $"display={_display} system={_system} throttleDisabled={NoThrottle} performanceMask=0x{CoreMask:X}";

        // The game handle outlives this borrowed wait handle. WaitProcessExit
        // below is its only owner, including on an early failure before title.
        private sealed class ExitSignal : WaitHandle
        {
            internal ExitSignal(IntPtr process) => SafeWaitHandle=new SafeWaitHandle(process,false);
        }

        internal static bool Wait(LaunchResult start, bool boost, out uint code)
        {
            Process game=null;
            try { game=Process.GetProcessById(start.Pid); }
            catch (Exception) { /* The game may already have exited. */ }
            using (game)
            using (var resources=new GameSession(game,boost))
            {
                if (game!=null)
                {
                    try { resources.PreparePlay(game,start.ProcessHandle,boost); }
                    catch (Exception) { /* Optional tuning must never abandon a running game. */ }
                }
                return AmeInjector.WaitProcessExit(start.ProcessHandle,-1,out code);
            }
        }

        private GameSession(Process game, bool boost)
        {
            if (game == null) return;
            try
            {
                var reason = new Reason { Flags=1, Text="AmeLauncher · 游戏运行中" };
                _request = PowerCreateRequest(ref reason);
                if (_request != null && !_request.IsInvalid)
                {
                    _display = PowerSetRequest(_request, 0);
                    _system = PowerSetRequest(_request, 1);
                }
            }
            catch (Exception) { /* Optional on older Windows. */ }
            if (!boost) return;
            try
            {
                var power = new Throttling { Version=1, Control=1 };
                NoThrottle = SetProcessInformation(game.SafeHandle, 4, ref power, Marshal.SizeOf(typeof(Throttling)));
            }
            catch (Exception) { }
        }

        // XML parsing, slide sampling and bundle reads can use all available
        // cores. Switch once on title, before the player enters a song. No log
        // polling, timer callbacks, file markers or background threads in play.
        private void PreparePlay(Process game,IntPtr handle,bool boost)
        {
            var elapsed=Stopwatch.StartNew();
            string phase="unavailable";
            try
            {
                using (var title=new EventWaitHandle(false,EventResetMode.ManualReset,
                    @"Local\AmeLauncher.Title."+game.Id,out bool created))
                using (var exit=new ExitSignal(handle))
                {
                    if (created)
                    {
                        int which=WaitHandle.WaitAny(new WaitHandle[]{exit,title},180000);
                        phase=which==0 ? "earlyExit" : which==1 ? "title" : "timeout";
                    }
                }
            }
            catch (Exception) { }
            if (boost && phase!="earlyExit")
            {
                try
                {
                    long mask=PerformanceMask(game.ProcessorAffinity.ToInt64());
                    if (mask!=0)
                    {
                        game.ProcessorAffinity=new IntPtr(mask);
                        CoreMask=game.ProcessorAffinity.ToInt64();
                    }
                }
                catch (Exception) { }
            }
            try
            {
                File.WriteAllText(Path.Combine(LauncherPaths.LogsDir,"session.log"),
                    Summary+" phase="+phase+" waitMs="+elapsed.ElapsedMilliseconds+Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // Restrict only on hybrid single-group systems with at least four
        // available performance cores. Respect any pre-existing process limits.
        internal static long PerformanceMask(long allowed)
        {
            if (IntPtr.Size != 8 || allowed == 0) return 0;
            uint length = 0;
            GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref length);
            if (length == 0 || length > 1048576) return 0;
            IntPtr data = Marshal.AllocHGlobal((int)length);
            try
            {
                if (!GetLogicalProcessorInformationEx(0, data, ref length)) return 0;
                int min=256, max=-1, physical=0;
                long selected=0;
                for (int offset=0; offset+48 <= length;)
                {
                    var entry = IntPtr.Add(data, offset);
                    int size = Marshal.ReadInt32(entry, 4);
                    if (size < 48 || size > length-offset || Marshal.ReadInt16(entry,30) != 1 ||
                        Marshal.ReadInt16(entry,40) != 0) return 0;
                    int group = Marshal.ReadByte(entry, 9);
                    long mask = Marshal.ReadInt64(entry,32) & allowed;
                    if (group > max) { max=group; selected=0; physical=0; }
                    min=Math.Min(group,min);
                    if (group == max && mask != 0) { selected |= mask; physical++; }
                    offset+=size;
                }
                return min < max && physical>=4 && selected!=allowed ? selected : 0;
            }
            finally { Marshal.FreeHGlobal(data); }
        }

        public void Dispose()
        {
            if (_request == null || _request.IsClosed) return;
            try
            {
                if (_display) PowerClearRequest(_request, 0);
                if (_system) PowerClearRequest(_request, 1);
            }
            finally { _request.Dispose(); }
        }
    }
}
