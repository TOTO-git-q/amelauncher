using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
#if !AME_DESKTOP
using AmeRuntime;
#endif

namespace Ame.Packages
{
    /// <summary>
    /// Bests this computer holds for an account until the account's own data, as the server sends it at login,
    /// shows them. A receipt is not proof: a row leaves only when a login download already holds it, so a failed,
    /// interrupted or silently dropped upload is sent again at that account's next login. A row the server
    /// accepted <see cref="MaxSends"/> times and still does not show is marked refused: it stays on file and is
    /// sent again only once the best improves. The game writes this file, on its main thread; the launcher reads it.
    /// </summary>
    internal sealed class ScoreLedger
    {
        internal sealed class Row
        {
            internal string Server = "";
            internal ulong User;
            internal ChartScore Score;
            internal int Sends;
            internal bool Uploaded, Refused;
        }

        private readonly string _path;
        private const int MaxSends = 3;
        private readonly List<Row> _rows = new List<Row>();
        private readonly Action<string, Exception> _warn;

        internal ScoreLedger(string path, Action<string, Exception> warn)
        {
            _path = path;
            _warn = warn;
            if (!File.Exists(_path)) return;
            try { _rows.AddRange(Read(_path)); }
            catch (Exception ex)
            {
                // Keep the unreadable file for inspection and start empty rather than overwrite it.
                string aside = _path + ".unreadable-" + DateTime.UtcNow.Ticks;
                try { File.Move(_path, aside); } catch { }
                _warn("[ScoreLedger] unreadable, moved to " + Path.GetFileName(aside), ex);
            }
        }

        internal int Count => _rows.Count;

        /// <summary>Notes a best. False when the ledger already holds one as good.</summary>
        internal bool Record(string server, ulong user, ChartScore best)
        {
            var row = Find(server, user, best.Music, best.Level);
            if (row == null)
            {
                row = new Row { Server = server, User = user, Score = best.Copy() };
                _rows.Add(row);
            }
            else if (!row.Score.Raise(best)) return false;
            row.Sends = 0;
            row.Uploaded = row.Refused = false;
            if (row.Score.At.Length == 0) row.Score.At = ScoreBook.Now();
            Save();
            return true;
        }

        internal List<Row> Of(string server, ulong user) => _rows.FindAll(r => r.User == user && r.Server == server);

        /// <summary>
        /// After a login compare: rows the server already shows leave; rows it accepted <see cref="MaxSends"/> times
        /// without keeping are marked refused. Returns the rows to send again.
        /// </summary>
        internal List<Row> Settle(List<Row> held, List<Row> missing)
        {
            bool changed = held.Count != 0;
            foreach (var row in held) _rows.Remove(row);
            var resend = new List<Row>();
            foreach (var row in missing)
            {
                if (row.Refused) continue;
                if (row.Sends < MaxSends) { resend.Add(row); continue; }
                row.Refused = changed = true;
                _warn($"[ScoreLedger] server accepted music={row.Score.Music} level={row.Score.Level} {row.Sends} times but never kept it; not sent again until it improves", null);
            }
            if (changed) Save();
            return resend;
        }

        /// <summary>The server accepted a profile carrying these rows; the next login checks it kept them.</summary>
        internal void Sent(List<Row> rows)
        {
            foreach (var row in rows) { row.Sends++; row.Uploaded = true; }
            Save();
        }

        /// <summary>The server accepted the result screen's profile upload that carried this chart.</summary>
        internal void Accepted(string server, ulong user, int music, int level)
        {
            var row = Find(server, user, music, level);
            if (row == null || row.Uploaded) return;
            row.Uploaded = true;
            Save();
        }

        /// <summary>Forgets a chart. Only while no game is running: the game keeps this list in memory.</summary>
        internal void Forget(int music, int level, Func<Row, bool> mine)
        {
            if (_rows.RemoveAll(r => r.Score.Music == music && r.Score.Level == level && mine(r)) != 0) Save();
        }

        private Row Find(string server, ulong user, int music, int level) =>
            _rows.Find(r => r.User == user && r.Server == server && r.Score.Music == music && r.Score.Level == level);

        internal static List<Row> Read(string path)
        {
            var root = AmeJson.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject;
            if (root == null || !root.TryGet("rows", out object list) || !(list is List<object>)) throw new FormatException("no rows");
            return Json.Objects(root, "rows").Select(o =>
            {
                var row = new Row
                {
                    Server = Json.Text(o, "server"), User = Json.ULong(o, "userId"), Sends = (int)Json.Long(o, "sends"),
                    Uploaded = Json.Flag(o, "uploaded"), Refused = Json.Flag(o, "refused"),
                    Score = new ChartScore
                    {
                        Music = (int)Json.Long(o, "musicId"), Level = (int)Json.Long(o, "level"),
                        Achievement = (uint)Json.Long(o, "achievement"), Dx = (uint)Json.Long(o, "dxScore"),
                        Combo = (int)Json.Long(o, "combo"), Sync = (int)Json.Long(o, "sync"), At = Json.Text(o, "at"),
                    },
                };
                if (row.User == 0 || row.Score.Music <= 0) throw new FormatException("a row has no account or chart");
                return row;
            }).ToList();
        }

        private void Save()
        {
            var root = new JsonObject();
            root.Set("version", Json.Number(1));
            root.Set("rows", _rows.Select(r =>
            {
                var o = new JsonObject();
                o.Set("server", r.Server);
                o.Set("userId", Json.Number(r.User));
                o.Set("musicId", Json.Number(r.Score.Music));
                o.Set("level", Json.Number(r.Score.Level));
                o.Set("achievement", Json.Number(r.Score.Achievement));
                o.Set("dxScore", Json.Number(r.Score.Dx));
                o.Set("combo", Json.Number(r.Score.Combo));
                o.Set("sync", Json.Number(r.Score.Sync));
                o.Set("sends", Json.Number(r.Sends));
                if (r.Uploaded) o.Set("uploaded", true);
                if (r.Refused) o.Set("refused", true);
                o.Set("at", r.Score.At);
                return (object)o;
            }).ToList());
            try { ScoreBook.Replace(_path, AmeJson.Write(root)); }
            catch (Exception ex) { _warn("[ScoreLedger] save failed", ex); }
        }
    }
}
