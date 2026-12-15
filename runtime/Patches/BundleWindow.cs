using System;
using System.Collections.Generic;

namespace AmeRuntime.Patches
{
    // All requests and their completion callbacks run on Unity's main thread.
    // The final request leaving the waiting queue does not mean it has loaded.
    internal sealed class BundleWindow<T> where T : class
    {
        private struct Slot { public string Name; public T Request; }
        private readonly Queue<string> _waiting;
        private readonly Slot[] _slots;
        private readonly Func<string,T> _start;
        private readonly Func<T,bool> _ready;
        private readonly Action<string,T> _finish;
        internal int Total { get; }
        internal int Completed { get; private set; }

        internal BundleWindow(Queue<string> waiting, int depth, Func<string,T> start,
                              Func<T,bool> ready, Action<string,T> finish)
        {
            _waiting=waiting;
            Total=waiting.Count;
            _slots=new Slot[Math.Min(Total,Math.Max(1,depth))];
            _start=start;
            _ready=ready;
            _finish=finish;
        }

        // A rejected request has a null result, just like an unreadable bundle.
        // Cap work at one completion and one start per slot per frame.
        internal bool Pump()
        {
            for (int i=0;i<_slots.Length;i++)
            {
                ref var slot=ref _slots[i];
                if (slot.Name!=null)
                {
                    if (slot.Request!=null && !_ready(slot.Request)) continue;
                    _finish(slot.Name,slot.Request);
                    slot=default;
                    Completed++;
                }
                if (_waiting.Count==0) continue;
                slot.Name=_waiting.Dequeue();
                slot.Request=_start(slot.Name);
            }
            return Completed==Total;
        }
    }
}
