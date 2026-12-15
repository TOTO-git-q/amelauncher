using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Monitor;
using Monitor.Game;
using Process;
using UnityEngine;

namespace AmeRuntime.Patches
{
    // Music playback owns its normal movie controller, including preparation,
    // audio timing, transitions and masks. Only a missing video's drawing surface
    // changes. The lifetime of these two drawing objects is exactly one track.
    internal sealed class TrackBackground : MonoBehaviour
    {
        private static AccessTools.FieldRef<GameMonitor,GameCtrl> _controller;
        private static AccessTools.FieldRef<GameCtrl,SpriteRenderer> _surface;
        private readonly List<Surface> _targets = new List<Surface>(2);
        private Sprite _sprite;
        private Material _material;

        private struct Surface
        {
            internal SpriteRenderer Renderer;
            internal Sprite Original;
            internal Material Material;
            internal SpriteDrawMode Mode;
        }

        internal static void Install(Harmony h)
        {
            _controller = AccessTools.FieldRefAccess<GameMonitor,GameCtrl>("GameController");
            _surface = AccessTools.FieldRefAccess<GameCtrl,SpriteRenderer>("_movieSprite");
            h.Patch(AccessTools.Method(typeof(GameProcess),nameof(GameProcess.OnStart)),
                postfix:new HarmonyMethod(typeof(TrackBackground),nameof(AfterStart)));
        }

        internal static bool HasVideo(string resolved, string dummy)
        {
            if (string.IsNullOrEmpty(resolved) ||
                string.Equals(resolved.Replace('\\','/'),dummy?.Replace('\\','/'),StringComparison.OrdinalIgnoreCase))
                return false;
            var file=new FileInfo(resolved+".dat");
            return file.Exists && file.Length>0;
        }

        private static void AfterStart(MovieController ____gameMovie, GameMonitor[] ____monitors)
        {
            TrackBackground owner = null;
            try
            {
                if (____gameMovie==null || ____monitors==null || GameManager.IsMovieCheckMode) return;
                // The game selects the shared movie from player 1's catalogue entry.
                // A movie ID is not a song ID, especially for DX/standard pairs.
                var selected=GameManager.SelectMusicID;
                if (selected==null || selected.Length==0 || selected[0]<=0) return;
                int id=selected[0];
                var song=Singleton<DataManager>.Instance.GetMusic(id);
                if (song?.movieName==null) return;
                int movie=song.movieName.id;
                var options=Singleton<OptionDataManager>.Instance;
                string path=options.GetMovieDataPath(movie.ToString("D6",CultureInfo.InvariantCulture));
                if (HasVideo(path,options.GetMovieDataPath("dummy")))
                {
                    AmeLog.Info($"[Artwork] song={id} movie={movie} background=video");
                    return;
                }

                var assets=AssetManager.Instance();
                var texture=assets.GetJacketTexture2D(id);
                if (ChartJackets.Missing(assets,texture))
                    texture=assets.GetJacketThumbTexture2D(id);
                if (ChartJackets.Missing(assets,texture))
                {
                    AmeLog.Warn($"[Artwork] song={id} movie={movie} background=default (no jacket)");
                    return;
                }
                var shader=Shader.Find("Sprites/Default");
                if (shader==null) { AmeLog.Warn("[Artwork] Sprite shader unavailable"); return; }
                owner=____gameMovie.gameObject.AddComponent<TrackBackground>();
                owner.Bind(____monitors,texture,shader);
                AmeLog.Info($"[Artwork] song={id} movie={movie} background=jacket size={texture.width}x{texture.height} surfaces={owner._targets.Count}");
                if (PlayProbe.Enabled)
                {
                    int matched=0;
                    foreach (var t in owner._targets)
                        if (t.Renderer.sprite!=null && t.Renderer.sprite.texture==texture &&
                            t.Renderer.sharedMaterial==owner._material) matched++;
                    AmeLog.Info($"[Probe] play song={id} matched={matched} size={texture.width}");
                }
            }
            catch (Exception ex)
            {
                if (owner!=null) owner.Clear();
                AmeLog.Warn("[Artwork] static background unavailable",ex);
            }
        }

        private void Bind(GameMonitor[] monitors,Texture2D texture,Shader shader)
        {
            // Simple mode uses the sprite's own units, not the dummy video's
            // dimensions sent to SpriteRenderer.size a few frames later.
            float side=Math.Min(texture.width,texture.height);
            var crop=new Rect((texture.width-side)/2f,(texture.height-side)/2f,side,side);
            _sprite=Sprite.Create(texture,crop,new Vector2(.5f,.5f),side/1080f,0,SpriteMeshType.FullRect);
            _material=new Material(shader) { mainTexture=texture, name="AmeTrackJacket" };
            foreach(var monitor in monitors)
            {
                if (monitor==null) continue;
                var ctrl=_controller(monitor);
                if (ctrl==null) continue;
                var target=_surface(ctrl);
                if (target==null || target.sprite==_sprite) continue;
                _targets.Add(new Surface { Renderer=target, Original=target.sprite, Material=target.sharedMaterial, Mode=target.drawMode });
                target.sharedMaterial=_material;
                target.drawMode=SpriteDrawMode.Simple;
                target.sprite=_sprite;
            }
            if (_targets.Count==0) throw new InvalidOperationException("No gameplay movie surface");
        }

        private void OnDestroy() => Clear();

        private void Clear()
        {
            foreach(var t in _targets)
            {
                if (t.Renderer==null) continue;
                if (t.Renderer.sprite==_sprite)
                {
                    t.Renderer.sprite=t.Original;
                    t.Renderer.drawMode=t.Mode;
                }
                if (t.Renderer.sharedMaterial==_material) t.Renderer.sharedMaterial=t.Material;
            }
            _targets.Clear();
            if (_material!=null) Destroy(_material);
            if (_sprite!=null) Destroy(_sprite);
            _sprite=null;
            _material=null; // Never destroy the borrowed jacket texture.
        }
    }
}
