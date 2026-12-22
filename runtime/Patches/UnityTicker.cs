using System;
using HarmonyLib;
using Main;
using UnityEngine;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// Attaches a tiny DontDestroyOnLoad MonoBehaviour on GameMainObject.Start so plugins and the
    /// crisp flat-cel EXOSKELETON-0 status strip run on Unity's main thread without MelonLoader.
    /// </summary>
    internal static class UnityTickerBootstrap
    {
        private static bool _attached;

        internal static void Install(Harmony h)
        {
            var m = AccessTools.Method(typeof(GameMainObject), "Start");
            if (m != null)
                h.Patch(m, postfix: new HarmonyMethod(typeof(UnityTickerBootstrap), nameof(AttachTicker)));
        }

        private static void AttachTicker()
        {
            if (_attached) return;
            _attached = true;
            try
            {
                var go = new GameObject("AmeRuntime.Ticker");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent<AmeUnityTicker>();
                MemoryMaintenance.Attach();
                AmeLog.Info("UnityTicker attached.");
            }
            catch (Exception ex) { AmeLog.Warn("UnityTicker attach error", ex); }
        }
    }

    internal sealed class AmeUnityTicker : MonoBehaviour
    {
        private static int _suppressStrip;
        internal static void SuppressStrip(int delta) => System.Threading.Interlocked.Add(ref _suppressStrip, delta);

        private float _fpsSmoothed = 60f;
        private float _nextExoQuery;
        private float _nextPlaceCheck;
        private ExoStateV6 _exo;
        private bool _hasExo;
        private GUIStyle _stripStyle;
        private Texture2D _bgTex;
        private string _stripText;
        private float _refreshStrip;

        private void Update()
        {
            FrameEvents.Tick((int)(ModHost.AmePluginHost.Lifecycle?.CurrentPhase ?? 0));
            float dt = Time.unscaledDeltaTime;
            if (dt > 0.0001f && dt < 0.5f)
                _fpsSmoothed = Mathf.Lerp(_fpsSmoothed, 1f / dt, 0.08f);

            ArcadeFlow.PollHotkeys();
            // the first seconds: Unity applies resolution changes late and may pull its window back off the chosen
            // monitor. Stops once the Singularity portal runs: it turns the monitor to landscape under the window.
            if (_hasExo && _exo.IsSingularity) _nextPlaceCheck = float.MaxValue;
            if (Time.unscaledTime < 30f && Time.unscaledTime >= _nextPlaceCheck)
            {
                _nextPlaceCheck = Time.unscaledTime + 1f;
                DisplayAndTiming.PlaceGameWindow(false);
            }
            MemoryMaintenance.Tick();
            ScreenAssets.Tick(MemoryMaintenance.CanPrefetch);
            ModHost.AmePluginHost.TickUpdate();

            if (Time.unscaledTime >= _nextExoQuery)
            {
                _nextExoQuery = Time.unscaledTime + 0.5f;
                _hasExo = ExoskeletonLink.TryQuery(out _exo);
            }
        }

        private void LateUpdate()
        {
            ModHost.AmePluginHost.TickLateUpdate();
            ModHost.ThemeService.Tick();
        }

        private void OnGUI()
        {
            ModHost.AmePluginHost.TickOnGui();
            ScoreSaveTip.Draw(_suppressStrip == 0 && AmeRuntimeConfig.Current.Visuals.StatusStrip ? 44f : 12f);

            if (_suppressStrip > 0 || !AmeRuntimeConfig.Current.Visuals.StatusStrip || Event.current.type != EventType.Repaint) return;
            if (_stripStyle == null)
            {
                _bgTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _bgTex.SetPixel(0, 0, new Color(0.11f, 0.09f, 0.17f, 0.86f));
                _bgTex.Apply();
                _stripStyle = new GUIStyle(GUI.skin.box)
                {
                    fontSize = 14,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(10, 10, 3, 3)
                };
                _stripStyle.normal.background = _bgTex;
                _stripStyle.normal.textColor = new Color(0.98f, 0.96f, 1.0f, 1f);
            }

            if (_stripText == null || Time.unscaledTime >= _refreshStrip)
            {
                _refreshStrip = Time.unscaledTime + 0.5f;
                string mode = _hasExo && _exo.IsSingularity ? "SG" : (_hasExo && _exo.IsVideoPaced ? "FLIP" : "NATIVE");
                string aud = _hasExo && _exo.AudioBufferFrames > 0
                    ? $"{(_exo.IsAudioExclusive ? "EXCL" : "SH")} BUF {_exo.AudioLatencyMs:0.0}ms" : "AUD --";
                _stripText = $"AME | {mode} | {_fpsSmoothed:0.0} FPS | {aud} | {AmePulseBridge.ActiveBusSummary} | {ArcadeFlow.ActiveCardLabel} (F6) | MODS {ModHost.AmePluginHost.LoadedCount}";
            }
            GUI.Box(new Rect(14, 12, 620, 26), _stripText, _stripStyle);
        }

        private void OnApplicationQuit()
        {
            PlayTiming.Finish(false);
            MemoryMaintenance.Detach();
            ModHost.AmePluginHost.ShutdownAll();
            AmePulseBridge.Shutdown();
            AmeLog.Info("AmeRuntime clean shutdown.");
        }
    }
}
