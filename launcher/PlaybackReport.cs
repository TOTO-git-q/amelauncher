using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AmeLauncher
{
    // Export a short allow-listed receipt. Never forward raw game/network logs to the web view.
    internal sealed class PlaybackReport
    {
        private static string Location => Path.Combine(LauncherPaths.LogsDir, "playback.txt");
        internal string Warning { get; private set; } = "";
        internal List<string> Lines { get; } = new List<string>();
        private static int Number(string line, string key)
        {
            var m = Regex.Match(line ?? "", @"(?:^|\s)" + key + @"=(\d+)\b");
            return m.Success && int.TryParse(m.Groups[1].Value,out int n) ? n : 0;
        }
        private static string Last(string[] logs,string key) =>
            logs.LastOrDefault(l=>l.IndexOf(key,StringComparison.Ordinal)>=0) ?? "";

        internal static PlaybackReport Build(AmeConfig cfg, string[] kernel, string[] managed, bool restored, uint exit)
        {
            var report = new PlaybackReport();
            var lines = report.Lines;
            lines.Add($"{DateTime.Now:MM-dd HH:mm}　{(exit==0 ? "游戏已结束" : "游戏意外退出")}");
            var d = cfg.Display;
            var game = managed.Where(l=>l.Contains("[Timing] game ")).ToArray();
            var active = managed.Where(l=>l.Contains("[Timing] active ")).ToArray();
            var pipeline=managed.Where(l=>l.Contains("[Timing] pipeline ")).ToArray();
            bool portal = Last(kernel,"SINGULARITY ACTIVE!").Length>0;
            if (game.Length>0) portal = Number(game.Last(),"portal")==1;
            var screen = d.MonitorIndex>0 ? $"第 {d.MonitorIndex} 屏" : "默认屏幕";
            if (d.SelfHealW>0) screen += $" · {d.SelfHealW} × {d.SelfHealH} · {d.SelfHealHz} Hz";
            bool portrait=d.MonitorIndex>0 && d.SelfHealH>d.SelfHealW && d.SelfHealW>0;
            string mode = portal ? "竖屏接管" : portrait ? "原生竖屏" : "窗口显示";
            lines.Add($"{screen} · {mode}" + (d.MonitorIndex>0 ?
                (!restored?" · 请检查方向":portal?" · 已恢复":" · 方向正常"):""));
            if (d.Singularity && d.ExoskeletonV6 && d.MonitorIndex>0 && !portal && game.Length>0)
                report.Warning = "未能接管竖屏，请确认游戏屏幕。";

            string ready = Last(kernel,"AudioExo Ready ");
            string started = Last(kernel,"AudioExo Start ");
            int rate=Number(ready,"rate"), channels=Number(ready,"channels");
            if (started.Contains("mode=RECOVERY") && started.Contains("hr=0x00000000"))
                lines.Add("启动时播放设备不可用，已请求在原设备上恢复");
            else if (rate>0 && started.Contains("hr=0x00000000"))
            {
                string kind = started.Contains("mode=EXCL") ? "独占" : "共享";
                string output = channels==2 ? "双声道" : $"{channels} 声道";
                int latency=Number(ready,"latencyUs"), capacity=Number(ready,"frames");
                string audio = $"{kind}音频 · {output} · {rate/1000.0:0.#} kHz";
                if (latency>0) audio += $" · 流延迟 {latency/1000.0:0.##} ms";
                if (capacity>0) audio += $" · 缓冲 {capacity} 帧";
                lines.Add(audio);
            }
            else if (!string.IsNullOrEmpty(Last(kernel,"AudioExo Initialize failed")) ||
                     (started.Length>0 && !started.Contains("hr=0x00000000")))
            {
                report.Warning = "声音输出失败，请检查默认播放设备。";
                lines.Add(report.Warning);
            }
            else lines.Add("没有取得声卡读数");
            var library=Last(managed,"[Library] selection local=");
            int mounted=Number(library,"mounted"), available=Number(library,"local");
            if (mounted>0 && available<=mounted)
            {
                lines.Add($"自制谱 · 选曲列表收录 {available} / {mounted} 首，共 {Number(library,"charts")} 张谱面");
                if (available<mounted && report.Warning=="")
                    report.Warning="有自制谱未进入选曲列表，请查看谱库提示。";
            }
            if (LibraryMount.Excluded>0)
                lines.Add($"自制谱 · 已隔离 {LibraryMount.Excluded} 首，详见 logs/chart-check.txt。修好后下次启动会自动恢复。");
            int covers=0,videos=0,missing=0;
            foreach(string entry in managed)
            {
                if(!entry.Contains("[Artwork] song=")) continue;
                if(entry.Contains(" background=jacket ")) covers++;
                else if(entry.Contains(" background=video")) videos++;
                else if(entry.Contains(" background=default")) missing++;
            }
            if(covers+videos+missing>0)
                lines.Add($"打歌背景 · 歌曲封面 {covers} 首 · 视频 {videos} 首" +
                    (missing>0 ? $" · 未找到封面 {missing} 首" : ""));
            if (game.Length>0)
            {
                var samples = active.Length>0 ? active : game;
                long entryLate=managed.Where(l=>l.Contains("[Timing] entry ")).Sum(s=>(long)Number(s,"over25"));
                long removed=pipeline.Sum(s=>(long)Number(s,"hidRemoved"));
                // Per-song deltas exclude menu and entry. Use the last cumulative
                // counts for the receipt, including faults that predate song one.
                var lastAudio=pipeline.LastOrDefault() ?? "";
                long lost=lastAudio.Contains(" audioLostTotal=") ? Number(lastAudio,"audioLostTotal")
                    : pipeline.Sum(s=>(long)Number(s,"audioLost"));
                long recovered=lastAudio.Contains(" audioRecoveredTotal=") ? Number(lastAudio,"audioRecoveredTotal")
                    : pipeline.Sum(s=>(long)Number(s,"audioRecovered"));
                long count=samples.Sum(s=>(long)Number(s,"present"));
                long late=samples.Sum(s=>(long)Number(s,"over25"));
                long reports=active.Sum(s=>(long)Number(s,"reports"));
                long gaps=active.Sum(s=>(long)Number(s,"gaps16"));
                long failures=active.Sum(s=>(long)Number(s,"writeFailures"));
                long empty=active.Sum(s=>(long)Number(s,"emptyPolls"));
                long rejected=game.Sum(s=>(long)Number(s,"failed"));
                long background=game.Sum(s=>(long)Number(s,"background"));
                long checks=game.Sum(s=>(long)Number(s,"focusChecks"));
                var focus=managed.Where(l=>l.Contains("[Timing] focus ")).ToArray();
                long frontLate=focus.Sum(s=>(long)Number(s,"frontLate"));
                long backLate=focus.Sum(s=>(long)Number(s,"backLate"));
                bool delayedInBackground=background>0 && (focus.Length==0 || backLate>frontLate);
                int completed=managed.Count(s=>s.Contains("[Flow] ResultProcess"));
                if(count>0)
                {
                    lines.Add($"完成 {completed} 首 · {count:N0} 次画面提交中有 {late:N0} 次间隔超过 25 ms");
                    if(late*100>count && report.Warning=="")
                        report.Warning=delayedInBackground ? "游戏曾在后台运行。再次双击 AmeLauncher 可回到游戏。"
                                                    : "画面有停顿，请检查游戏屏幕上是否有浮窗。";
                }
                if (entryLate>0) lines.Add($"进歌交接另有 {entryLate} 次提交间隔超过 25 ms");
                if (checks>0 && background>0) lines.Add($"打歌时每秒检查一次，{checks} 次中有 {background} 次游戏在后台");
                if (focus.Length>0 && frontLate+backLate>0)
                    lines.Add($"游戏更新间隔超过 25 ms · 前台约 {frontLate:N0} 次 · 后台约 {backLate:N0} 次");
                if (rejected>0) lines.Add($"画面提交失败 {rejected} 次");
                if (removed>0) lines.Add($"USB 手台断开 {removed} 次，请检查连接");
                else if (reports>0)
                    lines.Add(gaps==0 ? "手台持续上报，未见超过 16 ms 的中断" : $"手台上报间隔超过 16 ms 共 {gaps} 次");
                else if (active.Length>0) lines.Add("本局没有收到 USB 手台数据");
                if (empty>0) lines.Add($"发现音频缓冲已空 {empty} 次");
                if (lost+recovered>0)
                {
                    lines.Add($"播放设备失效 {lost} 次 · 原设备恢复共享播放 {recovered} 次");
                    if (lost>recovered && Number(lastAudio,"audioActive")==0)
                        report.Warning="播放设备尚未恢复，请重新连接原设备。";
                }
                if (failures>0)
                {
                    if (recovered==0 && report.Warning=="") report.Warning="音频写入出现异常，请检查播放设备。";
                    lines.Add($"音频写入失败 {failures} 次");
                }
            }
            else lines.Add(managed.Any(s=>s.Contains("[Flow] GameProcess"))
                ? "本次打歌记录不完整" : "本次没有进入打歌环节");
            if (!restored) report.Warning="未能确认屏幕恢复，请检查显示器。";
            if(report.Warning!="" && !lines.Contains(report.Warning)) lines.Add(report.Warning);
            return report;
        }

        internal void Save()
        {
            try { File.WriteAllLines(Location,Lines,new UTF8Encoding(true)); }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
        }

        internal static string[] Load()
        {
            try
            {
                var file=new FileInfo(Location);
                if (file.Exists && file.Length<8192) return File.ReadAllLines(Location,Encoding.UTF8);
            }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
            return Array.Empty<string>();
        }
    }
}
