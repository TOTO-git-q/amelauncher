using System;
using System.IO;
using System.Text;
using System.Threading;

namespace AmeRuntime
{
    public static class AmeLog
    {
        private static readonly object Gate = new object();
        private static string _logPath;
        private static int _problems;

        /// <summary>WARN and ERROR lines so far. Boot compares it across install to report an honest status.</summary>
        public static int ProblemCount => Volatile.Read(ref _problems);

        public static void Init(string rootDir)
        {
            try
            {
                string logDir = string.IsNullOrWhiteSpace(rootDir)
                    ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs")
                    : Path.Combine(rootDir, "logs");
                Directory.CreateDirectory(logDir);
                _logPath = Path.Combine(logDir, "ame_runtime.log");
                File.WriteAllText(_logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [INFO] AmeRuntime initialized (PID={System.Diagnostics.Process.GetCurrentProcess().Id})\r\n", new UTF8Encoding(false));
            }
            catch { }
        }

        public static void Info(string msg) => Write("INFO", msg);
        public static void Warn(string msg) => Write("WARN", msg);
        public static void Warn(string msg, Exception ex) => Write("WARN", msg + ": " + Describe(ex));
        public static void Error(string msg, Exception ex = null)
        {
            if (ex == null) { Write("ERROR", msg); return; }
            Exception root = ex;
            while (root.InnerException != null) root = root.InnerException;
            Write("ERROR", msg + ": " + Describe(ex) + "\r\n" + root.StackTrace);
        }

        /// <summary>
        /// The whole cause chain on one line. Wrappers such as HarmonyException ("IL Compile Error")
        /// and TargetInvocationException keep the real reason in InnerException.
        /// </summary>
        public static string Describe(Exception ex)
        {
            var sb = new StringBuilder();
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                if (sb.Length > 0) sb.Append(" <- ");
                sb.Append(e.GetType().Name).Append(": ").Append(e.Message.Trim());
            }
            return sb.ToString();
        }

        private static void Write(string level, string msg)
        {
            if (level != "INFO") Interlocked.Increment(ref _problems);
            if (string.IsNullOrEmpty(_logPath)) return;
            try
            {
                lock (Gate)
                {
                    File.AppendAllText(_logPath, $"[{DateTime.Now:HH:mm:ss.fff}] [{level}] {msg}\r\n", new UTF8Encoding(false));
                }
            }
            catch { }
        }
    }
}
