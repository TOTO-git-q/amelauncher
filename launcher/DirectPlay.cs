using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using System.Windows.Forms;

namespace AmeLauncher
{
    // A configured desktop launch does not construct MainForm, scan the song
    // catalogue, start WebView2 or open the hand controller before the game.
    internal static class DirectPlay
    {
        internal static bool Requested(string[] args, Keys keys) =>
            args != null && args.Length == 1 && string.Equals(args[0], "--play", StringComparison.OrdinalIgnoreCase);

        internal static bool Owns(string path) => string.Equals(path,
            Path.Combine(LauncherPaths.DistRoot,"slot","Sinmai.exe"),StringComparison.OrdinalIgnoreCase);

        // The main module list need not exist yet during process creation.
        // Query only the image path, using a limited read-only handle.
        [DllImport("kernel32.dll")]
        private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder path, ref int size);

        internal static bool IsOurGame(int pid)
        {
            const uint queryLimitedInformation = 0x1000;
            using var handle = OpenProcess(queryLimitedInformation, false, pid);
            if (handle.IsInvalid) return false;
            var buffer = new StringBuilder(1024);
            int size = buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) && Owns(buffer.ToString());
        }

        internal static bool ActivateGame(out bool running)
        {
            var games=Process.GetProcessesByName("Sinmai");
            running=false;
            try
            {
                foreach (var game in games)
                {
                    if (!ConciergeService.IsLiveProcess(game)) continue;
                    running=true;
                    try
                    {
                        if (!IsOurGame(game.Id)) continue;
                        // A second double-click during the splash still counts as handled.
                        MainForm.ActivateWindow(MainForm.PlayWindow(game.Id));
                        return true;
                    }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception) { }
                }
                return false;
            }
            finally { foreach (var game in games) game.Dispose(); }
        }

        internal static bool AskSkip(IWin32Window owner,LaunchResult start) =>
            !start.Ok && start.CanSkipCharts && start.ProcessHandle==IntPtr.Zero &&
            MessageBox.Show(owner,start.Message+
                "\n\n要仅在本次跳过自制谱，继续启动游戏吗？\n谱库和下次启动的设置都会保留。",
                "AmeLauncher",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2)==DialogResult.Yes;

        private static bool Manage(string message)
        {
            MessageBox.Show(message+"\n\n将打开管理页。","AmeLauncher",
                MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return false;
        }

        internal static bool Run()
        {
            if (ActivateGame(out bool running)) return true;
            if (running)
            {
                MessageBox.Show("另一个游戏实例正在运行，请先退出那一局。","AmeLauncher");
                return true;
            }
            var path=LauncherPaths.ConfigPath;
            if (!File.Exists(path)) return false;
            // Load an isolated model. No defaults are saved and no account,
            // scoring, network or game mode fields are overridden here.
            var session=ConfigStore.LoadChecked(path);
            if (TopologyProbe.ResolvePackageDir(session.CartridgePath)==null) return false;
            try
            {
                var elapsed=Stopwatch.StartNew();
                var topology=TopologyProbe.ProbeForPlay();
                if (!topology.KernelReady) return Manage("缺少游戏运行组件，请检查安装目录。");
                var start=AmeInjector.LaunchCartridge(session,topology);
                if (start.CanSkipCharts)
                {
                    // A completely invalid local pack has a written error report.
                    // It must not strand a double-click before guest/card entry.
                    // A storage or setup failure still needs an explicit choice.
                    bool isolated=LibraryMount.Excluded>0 && LibraryMount.Accepted==0 && LibraryMount.Reported;
                    if (!isolated && !AskSkip(null,start)) return false;
                    start=AmeInjector.LaunchSession(session,topology,false);
                }
                if (!start.Ok) return Manage(start.Message);
                bool exited=GameSession.Wait(start,session.Display.RtBoost!=false,out uint code);
                elapsed.Stop();
                var report=ConciergeService.BuildDepartureReceipt(session,code,elapsed.Elapsed);
                report.Playback.Save();
                if (!report.DisplayRestored) return Manage("屏幕尚未恢复，请检查显示器的连接和方向。");
                if (!exited || code!=0) return Manage($"游戏意外退出（{code:X8}）。可在设置中查看本次日志。");
                if (report.OrphansFound>0) return Manage("还有游戏进程正在退出，请稍后再启动。");
                return true;
            }
            catch (Exception ex) { return Manage("游戏运行遇到问题。\n"+ex.Message); }
        }
    }
}
