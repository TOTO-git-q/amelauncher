using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Ame.Packages;
using SinMod.ChartImport;

namespace AmeLauncher
{
    internal static class OnlineChartsService
    {
        private static readonly ConcurrentDictionary<string, int> NoteCountCache =
            new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);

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
            if (lib == null) { message = "谱库尚未就绪"; return false; }
            var song = lib.Songs.FirstOrDefault(s => s.id == musicId);
            if (song == null) { message = "未找到该歌曲"; return false; }
            if (!song.Owned || string.IsNullOrWhiteSpace(song.Folder))
            {
                message = "原盘或外部曲包中的歌曲不能直接在此删除";
                return false;
            }

            string packRoot = Path.GetFullPath(MusicLibrary.Pack);
            string folder = Path.GetFullPath(song.Folder);
            if (!folder.StartsWith(packRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                message = "仅允许删除私有谱库 A950 中的歌曲";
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
                message = $"已从私有谱库移除「{song.title}」";
                return true;
            }
            catch (Exception ex)
            {
                message = "删除失败：" + ex.Message;
                return false;
            }
        }

        internal static object[] ProjectConstellationSongs(MusicLibrary lib)
        {
            if (lib?.Songs == null || lib.Songs.Count == 0) return Array.Empty<object>();
            var list = new object[lib.Songs.Count];
            for (int i = 0; i < lib.Songs.Count; i++)
            {
                var t = lib.Songs[i];
                double.TryParse(t.bpm, NumberStyles.Float, CultureInfo.InvariantCulture, out double bpmVal);
                double maxConst = 0;
                int maxNotes = 0;
                string topDesigner = "";
                var lvls = new List<object>(t.levels.Count);
                foreach (var d in t.levels)
                {
                    double.TryParse(d.level, NumberStyles.Float, CultureInfo.InvariantCulture, out double c);
                    if (c >= maxConst)
                    {
                        maxConst = c;
                        if (!string.IsNullOrWhiteSpace(d.designer)) topDesigner = d.designer;
                    }
                    int notes = ReadMa2NoteCount(t.Folder, d.FileName, c);
                    if (notes > maxNotes) maxNotes = notes;
                    lvls.Add(new
                    {
                        index = d.slot,
                        constant = c,
                        text = d.level,
                        designer = d.designer ?? "",
                        notes
                    });
                }

                bool isBase = !t.custom && string.Equals(t.pack, "A000", StringComparison.OrdinalIgnoreCase);
                int versionId = ParseVersionHint(t.pack, t.custom, t.id);
                long mtime = 0;
                if (t.Owned && !string.IsNullOrEmpty(t.Folder))
                {
                    try { mtime = new DirectoryInfo(t.Folder).LastWriteTimeUtc.Ticks / TimeSpan.TicksPerMillisecond; }
                    catch { }
                }

                list[i] = new
                {
                    musicId = t.id,
                    title = t.title ?? "",
                    artist = t.artist ?? "",
                    designer = topDesigner,
                    genre = t.genre ?? "",
                    bpm = bpmVal > 0 ? Math.Round(bpmVal, 1) : 140.0,
                    maxConst = Math.Round(maxConst, 1),
                    maxNotes = maxNotes > 0 ? maxNotes : EstimateNotes(maxConst),
                    dx = t.id >= 10000 && t.id < 100000,
                    hasMovie = t.MovieId.HasValue && t.MovieId.Value > 0,
                    longMusic = false,
                    @base = isBase,
                    category = t.custom ? "custom" : "official",
                    categoryLabel = t.Owned ? "私有谱库 (A950)" : (t.custom ? "自制曲包 (" + t.pack + ")" : "扩展包 (" + t.pack + ")"),
                    pack = t.pack ?? "",
                    packLabel = t.Owned ? "我的谱库 (A950)" : (t.pack ?? ""),
                    packPath = t.Owned ? MusicLibrary.Pack : "",
                    version = t.custom ? "自制" : (t.pack ?? "SDEZ"),
                    versionId,
                    mtime,
                    levels = lvls.ToArray()
                };
            }
            return list;
        }

        internal static object[] BuildPackSummaries(MusicLibrary lib, string packagePath)
        {
            var packs = new List<object>();
            bool ownEnabled = CartridgeSlot.ChartsEnabled;
            var ownSongs = lib?.Songs.Where(s => s.Owned).ToList() ?? new List<Track>();
            if (ownSongs.Count > 0 || Directory.Exists(MusicLibrary.Pack))
            {
                packs.Add(new
                {
                    name = "A950",
                    label = "我的私有谱库 (dist/charts)",
                    @base = false,
                    ours = false,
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
                        label = isA000 ? "游戏本体曲库" : $"卡带扩展包 {grp.Key}（只读挂载）",
                        @base = isA000,
                        ours = true, // Cartridge packs are read-only protected
                        enabled = true,
                        songs = grp.Count(),
                        sampleSongs = grp.Take(3).Select(s => s.title).ToArray()
                    });
                }
            }
            return packs.ToArray();
        }

        private static int ParseVersionHint(string pack, bool custom, int id)
        {
            if (custom) return 99;
            int rem = id % 10000;
            if (rem < 400) return Math.Max(1, rem / 30 + 1);
            if (!string.IsNullOrEmpty(pack) && pack.Length == 4 && int.TryParse(pack.Substring(1), out int pNum))
                return Math.Min(60, 13 + pNum / 15);
            return Math.Min(60, 13 + (rem % 1200) / 30);
        }

        private static int EstimateNotes(double c) =>
            c <= 0 ? 350 : (int)Math.Round(120 + Math.Pow(Math.Max(1.0, c), 2.15) * 4.2);

        private static readonly Regex TRecAllRx = new Regex(@"^T_REC_ALL\s+(\d+)", RegexOptions.Multiline | RegexOptions.Compiled);

        private static int ReadMa2NoteCount(string folder, string fileName, double c)
        {
            if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(fileName)) return EstimateNotes(c);
            string full = Path.Combine(folder, fileName);
            if (NoteCountCache.TryGetValue(full, out int cached)) return cached;
            int count = 0;
            try
            {
                string target = File.Exists(full) ? full : Path.Combine(folder, Path.GetFileNameWithoutExtension(fileName) + "_L.ma2");
                if (File.Exists(target))
                {
                    // T_REC_ALL is in the footer of every .ma2 file (last ~1.5 KB)
                    using (var fs = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        int len = (int)Math.Min(2048, fs.Length);
                        fs.Seek(-len, SeekOrigin.End);
                        byte[] tail = new byte[len];
                        int rd = fs.Read(tail, 0, len);
                        string txt = Encoding.ASCII.GetString(tail, 0, rd);
                        var m = TRecAllRx.Match(txt);
                        if (m.Success && int.TryParse(m.Groups[1].Value, out int parsed) && parsed > 0)
                            count = parsed;
                    }
                }
            }
            catch { }
            if (count <= 0) count = EstimateNotes(c);
            NoteCountCache[full] = count;
            return count;
        }
    }
}
