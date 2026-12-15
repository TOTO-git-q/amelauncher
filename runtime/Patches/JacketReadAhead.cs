using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace AmeRuntime.Patches
{
    // Only plain files cross the thread boundary. One worker, one replaceable
    // batch and at most 8 MiB of completed buffers. Never lock around file IO.
    internal sealed class JacketReadAhead
    {
        private readonly object _gate = new object();
        private readonly Dictionary<string,byte[]> _ready = new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        private readonly Func<string,byte[]> _read;
        private string[] _next;
        private int _version;
        private bool _reading;
        internal int Hits { get; private set; }
        internal JacketReadAhead(Func<string,byte[]> read = null) => _read = read ?? JacketIndex.ReadBoundedImage;

        internal void Cancel()
        {
            lock (_gate)
            {
                ++_version;
                _next = null;
                _ready.Clear();
            }
        }

        internal void Request(string[] paths)
        {
            lock (_gate)
            {
                ++_version;
                _next = paths;
                _ready.Clear();
                if (_reading) return;
                _reading = ThreadPool.QueueUserWorkItem(Read);
            }
        }

        internal byte[] Take(string path)
        {
            lock (_gate)
            {
                if (!_ready.TryGetValue(path, out var data)) return null;
                _ready.Remove(path);
                ++Hits;
                return data;
            }
        }

        private void Read(object ignored)
        {
            while (true)
            {
                string[] paths;
                int version;
                lock (_gate)
                {
                    if (_next == null) { _reading = false; return; }
                    paths = _next;
                    version = _version;
                    _next = null;
                }
                int left = 8 * 1024 * 1024;
                foreach (string path in paths)
                {
                    if (left <= 0 || version != Volatile.Read(ref _version)) break;
                    try
                    {
                        var data = _read(path);
                        if (data == null || data.Length > left) continue;
                        lock (_gate)
                        {
                            if (version != _version) break;
                            _ready[path] = data;
                            left -= data.Length;
                        }
                    }
                    catch (Exception) { /* speculative read only; normal loader owns error reporting */ }
                }
            }
        }
    }
}
