using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace AmeRuntime.Patches
{
    // Local images outrank leftover stock bundles with the same number.
    // The int overloads already end in these
    // string methods, for the selector, track intro, play HUD and results alike.
    internal static class ChartJackets
    {
        private static JacketIndex _index=new JacketIndex();
        private const int DefaultBudget = 96 * 1024 * 1024;
        private static ResidentImages<JacketIndex.Source,Texture2D> _images = new ResidentImages<JacketIndex.Source,Texture2D>(DefaultBudget);
        private static readonly JacketReadAhead Files = new JacketReadAhead();
        private static AssetBundleManager _bundles;
        private static AccessTools.FieldRef<AssetBundleManager, Dictionary<string,AssetBundle>> _lookup;
        private static AssetBundleRequest _waiting;
        private static JacketIndex.Source _request;
        private static readonly Queue<JacketIndex.Source> Nearby = new Queue<JacketIndex.Source>(5);
        private static int _prepared;
        private static int _decoded, _lastSong = -1, _lastCategory = -1, _lastIndex = -1;
        private static long _changed;
        private static bool _settled, _prefetchFailed;
        private static Texture2D _default,_defaultThumb;
        private static bool _defaultsReady;

        internal static void Install(Harmony h)
        {
            if (StartupLoad.Supported)
                try { _lookup = AccessTools.FieldRefAccess<AssetBundleManager, Dictionary<string,AssetBundle>>("cacheAssetBundleDic"); }
                catch (Exception ex) { AmeLog.Warn("[Artwork] native prefetch unavailable",ex); }
            foreach(var method in new[]{nameof(AssetManager.GetJacketTexture2D),nameof(AssetManager.GetJacketThumbTexture2D)})
                h.Patch(AccessTools.Method(typeof(AssetManager),method,new[]{typeof(string)}),
                    prefix:new HarmonyMethod(typeof(ChartJackets),nameof(Reuse)),
                    postfix:new HarmonyMethod(typeof(ChartJackets),nameof(Resolve)));
        }

        internal static void Publish(JacketIndex index, AssetBundleManager bundles)
        {
            // Old leases may still be displaying a texture. Their pool is
            // released by the last page, never by a newer mount.
            CancelSelection();
            _images = new ResidentImages<JacketIndex.Source,Texture2D>(DefaultBudget);
            _decoded = 0;
            _defaultsReady=false;
            _default=null;
            _defaultThumb=null;
            _index=index;
            int loose=0;
            foreach(var s in index.Sources) if(s.Image!=null) loose++;
            _bundles = bundles;
            _prepared = 0;
            _prefetchFailed = false;
            AmeLog.Info($"[Artwork] mounted jackets={index.Count} looseFiles={loose}");
        }

        internal static bool Missing(AssetManager assets,Texture2D texture)
        {
            if (texture==null || texture.width<=0 || texture.height<=0) return true;
            if (!_defaultsReady)
            {
                _default=assets.LoadAsset<Texture2D>(AssetManager.JacketDummyName);
                _defaultThumb=assets.LoadAsset<Texture2D>(AssetManager.JacketThumbDummyName);
                _defaultsReady=true;
            }
            return texture==_default || texture==_defaultThumb;
        }

        // Reuse only the two concrete jacket keys of a verified AME pack.
        // A fallback to the other size or a dummy never becomes a cache hit
        // for the requested bundle.
        private static bool Reuse(string __0, ref Texture2D __result, out bool __state)
        {
            __state = false;
            var source = _index.Find(__0);
            if (source == null || !_images.TryGet(source,out var image) || image == null) return true;
            __result = image;
            __state = true;
            return false;
        }

        private static void Resolve(AssetManager __instance,string __0,ref Texture2D __result,bool __state)
        {
            try
            {
                if (__state) return;
                var source=_index.Find(__0);
                if (source==null) return;
                if (source.Bundle!=null && !Missing(__instance,__result))
                {
                    Remember(source,__result);
                    return;
                }
                var image=ReadImage(source);
                if (image==null && source.Other.Bundle!=null)
                    image=__instance.LoadAsset<Texture2D>(source.Other.Key);
                if (image==null) image=ReadImage(source.Other);
                if (image!=null) __result=image;
                else if (source.Bundle==null)
                    __result=__instance.LoadAsset<Texture2D>(source.Key.StartsWith("jacket_s/",StringComparison.Ordinal)
                        ? AssetManager.JacketThumbDummyName : AssetManager.JacketDummyName);
            }
            catch (Exception ex) { AmeLog.Warn("[Artwork] kept original jacket",ex); }
        }

        internal static void Retain(PageFlow.Page page)
        {
            if (_index.Count == 0 || page == null || page.Closed) return;
            var songs = Manager.GameManager.SelectMusicID;
            if (songs == null) return;
            var pins = page.Own(new ResidentImages<JacketIndex.Source,Texture2D>.Pins(_images));
            foreach (int song in songs)
            {
                var source = _index.ByNumber(song);
                if (source == null) continue;
                pins.Add(source);
                pins.Add(source.Other);
            }
        }

        internal static void CancelSelection()
        {
            _lastSong = _lastCategory = _lastIndex = -1;
            _settled = false;
            _request = null;
            Nearby.Clear();
            Files.Cancel();
        }

        internal static void Browse(Process.MusicSelectProcess menu)
        {
            if (_index.Count == 0 || menu == null || _prefetchFailed) return;
            try { Advance(menu); }
            catch (Exception ex)
            {
                _prefetchFailed = true;
                CancelSelection();
                AmeLog.Warn("[Artwork] using on-demand jackets",ex);
            }
        }

        private static void Advance(Process.MusicSelectProcess menu)
        {
            int c = menu.CurrentCategorySelect, pos = menu.CurrentMusicSelect;
            var all = menu.CombineMusicDataList;
            if (all == null || c < 0 || c >= all.Count || all[c] == null ||
                pos < 0 || pos >= all[c].Count)
            {
                if (_lastIndex >= 0) CancelSelection();
                return;
            }
            var items = all[c];
            int song = items[pos]?.msDetailData?.musicId ?? 0;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (song != _lastSong || c != _lastCategory || pos != _lastIndex)
            {
                CancelSelection();
                _lastSong = song; _lastCategory = c; _lastIndex = pos;
                _settled = false;
                _changed = now;
                return;
            }
            // Never start IO while the wheel is moving or the frame is long.
            if (now - _changed < System.Diagnostics.Stopwatch.Frequency / 9 ||
                Time.unscaledDeltaTime > 0.021f || _images.NeedsTrim) return;
            // Observe the new cursor before taking a completed Unity request.
            // A change on its completion frame retires the earlier request too.
            if (_waiting != null && _waiting.isDone)
            {
                var request = _waiting;
                var source = _request;
                _waiting = null;
                _request = null;
                if (source != null && request.asset is Texture2D texture && texture != null)
                {
                    Remember(source,texture);
                    ++_prepared;
                }
            }
            if (_settled)
            {
                WarmOne();
                return;
            }
            _settled = true;
            var paths = new List<string>(5);
            void Add(int delta, bool thumb)
            {
                var item = items[(pos + items.Count + delta) % items.Count];
                var source = _index.ByNumber(item?.msDetailData?.musicId ?? 0);
                if (source == null) return;
                if (thumb) source = source.Other;
                if (source.Bundle == null && source.Image == null) source = source.Other;
                if (source.Failed || _images.Contains(source)) return;
                if (source.Bundle != null)
                {
                    if (!Nearby.Contains(source)) Nearby.Enqueue(source);
                }
                else if (source.Image != null && !paths.Contains(source.Image)) paths.Add(source.Image);
            }
            Add(0,false); Add(-1,true); Add(1,true); Add(-1,false); Add(1,false);
            if (paths.Count != 0) Files.Request(paths.ToArray());
        }

        private static void WarmOne()
        {
            if (_lookup == null || _bundles == null || _waiting != null || Nearby.Count == 0) return;
            var source = Nearby.Dequeue();
            if (_images.Contains(source)) return;
            // The game's async wrapper indexes a path including ".png"; the
            // actual dictionary, used by LoadAsset<T>, indexes the stem.
            var cache = _lookup(_bundles);
            string stem = source.Key.Substring(0,source.Key.Length - 4);
            if (cache == null || !cache.TryGetValue(stem, out var bundle) || bundle == null) return;
            string assetName = "Assets/" + ProjectPrefs.GetString("AssetBundleRootDirectory") + source.Key;
            _waiting = bundle.LoadAssetAsync<Texture2D>(assetName);
            _request = source;
        }

        internal static void Maintain(int budgetMiB)
        {
            // A cancelled Unity request cannot be aborted. Drain its last
            // reference without touching .asset or reviving a stale selection.
            if (_request == null && _waiting != null && _waiting.isDone) _waiting = null;
            _images.SetBudget((long)budgetMiB * 1024 * 1024);
            _images.Trim(16);
        }

        internal static string Statistics => $"coverBytes={_images.Bytes} coverBudget={_images.Budget} coverPins={_images.Pinned} coverItems={_images.Count} coverHits={_images.Hits} coverEvicted={_images.Evicted} coverDecoded={_decoded} bundleWarm={_prepared} readAheadHits={Files.Hits}";

        private static Texture2D ReadImage(JacketIndex.Source source)
        {
            string path = source.Image;
            if (path == null || source.Failed) return null;
            if (_images.TryGet(source,out var cached) && cached != null) return cached;
            if (source.Last?.Target is Texture2D alive && alive != null)
            {
                Remember(source,alive);
                return alive;
            }
            Texture2D texture=null;
            try
            {
                byte[] data=Files.Take(path) ?? JacketIndex.ReadBoundedImage(path);
                texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
                if (!ImageConversion.LoadImage(texture,data,true))
                    throw new InvalidDataException("Could not decode the image");
                texture.wrapMode=TextureWrapMode.Clamp;
                texture.name=Path.GetFileNameWithoutExtension(path);
                ++_decoded;
                source.Last = new WeakReference(texture);
                Remember(source,texture);
                AmeLog.Info($"[Artwork] decoded {texture.name} {texture.width}x{texture.height}");
                return texture;
            }
            catch(Exception ex)
            {
                source.Failed=true;
                if (texture!=null) UnityEngine.Object.Destroy(texture);
                AmeLog.Warn("[Artwork] skipped "+Path.GetFileName(path),ex);
                return null;
            }
        }
        private static void Remember(JacketIndex.Source source, Texture2D texture)
        {
            // RGBA estimate including a complete mip chain if present.
            long size = 4L * texture.width * texture.height;
            _images.Put(source, texture, texture.mipmapCount <= 1 ? size : size * 4 / 3);
            _images.Trim(4);
        }
    }
}
