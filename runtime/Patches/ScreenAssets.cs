using System;
using System.Collections;
using System.Diagnostics;
using MAI2.Util;
using Manager;
using UnityEngine;

namespace AmeRuntime.Patches
{
    // A source page may prepare its immediate successors. The game's normal
    // Resources.Load call still owns activation and may get there first.
    // Never wait or activate a future screen. Standby templates have no player data.
    internal sealed class ScreenAssets
    {
        internal static readonly ScreenAssets Entry = new ScreenAssets(
            "Process/Common/CommonProcess", "Process/Advertise/AdvertiseProcess", "Process/Entry/EntryProcess");
        internal static readonly ScreenAssets Selection = new ScreenAssets("Process/MusicSelect/MusicSelectProcess");
        internal static readonly ScreenAssets Song = new ScreenAssets(
            "Process/TrackStart/TrackStartProcess", "Process/Game/GameProcess");
        internal static readonly ScreenAssets Result = new ScreenAssets("Process/Result/ResultProcess");
        internal static bool Enabled { private get; set; }

        private readonly string[] _paths;
        private readonly GameObject[] _held;
        private IEnumerator _work;
        private object _source;

        private ScreenAssets(params string[] paths)
        {
            _paths=paths;
            _held=new GameObject[paths.Length];
        }

        internal void Begin(object source=null)
        {
            if (!Enabled) return;
            Release();
            _source=source;
            _work=Prepare();
        }

        // One Unity callback advances each pending request at most once
        // per frame. No queue runs during play.
        internal static void Tick(bool canPrefetch)
        {
            if (!canPrefetch) return;
            if (Entry._work!=null) Entry.Advance();
            if (Selection._work!=null) Selection.Advance();
            if (Song._work!=null) Song.Advance();
            if (Result._work!=null) Result.Advance();
        }

        private void Advance()
        {
            try
            {
                if (!_work.MoveNext()) Stop(_source);
            }
            catch (Exception ex)
            {
                Release();
                AmeLog.Warn("[Startup] using on-demand UI assets",ex);
            }
        }

        // An outgoing page can release after a new instance has started.
        internal void Stop(object source=null)
        {
            if (!ReferenceEquals(_source,source)) return;
            (_work as IDisposable)?.Dispose();
            _work=null;
            _source=null;
        }

        internal static void TrackReady()
        {
            Song.Release();
            // The template already loaded for results may bridge an unload.
            // Cancel remaining work before the first gameplay update.
            Result.Stop(Result._source);
        }

        // The prefabs stay reachable through the intervening unload. Only
        // the destination (or a return to entry/title) drops those references.
        internal void Release()
        {
            Stop(_source);
            if (this==Selection && PreparedCards.Enabled && !DualSide.Enabled) PreparedCards.Clear();
            Array.Clear(_held,0,_held.Length);
        }

        private IEnumerator Prepare()
        {
            yield return null; // let the source finish initializing first
            int loaded=0;
            for (int i=0;i<_paths.Length;i++)
            {
                var request=Resources.LoadAsync<GameObject>(_paths[i]);
                if (request==null) continue;
                while (!request.isDone) yield return null;
                _held[i]=request.asset as GameObject;
                if (_held[i]!=null) loaded++;
                yield return null;
            }
            if (this!=Entry)
            {
                string name=this==Song ? "track screens" : this==Result ? "result screen" : "selection screen";
                AmeLog.Info($"[Assets] prepared {name}={loaded}/{_paths.Length}");
                // Prefetch only a plain prefab, in sequence after the essential
                // screens. Its normal Awake and score binding stay on Result.
                if (this==Song && MemoryMaintenance.CanPrefetch) Result.Begin(_source);
                if (this==Selection) foreach(var frame in PreparedCards.Prepare(_held[0])) yield return frame;
                yield break;
            }

            // The original slot constructor resolves sprites and fallback
            // maps. Keep none of its mutable data. Each monitor still creates
            // its own slots. Yield after half a millisecond of work.
            int maps=0;
            var data=Singleton<DataManager>.Instance;
            long slice=Stopwatch.GetTimestamp();
            foreach (var map in data.GetMapDatas())
            {
                var color=data.GetMapColorData(map.Value.ColorId.id);
                if (color!=null)
                {
                    new CharacterSlotData(map.Key,color.Color,color.ColorDark);
                    maps++;
                }
                if (Stopwatch.GetTimestamp()-slice>=Stopwatch.Frequency/2000)
                {
                    yield return null;
                    slice=Stopwatch.GetTimestamp();
                }
            }
            AmeLog.Info($"[Startup] prepared UI prefabs={loaded}/{_paths.Length} map sets={maps}");
        }
    }
}
