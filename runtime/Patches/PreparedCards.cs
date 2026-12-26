using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UI.DaisyChainList;
using Object=UnityEngine.Object;

namespace AmeRuntime.Patches
{
    // Only fresh, unactivated cards cross the boundary. Never pool an object
    // that has been shown, bound to a player, decorated, or placed in a list.
    internal static class PreparedCards
    {
        private static readonly Dictionary<int,Queue<ChainObject>> Slots = new Dictionary<int,Queue<ChainObject>>();
        private static GameObject _staging;
        private static bool _enabled;
        internal static bool Enabled => _enabled;
        private static int _made,_taken,_skipped;
        private static long _maxUs,_totalUs;
        private static FieldInfo _source,_decoration;
        private static readonly long Clock=Stopwatch.Frequency;

        internal static void Install(Harmony h)
        {
            bool dual = AmeRuntimeConfig.Current.Display.DualSide;
            if (!StartupLoad.Supported || (!dual && (Environment.GetEnvironmentVariable("AME_DIRECT_PLAY")!="1" ||
                Environment.GetEnvironmentVariable("AME_SESSION_NOTE_CLOCK")!="60"))) return;
            _source=AccessTools.Field(typeof(DaisyChainList),"_originalChainObject");
            _decoration=AccessTools.Field(typeof(DaisyChainList),"_originalSeparateChainObject");
            if (_source?.FieldType!=typeof(ChainObject) || _decoration?.FieldType!=typeof(SeparateBaseChainObject)) return;
            var site=AccessTools.DeclaredMethod(typeof(DaisyChainList),"Initialize",Type.EmptyTypes);
            if(site==null || site.ReturnType!=typeof(void))return;
            h.Patch(site,transpiler:new HarmonyMethod(typeof(PreparedCards),nameof(UseStandby)));
        }

        // The three verified sites create 11 cards, their optional
        // decorations and one spare scroll card. All other Unity instantiation paths are left alone.
        private static IEnumerable<CodeInstruction> UseStandby(IEnumerable<CodeInstruction> original)
        {
            var code=new List<CodeInstruction>(original);
            var sites=new List<CodeInstruction>();
            CodeInstruction ornament=null;
            int ornaments=0;
            foreach (var op in code)
            {
                if(op.opcode!=OpCodes.Call || !(op.operand is MethodInfo call) || call.DeclaringType!=typeof(Object) ||
                   call.Name!=nameof(Object.Instantiate) || !call.IsGenericMethod)
                    continue;
                var p=call.GetParameters();
                if(p.Length!=2 || p[0].ParameterType!=call.ReturnType || p[1].ParameterType!=typeof(Transform))continue;
                if(call.ReturnType==typeof(ChainObject)) sites.Add(op);
                if(call.ReturnType==typeof(SeparateBaseChainObject)) { ++ornaments; ornament=op; }
            }
            _enabled=sites.Count==2 && ornaments==1;
            if (_enabled)
            {
                var take=AccessTools.DeclaredMethod(typeof(PreparedCards),nameof(Take));
                foreach (var site in sites) site.operand=take;
                ornament.operand=AccessTools.DeclaredMethod(typeof(PreparedCards),nameof(TakeDecoration));
            }
            return code;
        }

        private static SeparateBaseChainObject TakeDecoration(SeparateBaseChainObject source,Transform target) =>
            (SeparateBaseChainObject)Take(source,target);

        private static ChainObject Take(ChainObject source,Transform target)
        {
            if (_staging!=null && source!=null && target!=null &&
                Slots.TryGetValue(source.GetInstanceID(),out var queue) && queue.Count!=0)
            {
                var item=queue.Dequeue();
                if(item!=null && item.transform.parent==_staging.transform)
                {
                    // Release from our inactive root on the game's original
                    // call. Awake, OnEnable, setup and list order stay local.
                    item.transform.SetParent(target,false);
                    ++_taken;
                    return item;
                }
            }
            return Object.Instantiate(source,target);
        }

