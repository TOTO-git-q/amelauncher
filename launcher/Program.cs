using System;
using System.Windows.Forms;

namespace AmeLauncher
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling",false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths",false);
            if (args.Length==1 && args[0]=="--mcp") { McpDiagnostics.Run(); return; }
            if (LauncherSystemTools.TryForwardOAuth(args)) return;
            if (LocalCommands.Handle(args))return;
            using var instance = new System.Threading.Mutex(true,@"Local\AmeLauncher.Desktop",out bool first);
            if (!first)
            {
                if (DirectPlay.ActivateGame(out _)) return;
                foreach(var other in System.Diagnostics.Process.GetProcessesByName("AmeLauncher"))
                    using (other)
                    {
                        try
                        {
                            if (other.MainWindowHandle == IntPtr.Zero) continue;
                            MainForm.ActivateWindow(other.MainWindowHandle);
                            break;
                        }
                        catch(InvalidOperationException) { }
                    }
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                if (Doctor.Pending)
                {
                    MessageBox.Show(Doctor.RecoveryMessage,"AmeLauncher",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    return;
                }
                if (DirectPlay.Requested(args, Control.ModifierKeys) && DirectPlay.Run()) return;
                Application.Run(new MainForm());
            }
            catch(Exception ex)
            {
                MessageBox.Show("启动器无法打开。请检查配置文件和运行组件。\n"+ex.Message,
                    "AmeLauncher",MessageBoxButtons.OK,MessageBoxIcon.Error);
            }
        }
    }
}
