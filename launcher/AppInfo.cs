using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;

namespace AmeLauncher
{
    /// <summary>What is installed, read from the files themselves.</summary>
    internal static class AppInfo
    {
        internal const string Release = "P8";

        private static readonly object Gate = new object();
        private static string _kernel = "", _kernelStamp, _game = "", _gameStamp;

        /// <summary>The first 12 digits of the installed kernel's SHA-256, or "".</summary>
        internal static string Kernel
        {
            get
            {
                var file = new FileInfo(Path.Combine(LauncherPaths.RuntimeDir, "ame_kernel.dll"));
                lock (Gate)
                {
                    string stamp = Stamp(file);
                    if (_kernelStamp == stamp) return _kernel;
                    _kernelStamp = stamp;
                    _kernel = "";
                    if (!file.Exists) return _kernel;
                    try
                    {
                        using var sha = SHA256.Create();
                        using var data = file.OpenRead();
                        _kernel = BitConverter.ToString(sha.ComputeHash(data), 0, 6).Replace("-", "").ToLowerInvariant();
                    }
                    catch (Exception ex) when (LocalStore.Recoverable(ex)) { }
                    return _kernel;
                }
            }
        }

        /// <summary>The day the newest of the launcher and its runtime files was built.</summary>
        internal static string Built => new[] { typeof(AppInfo).Assembly.Location, Path.Combine(LauncherPaths.RuntimeDir, "ame_kernel.dll"), Path.Combine(LauncherPaths.RuntimeDir, "AmeRuntime.dll") }
            .Select(p => new FileInfo(p)).Where(f => f.Exists).Select(f => f.LastWriteTime).DefaultIfEmpty().Max().ToString("yyyy-MM-dd");

        /// <summary>"SDEZ 1.70", from the data file the game reads its own version from.</summary>
        internal static string Game(string package)
        {
            if (string.IsNullOrEmpty(package)) return "";
            var file = new FileInfo(Path.Combine(MusicLibrary.Assets(package), "A000", "DataConfig.xml"));
            lock (Gate)
            {
                string stamp = Stamp(file);
                if (_gameStamp == stamp) return _game;
                _gameStamp = stamp;
                _game = "SDEZ";
                try
                {
                    if (!file.Exists) return _game;
                    using var reader = XmlReader.Create(file.FullName, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                    var version = XElement.Load(reader).Element("version");
                    if (version != null) _game = "SDEZ " + (int)version.Element("major") + "." + (int)version.Element("minor");
                }
                catch (Exception ex) when (LocalStore.Recoverable(ex) || ex is ArgumentNullException) { }
                return _game;
            }
        }

        private static string Stamp(FileInfo file) => file.FullName + "|" + (file.Exists ? file.Length + "|" + file.LastWriteTimeUtc.Ticks : "");
    }
}
