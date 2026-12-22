using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AmeLauncher
{
    // The score card. ScoreDesk does the work away from the window; its text goes to the player as it is.
    public sealed partial class MainForm
    {
        private IReadOnlyDictionary<int, Track> songs = new Dictionary<int, Track>();
        private string scoreVersion = "";

        private async Task<object> ScoreRpc(string ch, object[] args)
        {
            string Text(int i) => i < args.Length ? args[i]?.ToString() ?? "" : "";
            int Number(int i) => i < args.Length && args[i] != null ? Convert.ToInt32(args[i]) : 0;
            var settings = cfg;
            var list = songs;
            switch (ch)
            {
                case "scores":
                    return await Task.Run(() => ScoreDesk.State(settings, list));
                case "scores-folder":
                    OpenFolder(ScoreDesk.Folder());
                    return null;
                case "scores-export":
                {
                    var done = await Task.Run(() => ScoreDesk.Export(settings, list));
                    PushJine(done.Text);
                    if (done.Ok) OpenFolder(done.Folder);
                    return null;
                }
                case "scores-import":
                    using (var dlg = new OpenFileDialog { Title = "选择成绩表（水鱼、落雪或 MuNET 的 CSV）", Filter = "成绩表 (*.csv)|*.csv|所有文件 (*.*)|*.*" })
                        if (dlg.ShowDialog(this) == DialogResult.OK) await ImportScoresAsync(dlg.FileName);
                    return null;
                case "scores-claim":
                    await ScoreChange(() => ScoreDesk.Claim(settings));
                    return null;
                case "scores-undo":
                    await ScoreChange(() => ScoreDesk.Undo(Text(0)));
                    return null;
                case "scores-not-mine":
                {
                    int music = Number(0), level = Number(1);
                    bool notMine = args.Length > 2 && args[2] is bool on && on, busy = game != null || launching;
                    await ScoreChange(() => ScoreDesk.SetNotMine(settings, music, level, notMine, busy));
                    return null;
                }
                default: throw new InvalidOperationException("未知的操作：" + ch);
            }
        }

        private Task ImportScoresAsync(string path)
        {
            var settings = cfg;
            var list = songs;
            return ScoreChange(() => ScoreDesk.Import(settings, list, path));
        }

        private async Task ScoreChange(Func<ScoreDesk.Result> change)
        {
            var done = await Task.Run(change);
            if (done.File.Length == 0) PushJine(done.Text);
            else PushJine(done.Text, ("撤销", () => _ = ScoreChange(() => ScoreDesk.Undo(done.File))));
            if (done.Ok) await PushScoresAsync();
        }

        /// <summary>The library shows the same bests, so both are sent.</summary>
        private async Task PushScoresAsync()
        {
            var settings = cfg;
            var list = songs;
            try
            {
                var state = await Task.Run(() =>
                {
                    scoreVersion = PlayerCareer.Book.Version();
                    return ScoreDesk.State(settings, list);
                });
                PushState();
                Push("scores", state);
            }
            catch (Exception ex) when (LocalStore.Recoverable(ex)) { LauncherLog.Write("[scores] " + ex); }
        }

        private void OpenFolder(string folder)
        {
            if (Directory.Exists(folder)) Process.Start(new ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true })?.Dispose();
            else PushJine("找不到文件夹：" + folder);
        }
    }
}