        internal static IEnumerable Prepare(GameObject prefab)
        {
            // Two players: the dual pool already owns these templates and their standby root. Adding them again threw
            // (duplicate key), and ScreenAssets answered by dropping the whole selection prefetch after every track.
            if (!_enabled || prefab==null || !MemoryMaintenance.CanPrefetch || DualTemplates.Count>0) yield break;
            var sources=new List<ChainObject>();
            var counts=new Dictionary<int,int>();
            void Add(ChainObject source,int count)
            {
                if(source==null || source.gameObject.scene.IsValid() || source.transform.IsChildOf(prefab.transform))return;
                int id=source.GetInstanceID();
                if(!counts.ContainsKey(id))
                {
                    if(sources.Count>=8)return;
                    sources.Add(source);
                    Slots.Add(id,new Queue<ChainObject>(count));
                    counts[id]=0;
                }
                counts[id]=Math.Min(24,counts[id]+count);
            }
            foreach(var list in prefab.GetComponentsInChildren<DaisyChainList>(true))
            {
                if (!(list is Monitor.MusicSelect.ChainList.MenuChainList ||
                      list is Monitor.MusicSelect.ChainList.GenreSelectChainList ||
                      list is Monitor.MusicSelect.ChainList.MusicSelectDaisyChainList)) continue;
                Add(_source.GetValue(list) as ChainObject,12);
                Add(_decoration.GetValue(list) as SeparateBaseChainObject,11);
            }
            if (sources.Count==0) { AmeLog.Info("[Prepare] no reusable templates"); yield break; }
            _staging=new GameObject("AmeRuntime.StandbyCards");
            _staging.SetActive(false);
            Object.DontDestroyOnLoad(_staging);
            int settle=3;
            bool recovered=false;
            for(int i=0;i<24;++i)
            {
                foreach(var template in sources)
                {
                    if(_made>=112)yield break;
                    if(template==null || i>=counts[template.GetInstanceID()])continue;
                    yield return null;
                    if (_staging==null || template==null || !MemoryMaintenance.CanPrefetch)yield break;
                    while(Time.unscaledDeltaTime>0.021f || settle>0)
                    {
                        ++_skipped;
                        if (_skipped>90 || !MemoryMaintenance.CanPrefetch)yield break;
                        settle=Math.Max(0,settle-1);
                        yield return null;
                    }
                    if(template==null || _staging==null) yield break;
                    int gc=GC.CollectionCount(0);
                    long start=Stopwatch.GetTimestamp();
                    var item=Object.Instantiate(template,_staging.transform);
                    Slots[template.GetInstanceID()].Enqueue(item);
                    ++_made;
                    long cost=(Stopwatch.GetTimestamp()-start)*1000000L/Clock;
                    int collections=GC.CollectionCount(0)-gc;
                    FrameEvents.Work(1,cost,collections,_made);
                    _totalUs+=cost;
                    _maxUs=Math.Max(_maxUs,cost);
                    // A collection is not representative of per-card cost.
                    // Let the player settle, once. A second spike, pressure
                    // or a slow clone with no collection stops speculative work.
                    if (cost>6000 && (collections==0 || recovered)) yield break;
                    if (collections>0)
                    {
                        if (recovered) yield break;
                        recovered=true;
                        settle=12;
                    }
                    else settle=cost>2000?2:0;
                }
            }
        }

        private static readonly List<ChainObject> DualTemplates = new List<ChainObject>();
        private static int _dualTemplateCursor;

        internal static void BeginDualPool(GameObject prefab)
        {
            if (!_enabled || prefab == null) return;
            DualTemplates.Clear();
            void AddTemplate(ChainObject src)
            {
                if (src == null || src.gameObject.scene.IsValid() || src.transform.IsChildOf(prefab.transform)) return;
                int id = src.GetInstanceID();
                if (!Slots.ContainsKey(id)) Slots.Add(id, new Queue<ChainObject>(32));
                if (!DualTemplates.Contains(src)) DualTemplates.Add(src);
            }
            foreach (var list in prefab.GetComponentsInChildren<DaisyChainList>(true))
            {
                if (!(list is Monitor.MusicSelect.ChainList.MenuChainList ||
                      list is Monitor.MusicSelect.ChainList.GenreSelectChainList ||
                      list is Monitor.MusicSelect.ChainList.MusicSelectDaisyChainList)) continue;
                AddTemplate(_source.GetValue(list) as ChainObject);
                AddTemplate(_decoration.GetValue(list) as SeparateBaseChainObject);
            }
            if (DualTemplates.Count == 0) return;
            if (_staging == null)
            {
                _staging = new GameObject("AmeRuntime.StandbyCards");
                _staging.SetActive(false);
                Object.DontDestroyOnLoad(_staging);
            }
        }

        // Gently stocks up to 28 cards per template across calm non-song frames (enough for two back-to-back song-select opens).
        internal static void StepDualPool()
        {
            if (!_enabled || DualTemplates.Count == 0 || _staging == null || Time.unscaledDeltaTime > 0.020f) return;
            for (int n = 0; n < DualTemplates.Count; n++)
            {
                var tpl = DualTemplates[_dualTemplateCursor++ % DualTemplates.Count];
                if (tpl == null) continue;
                int id = tpl.GetInstanceID();
                if (!Slots.TryGetValue(id, out var q)) { q = new Queue<ChainObject>(32); Slots[id] = q; }
                if (q.Count >= 28) continue;
                var item = Object.Instantiate(tpl, _staging.transform);
                q.Enqueue(item);
                ++_made;
                return;
            }
        }

        internal static void Clear()
        {
            if (!ReferenceEquals(_staging,null) && _staging!=null) Object.Destroy(_staging);
            _staging=null;
            Slots.Clear();
            if (_made>0)
                AmeLog.Info($"[Prepare] cards made={_made} used={_taken} totalUs={_totalUs} maxUs={_maxUs} skipped={_skipped}");
            _made=_taken=_skipped=0;
            _maxUs=_totalUs=0;
        }
    }
}
