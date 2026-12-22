using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Ame.Packages;
using SinMod.ChartImport;

namespace AmeLauncher
{
    internal static class OnlineChartsService
    {
        internal static async Task<object> FetchListAsync(IDictionary<string, object> arg)
        {
            try
            {
                string rawUrl = arg != null && arg.TryGetValue("url", out var u) ? u?.ToString() : null;
                string query = arg != null && arg.TryGetValue("query", out var q) ? (q?.ToString() ?? "") : "";
                int sort = arg != null && arg.TryGetValue("sort", out var s) && s != null ? Convert.ToInt32(s) : 0;
                int page = arg != null && arg.TryGetValue("page", out var p) && p != null ? Convert.ToInt32(p) : 0;

                string normalized = OnlineChartClient.NormalizeBaseUrl(rawUrl);
                var items = await OnlineChartClient.FetchListAsync(normalized, query, sort, page, CancellationToken.None).ConfigureAwait(false);
                return new
                {
                    ok = true,
                    apiUrl = normalized,
                    items = items.Select(item => new
                    {
                        id = item.Id,
                        title = item.Title,
                        artist = item.Artist,
                        designer = item.Designer,
                        uploader = item.Uploader,
                        levels = item.Levels,
                        imageUrl = item.ImageUrl
                    }).ToArray()
                };
            }
            catch (Exception ex)
            {
                return new { ok = false, error = ex.Message };
            }
        }

