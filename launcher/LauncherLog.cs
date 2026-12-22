using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace AmeLauncher
{
    /// <summary>What went wrong in the launcher itself: logs\launcher.log, at most two files of 256 KB.</summary>
    internal static class LauncherLog
    {
        private static readonly object Gate = new object();

        internal static void Write(string text)
        {
            lock (Gate)
                try
                {
                    string path = Path.Combine(LocalStore.DirectoryFor("logs"), "launcher.log");
                    if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024)
                    {
                        File.Copy(path, Path.ChangeExtension(path, ".prev.log"), true);
                        File.Delete(path);
                    }
                    // A card number never goes into a log.
                    File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + Regex.Replace(text ?? "", @"\d{20}", "****") + Environment.NewLine, new UTF8Encoding(false));
                }
                catch (Exception ex) when (LocalStore.Recoverable(ex)) { }
        }
    }
}
