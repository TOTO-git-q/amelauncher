using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Ame.Packages;

namespace AmeLauncher
{
    /// <summary>
    /// Which plugins the running game has on, as its plugin host reports them in the session log each time they change.
    /// A switch in the launcher is a wish; this is what came of it.
    /// </summary>
    internal sealed class RunningMods
    {
        private static readonly Regex Report = new Regex(@"\[ModHost\] \d+/\d+ enabled plugins running: ?(?<ids>.*)$", RegexOptions.CultureInvariant);
        private static readonly Regex Failure = new Regex(@"\[ModHost\] Failed loading plugin (?<id>[\w.-]+)", RegexOptions.CultureInvariant);

        private readonly string _path;
        private long _read;

        /// <summary>Null until the game reports for the first time.</summary>
        internal HashSet<string> Ids { get; private set; }
        internal readonly HashSet<string> Failed = new HashSet<string>(PackagePaths.Names);

        internal RunningMods(string log) { _path = log; }

        /// <summary>Reads what the log gained since the last call.</summary>
        /// <returns>True when a plugin started, stopped or failed.</returns>
        internal bool Poll()
        {
            try
            {
                using var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (file.Length <= _read) return false;
                file.Seek(_read, SeekOrigin.Begin);
                var data = new byte[(int)Math.Min(file.Length - _read, 8 * 1024 * 1024)];
                int have = 0;
                for (int n; have < data.Length && (n = file.Read(data, have, data.Length - have)) > 0; have += n) { }
                // The last line may still be in the middle of being written.
                int end = have == 0 ? 0 : Array.LastIndexOf(data, (byte)'\n', have - 1) + 1;
                if (end == 0) return false;
                _read += end;
                return Take(Encoding.UTF8.GetString(data, 0, end));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
        }

        internal bool Take(string text)
        {
            bool changed = false;
            foreach (string line in text.Split('\n'))
            {
                if (line.IndexOf("[ModHost]", StringComparison.Ordinal) < 0) continue;
                var failure = Failure.Match(line);
                if (failure.Success) changed |= Failed.Add(failure.Groups["id"].Value);
                var report = Report.Match(line.TrimEnd());
                if (!report.Success) continue;
                var now = new HashSet<string>(report.Groups["ids"].Value.Split(',').Select(s => s.Trim()).Where(s => s.Length != 0), PackagePaths.Names);
                if (Ids == null || !Ids.SetEquals(now)) { Ids = now; changed = true; }
            }
            return changed;
        }
    }
}