        internal static async Task<object> FetchThumbAsync(string imageUrl)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(imageUrl)) return null;
                var bytes = await OnlineChartClient.FetchImageBytesAsync(imageUrl, CancellationToken.None).ConfigureAwait(false);
                if (bytes == null || bytes.Length == 0) return null;
                string mime = bytes.Length >= 4 && bytes[0] == 0x89 && bytes[1] == 0x50 ? "image/png" : "image/jpeg";
                return "data:" + mime + ";base64," + Convert.ToBase64String(bytes);
            }
            catch { return null; }
        }

        internal static async Task<object> DownloadAndImportAsync(
            string packagePath,
            IDictionary<string, object> arg,
            Action<string, int> reportBusy)
        {
            if (string.IsNullOrWhiteSpace(packagePath))
                return new { ok = false, error = "请先选择游戏目录" };

            string id = arg != null && arg.TryGetValue("id", out var idObj) ? idObj?.ToString() : null;
            if (string.IsNullOrWhiteSpace(id))
                return new { ok = false, error = "缺少谱面 ID" };

            string rawUrl = arg != null && arg.TryGetValue("url", out var u) ? u?.ToString() : null;
            string title = arg != null && arg.TryGetValue("title", out var t) && t != null ? t.ToString() : id;
            var summary = new OnlineChartSummary
            {
                Id = id,
                Title = title,
                Artist = arg != null && arg.TryGetValue("artist", out var a) ? (a?.ToString() ?? "") : "",
                Designer = arg != null && arg.TryGetValue("designer", out var d) ? (d?.ToString() ?? "") : "",
                ImageUrl = arg != null && arg.TryGetValue("imageUrl", out var img) ? (img?.ToString() ?? "") : ""
            };

            string tmpRoot = Path.Combine(LauncherPaths.DistRoot, "cache", "online-tmp", Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Directory.CreateDirectory(tmpRoot);
                string apiUrl = OnlineChartClient.NormalizeBaseUrl(rawUrl);
                reportBusy?.Invoke($"正在下载「{title}」…", 10);

                string downloadedDir = await OnlineChartClient.DownloadChartToFolderAsync(
                    apiUrl, summary, tmpRoot,
                    (p, msg) => reportBusy?.Invoke(msg, Math.Max(5, Math.Min(50, (int)Math.Round(p * 50)))),
                    CancellationToken.None).ConfigureAwait(false);

                reportBusy?.Invoke($"正在转码入库「{title}」…", 65);
                var importReport = await Task.Run(() =>
                {
                    var lib = MusicLibrary.Scan(packagePath);
                    var importer = new ChartImport(packagePath, lib, m => reportBusy?.Invoke(m, 80));
                    string msg = importer.Run(new[] { downloadedDir });
                    return new { importer.Added, importer.Duplicates, importer.Problems, msg };
                }).ConfigureAwait(false);

                if (importReport.Added > 0 || importReport.Duplicates > 0)
                {
                    return new { ok = true, title, message = importReport.msg };
                }
                string err = importReport.Problems.Count > 0 ? importReport.Problems[0] : importReport.msg;
                return new { ok = false, error = err };
            }
            catch (Exception ex)
            {
                return new { ok = false, error = ex.Message };
            }
            finally
            {
                try { if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, true); } catch { }
            }
        }

        internal static bool DeleteOwnedSong(MusicLibrary lib, int musicId, out string message)
        {
            message = "";
            if (lib == null) { message = "谱库还没读完，等一下再删。"; return false; }
            var song = lib.Songs.FirstOrDefault(s => s.id == musicId);
            if (song == null) { message = "这首歌已经不在了。"; return false; }
            if (!song.Owned || string.IsNullOrWhiteSpace(song.Folder))
            {
                message = "这首歌在游戏目录里，启动器不改那里的文件。";
                return false;
            }

            string packRoot = Path.GetFullPath(MusicLibrary.Pack);
            string folder = Path.GetFullPath(song.Folder);
            if (!folder.StartsWith(packRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                message = "这首歌不在我的谱库里，没有删。";
                return false;
            }

            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);

                // Clean unshared cue / jacket files in A950
                bool cueStillUsed = lib.Songs.Any(s => s.Owned && s.id != musicId && s.cue == song.cue);
                if (!cueStillUsed && song.cue > 0)
                {
                    foreach (string rel in MusicLibrary.Pairs(song.cue).Concat(MusicLibrary.Art(song.cue)))
                    {
                        string p = PackagePaths.Under(packRoot, rel);
                        if (File.Exists(p)) File.Delete(p);
                    }
                }
                message = $"已删除「{song.title}」。";
                return true;
            }
            catch (Exception ex)
            {
                message = "删除失败：" + ex.Message;
                return false;
            }
        }

        /// <summary>The library as the pages show it. A number the song files do not have is 0, and the page says so.</summary>
        internal static object[] ProjectConstellationSongs(MusicLibrary lib) => lib.Songs.Select(t =>
        {
            var levels = t.levels.Select(d => new
            {
                index = d.slot,
                constant = Number(d.level),
                text = d.level,
                designer = d.designer ?? "",
                notes = d.Notes
            }).ToArray();
            var top = levels.OrderByDescending(l => l.constant).ThenByDescending(l => l.index).First();
            long mtime = 0;
            if (t.Owned)
            {
                try { mtime = new DirectoryInfo(t.Folder).LastWriteTimeUtc.Ticks / TimeSpan.TicksPerMillisecond; }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
            bool stock = !t.Owned && string.Equals(t.pack, "A000", StringComparison.OrdinalIgnoreCase);
            return (object)new
            {
                musicId = t.id,
                title = t.title ?? "",
                artist = t.artist ?? "",
                designer = levels.OrderByDescending(l => l.constant).Select(l => l.designer).FirstOrDefault(n => n.Length != 0) ?? "",
                genre = t.genre ?? "",
                bpm = Math.Round(Number(t.bpm), 1),
                maxConst = top.constant,
                maxNotes = levels.Max(l => l.notes),
                dx = t.id >= 10000 && t.id < 100000,
                hasMovie = t.HasMovie,
                longMusic = t.Long,
                @base = stock,
                owned = t.Owned,
                category = t.custom ? "custom" : "official",
                pack = t.pack ?? "",
                packLabel = t.Owned ? "我的谱库" : stock ? "游戏本体" : (t.custom ? "自制曲包 " : "扩展包 ") + t.pack,
                version = t.custom ? "自制" : VersionName(t.AddedName),
                versionId = t.custom ? 99 : Math.Max(0, t.Added),
                mtime,
                levels
            };
        }).ToArray();

        private static double Number(string text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && value > 0 ? value : 0;

        // Music.xml writes "maimaDXPLUS" and "FESTiVALPLUS".
        private static string VersionName(string name) =>
            Regex.Replace(name.Replace("maimaDX", "maimai DX"), @"(?<=\w)PLUS$", " PLUS");

        internal static object[] BuildPackSummaries(MusicLibrary lib)
        {
            var packs = new List<object>();
            bool ownEnabled = CartridgeSlot.ChartsEnabled;
            var ownSongs = lib?.Songs.Where(s => s.Owned).ToList() ?? new List<Track>();
            if (ownSongs.Count > 0 || Directory.Exists(MusicLibrary.Pack))
            {
                packs.Add(new
                {
                    name = MusicLibrary.OwnCode,
                    label = "我的谱库",
                    @base = false,
                    owned = true,
                    enabled = ownEnabled,
                    songs = ownSongs.Count,
                    sampleSongs = ownSongs.Take(3).Select(s => s.title).ToArray()
                });
            }

            if (lib?.Songs != null)
            {
                foreach (var grp in lib.Songs.Where(s => !s.Owned).GroupBy(s => s.pack ?? "A000").OrderBy(g => g.Key))
                {
                    bool isA000 = string.Equals(grp.Key, "A000", StringComparison.OrdinalIgnoreCase);
                    packs.Add(new
                    {
                        name = grp.Key,
                        label = isA000 ? "游戏本体" : "游戏目录里的扩展包",
                        @base = isA000,
                        owned = false, // the game folder is only read
                        enabled = true,
                        songs = grp.Count(),
                        sampleSongs = grp.Take(3).Select(s => s.title).ToArray()
                    });
                }
            }
            return packs.ToArray();
        }
    }
}
