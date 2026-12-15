using System;
using System.Collections.Generic;

namespace AmeRuntime.Patches
{
    // Strong references belong to this cache or to the page that requested
    // a lease. Dropping a cache entry does not invalidate an image displayed
    // by a game-owned RawImage or Sprite. Unity reclaims unused assets itself.
    internal sealed class ResidentImages<TKey, TValue> where TValue : class
    {
        private sealed class Item
        {
            internal TKey Key;
            internal TValue Image;
            internal long Size;
            internal int Pins;
            internal bool Frequent;
            internal LinkedListNode<Item> Node;
        }

        internal sealed class Pins : IDisposable
        {
            private ResidentImages<TKey,TValue> _owner;
            private readonly HashSet<TKey> _keys = new HashSet<TKey>();
            internal Pins(ResidentImages<TKey,TValue> owner) => _owner = owner;
            internal void Add(TKey key)
            {
                if (_owner != null && _keys.Add(key)) _owner.Pin(key);
            }
            public void Dispose()
            {
                var owner = _owner;
                _owner = null;
                if (owner == null) return;
                foreach (var key in _keys) owner.Unpin(key);
                _keys.Clear();
            }
        }

        private readonly Dictionary<TKey,Item> _items = new Dictionary<TKey,Item>();
        private readonly LinkedList<Item> _cold = new LinkedList<Item>(), _hot = new LinkedList<Item>();
        private long _hotBytes;
        internal long Budget { get; private set; }
        internal long Bytes { get; private set; }
        internal int Count => _items.Count;
        internal int Evicted { get; private set; }
        internal int Hits { get; private set; }
        internal int Pinned { get; private set; }
        internal bool NeedsTrim => Bytes > Budget && (_cold.Count != 0 || _hot.Count != 0);
        internal ResidentImages(long budget) => SetBudget(budget);
        internal void SetBudget(long bytes) => Budget = Math.Max(0, bytes);

        private void Dequeue(Item value)
        {
            if (value.Node.List == null) return;
            if (value.Frequent) _hotBytes -= value.Size;
            value.Node.List.Remove(value.Node);
        }

        private void Queue(Item item)
        {
            if (item.Pins != 0 || item.Image == null) return;
            (item.Frequent ? _hot : _cold).AddFirst(item.Node);
            if (item.Frequent) _hotBytes += item.Size;
        }

        private Item GetOrAdd(TKey key)
        {
            if (_items.TryGetValue(key, out var item)) return item;
            item = new Item { Key = key };
            item.Node = new LinkedListNode<Item>(item);
            _items.Add(key, item);
            return item;
        }

        internal bool Contains(TKey key) => _items.TryGetValue(key, out var item) && item.Image != null;
        internal bool TryGet(TKey key, out TValue image)
        {
            if (!_items.TryGetValue(key, out var item) || item.Image == null)
            {
                image = null;
                return false;
            }
            ++Hits;
            image = item.Image;
            Dequeue(item);
            item.Frequent = true;
            Queue(item);
            return true;
        }

        internal void Put(TKey key, TValue image, long size)
        {
            if (image == null || size <= 0) throw new ArgumentException("Missing image or size");
            var item = GetOrAdd(key);
            Dequeue(item);
            Bytes += size - item.Size;
            item.Image = image;
            item.Size = size;
            Queue(item);
        }

        private void Pin(TKey key)
        {
            var item = GetOrAdd(key);
            if (item.Pins++ != 0) return;
            Dequeue(item);
            ++Pinned;
        }

        private void Unpin(TKey key)
        {
            if (!_items.TryGetValue(key, out var item) || item.Pins == 0 || --item.Pins != 0) return;
            --Pinned;
            if (item.Image == null) _items.Remove(key);
            else Queue(item);
        }

        // At most 'steps' list operations per call. No walk of the catalogue.
        // A frequently read image gets a second chance, never a permanent slot.
        internal int Trim(int steps)
        {
            int dropped = 0;
            while (steps-- > 0 && NeedsTrim)
            {
                if (_hotBytes > Budget - Budget / 4 && _hot.Last != null)
                {
                    var demoted = _hot.Last.Value;
                    Dequeue(demoted);
                    demoted.Frequent = false;
                    Queue(demoted);
                    continue;
                }
                var item = (_cold.Last ?? _hot.Last).Value;
                Dequeue(item);
                Bytes -= item.Size;
                _items.Remove(item.Key);
                ++Evicted;
                ++dropped;
            }
            return dropped;
        }
    }
}
