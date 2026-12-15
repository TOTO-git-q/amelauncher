using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Ame.Packages;
using HarmonyLib;
using MAI2.Util;
using Manager;
using UnityEngine;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// Every option pack may carry its own AssetBundleImages master manifest, and stock OptionDataManager keeps only
    /// the one from the last pack it scans. When that pack was built for another data version, its list replaces the
    /// base one: the user's option\N100 lists 12,906 bundles against A000's 13,331, so 1,412 bundles only A000 lists
    /// (a 1.70 song's jacket, three area maps, hundreds of icons, frames and characters) never load and show as
    /// placeholders, while 577 bundles N100 lists do not exist on disk and fail.
    /// AME loads the union of every pack's manifest, limited to bundles that exist on disk, each name once (the file
    /// itself still resolves through stock OptionDataManager, so a later pack's copy wins exactly as before).
    /// </summary>
    internal static class AssetManifestUnion
    {
        private const string ManifestName = "AssetBundleImages";
        private static Sprite _localGenre;
        private const string LocalTitle = "UI_CMN_TabTitle_SelfMade";

        internal static void Install(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(AssetBundleManager), "LoadAllAssetBundle"),
                prefix: new HarmonyMethod(typeof(AssetManifestUnion), nameof(LoadAllPrefix)));
            h.Patch(AccessTools.Method(typeof(Monitor.MusicSelectMonitor), "Initialize", new[] { typeof(int),typeof(bool) }),
                postfix: new HarmonyMethod(typeof(AssetManifestUnion), nameof(AddLocalGenre)));
            AmeLog.Info("AssetManifestUnion installed (asset bundles from every option pack's manifest).");
        }

        // The stock genre enum omits the local pack's tab. Keep an existing
        // plugin-provided title, or use the cabinet owner's original PNG.
        private static void AddLocalGenre(Dictionary<int,Sprite> ____genreSprite)
        {
            try
            {
                if (____genreSprite==null || (____genreSprite.TryGetValue(150,out var old) && old!=null)) return;
                var info = Singleton<DataManager>.Instance.GetMusicGenre(150);
                if (info == null || !string.Equals(info.FileName,LocalTitle,StringComparison.OrdinalIgnoreCase)) return;
                if (_localGenre == null)
                {
                    string image = Path.Combine(Boot.AssetsDir,"LocalAssets",LocalTitle+".png");
                    if (!File.Exists(image) || new FileInfo(image).Length>1048576) return;
                    var texture = new Texture2D(2,2,TextureFormat.RGBA32,false);
                    if (!ImageConversion.LoadImage(texture,File.ReadAllBytes(image),true))
                    {
                        UnityEngine.Object.Destroy(texture);
                        return;
                    }
                    texture.wrapMode=TextureWrapMode.Clamp;
                    _localGenre = Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),new Vector2(.5f,.5f));
                    _localGenre.name=LocalTitle;
                    AmeLog.Info("[Library] loaded custom genre title");
                }
                ____genreSprite[150]=_localGenre;
            }
            catch(Exception ex) { AmeLog.Warn("[Library] local tab title unavailable",ex); }
        }

        // false = AME started the load itself; true = let stock run (nothing to merge, or something unexpected).
        private static bool LoadAllPrefix(AssetBundleManager __instance)
        {
            try { return !StartUnionLoad(__instance); }
            catch (Exception ex) { AmeLog.Warn("[Assets] manifest merge failed; the game loads only its last pack's list", ex); return true; }
        }

        private static bool StartUnionLoad(AssetBundleManager mgr)
        {
            var manifest = Traverse.Create(mgr).Field<AssetBundleManifest>("manifest").Value;
            var options = Singleton<OptionDataManager>.Instance;
            var dirs = Traverse.Create(options).Field<List<string>>("_targetDirs").Value;
            if (dirs == null) return false;

            string chosen = Normalize(options.GetAssetBundlePath(ManifestName));
            var otherManifests = new List<string>();
            foreach (string dir in dirs)
            {
                string p = dir + "/" + ManifestName + "/" + ManifestName;
                if (File.Exists(p) && !string.Equals(Normalize(p), chosen, StringComparison.OrdinalIgnoreCase)) otherManifests.Add(p);
            }
            // Bundles and loose pictures are two representations of one jacket.
            // Publish the same index even if the stock manifest is the only one.
            var jackets = new JacketIndex();
            var localCovers = new List<string>();
            foreach (string dir in dirs)
            {
                try { jackets.AddPack(dir); }
                catch (IOException ex) { AmeLog.Warn("[Artwork] unreadable cover folder",ex); }
                catch (UnauthorizedAccessException ex) { AmeLog.Warn("[Artwork] inaccessible cover folder",ex); }
            }
            foreach (var source in jackets.Sources)
                if (source.Bundle!=null) localCovers.Add(source.Bundle);
            ChartJackets.Publish(jackets,mgr);
            if (manifest == null) return false;
            var primary=manifest.GetAllAssetBundles();
            if (otherManifests.Count == 0 && localCovers.Count == 0 &&
                (!StartupLoad.Supported || !Array.Exists(primary,EffectBundles.IsEffect)))return false;

            // All master manifests share one internal file name, so another one opens only after the game's own
            // manifest bundle is unloaded. Unload(false) keeps the AssetBundleManifest object the game holds.
            AssetBundle loadedManifest = null;
            var inMemory = new List<string>();
            foreach (AssetBundle b in AssetBundle.GetAllLoadedAssetBundles())
            {
                if (b == null) continue;
                if (inMemory.Count < 8) inMemory.Add("'" + b.name + "'");
                if (b.Contains("assetbundlemanifest")) { loadedManifest = b; break; }
            }
            if (loadedManifest == null && otherManifests.Count>0)
            {
                AmeLog.Warn($"[Assets] {otherManifests.Count} more option-pack manifest(s) found, but the game's own manifest bundle is not in memory " +
                            $"(loaded: {(inMemory.Count == 0 ? "none" : string.Join(", ", inMemory.ToArray()))}); loading only its list");
                return false;
            }
            if(otherManifests.Count>0)loadedManifest.Unload(false);

            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int listedChosen = 0, missingFiles = 0, addedByOthers = 0;
            foreach (string n in primary)
            {
                listedChosen++;
                if (!seen.Add(n)) continue;
                if (options.GetAssetBundlePath(n) == null) { missingFiles++; continue; }
                names.Add(n);
            }
            var perPack = new List<string>();
            foreach (string p in otherManifests)
            {
                AssetBundle b = AssetBundle.LoadFromFile(p);
                if (b == null) { perPack.Add(PackName(p) + " unreadable"); continue; }
                try
                {
                    var m = b.LoadAsset<AssetBundleManifest>("assetbundlemanifest");
                    string[] list = m != null ? m.GetAllAssetBundles() : new string[0];
                    int added = 0;
                    foreach (string n in list)
                    {
                        if (!seen.Add(n)) continue;
                        if (options.GetAssetBundlePath(n) == null) { missingFiles++; continue; }
                        names.Add(n); added++;
                    }
                    addedByOthers += added;
                    perPack.Add($"{PackName(p)} lists {list.Length} (+{added})");
                }
                finally { b.Unload(true); }
            }

            int covers = 0;
            foreach(string cover in localCovers)
                if (seen.Add(cover) && !string.IsNullOrEmpty(options.GetAssetBundlePath(cover)))
                { names.Add(cover); covers++; }
            AmeLog.Info($"[Library] queued {covers}/{localCovers.Count} local covers");
            var alternatives = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            if (StartupLoad.Supported)
            {
                string player=Application.unityVersion;
                int checkedCount=0,skipped=0;
                names.RemoveAll(name=>
                {
                    if(!EffectBundles.IsEffect(name))return false;
                    ++checkedCount;
                    string file=options.GetAssetBundlePath(name);
                    string choice=EffectBundles.Select(name,file,player,dirs);
                    if(choice==null){ ++skipped; return true; }
                    if(choice!=file)alternatives[name]=choice;
                    return false;
                });
                AmeLog.Info($"[Effects] checked={checkedCount} fallback={alternatives.Count} skipped={skipped}");
                if(skipped!=0 || alternatives.Count!=0)
                    AmeLog.Warn($"[Effects] Unity 2020.3.48f1 特效包与 {player} 不兼容。已改用同名兼容包 {alternatives.Count} 个，跳过 {skipped} 个。原文件已保留。");
            }
            var queue = new Queue<string>(names);
            var t = Traverse.Create(mgr);
            t.Field("queue").SetValue(queue);
            t.Field("totalNumber").SetValue(queue.Count);
            var coroutineHost = t.Field<MonoBehaviour>("coroutineObject").Value;
            var onSuccess = (Action<string, AssetBundle>)Delegate.CreateDelegate(typeof(Action<string, AssetBundle>), mgr,
                AccessTools.Method(typeof(AssetBundleManager), "OnSucess"));
            var finish=(IEnumerator)AccessTools.Method(typeof(AssetBundleManager),"CheckAllLoadEnded").Invoke(mgr,new object[]{queue});
            if (StartupLoad.Supported)
            {
                var progress=AccessTools.FieldRefAccess<AssetBundleManager,float>("progress");
                coroutineHost.StartCoroutine(LoadBundles(mgr,options,alternatives,queue,onSuccess,progress,finish));
            }
            else
            {
                var loadOne=AccessTools.Method(typeof(AssetBundleManager),"LoadAssetBundleAsync");
                for (int i=0;i<StartupLoad.Readers;i++)
                    coroutineHost.StartCoroutine((IEnumerator)loadOne.Invoke(mgr,new object[]{queue,onSuccess}));
                coroutineHost.StartCoroutine(finish);
            }

            AmeLog.Info($"[Assets] the game's manifest ({PackName(chosen)}) lists {listedChosen}; other option packs: {string.Join(", ", perPack.ToArray())}. " +
                        $"Loading {names.Count} bundles: {addedByOthers} only other packs list, {missingFiles} listed bundles with no file skipped.");
            return true;
        }

        private static IEnumerator LoadBundles(AssetBundleManager manager, OptionDataManager options,
            Dictionary<string,string> alternatives,Queue<string> queue, Action<string,AssetBundle> accept,
            AccessTools.FieldRef<AssetBundleManager,float> progress, IEnumerator finish)
        {
            int errors=0;
            AssetBundleCreateRequest Begin(string name)
            {
                try
                {
                    if(!alternatives.TryGetValue(name,out string file))file=options.GetAssetBundlePath(name);
                    return string.IsNullOrEmpty(file) ? null : AssetBundle.LoadFromFileAsync(file);
                }
                catch (Exception ex)
                {
                    if (++errors==1) AmeLog.Warn("[Assets] could not queue a bundle",ex);
                    return null;
                }
            }
            void Complete(string name,AssetBundleCreateRequest request)
            {
                AssetBundle bundle=null;
                try { if (request!=null) bundle=request.assetBundle; }
                catch (Exception ex) { if (++errors==1) AmeLog.Warn("[Assets] bundle read failed",ex); }
                accept(name,bundle);
            }

            var load=new BundleWindow<AssetBundleCreateRequest>(queue,StartupLoad.Readers,Begin,r=>r.isDone,Complete);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while (!load.Pump())
            {
                progress(manager)=(float)load.Completed/load.Total;
                yield return null;
            }
            AmeLog.Info($"[Startup] bundles complete={load.Completed} total={load.Total} ms={timer.ElapsedMilliseconds} exceptions={errors}");
            // Preserve the player's progress finalization and done flag.
            yield return finish;
        }

        private static string Normalize(string p) => string.IsNullOrEmpty(p) ? "" : Path.GetFullPath(p.Replace('/', '\\'));

        // ...\option\N100\AssetBundleImages\AssetBundleImages -> N100
        private static string PackName(string manifestPath)
        {
            if (string.IsNullOrEmpty(manifestPath)) return "?";
            string dir = Path.GetDirectoryName(Path.GetDirectoryName(manifestPath.Replace('/', '\\')));
            return string.IsNullOrEmpty(dir) ? manifestPath : Path.GetFileName(dir);
        }
    }
}
