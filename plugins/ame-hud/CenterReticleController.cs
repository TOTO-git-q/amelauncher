using System;
using System.Reflection;
using Ame.Api;
using Ame.Api.Unity;
using DB;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Monitor;
using Monitor.Game;
using Process;
using UI;
using UnityEngine;
using JudgeGrade = Ame.Api.Unity.JudgeGrade;
using Object = UnityEngine.Object;

namespace AmeHud
{
    internal static class CenterReticleController
    {
        internal enum CenterDisplayLayout
        {
            Original = 0,
            AutoWithOffsetBar = 1,
            Compact = 2
        }

        private static IPluginContext _host;
        private static bool _showRing = true;
        private static CenterDisplayLayout _centerDisplayMode = CenterDisplayLayout.AutoWithOffsetBar;
        private static bool _pixelFastLate = false;

        private static bool ShouldCompactCentreDisplay =>
            _showRing && (
                _centerDisplayMode == CenterDisplayLayout.Compact ||
                (_centerDisplayMode == CenterDisplayLayout.AutoWithOffsetBar && TimingDisplayController.IsEnabled));

        internal static void Install(Harmony harmony, IPluginContext host, INoteJudgements judgements,
            bool showRing, int centerDisplayMode, bool pixelFastLate)
        {
            _host = host;
            _showRing = showRing;
            _centerDisplayMode = (CenterDisplayLayout)Mathf.Clamp(centerDisplayMode, 0, 2);
            _pixelFastLate = showRing && pixelFastLate;

            var gameCtrlInit = AccessTools.Method(typeof(GameCtrl), "Initialize");
            if (gameCtrlInit != null)
                harmony.Patch(gameCtrlInit, postfix: new HarmonyMethod(typeof(CenterReticleController), nameof(AfterGameCtrlInitialize)));

            var noteImgInit = AccessTools.Method(typeof(GameNoteImageContainer), "Initialize");
            if (noteImgInit != null)
                harmony.Patch(noteImgInit, postfix: new HarmonyMethod(typeof(NativeFastLate), nameof(NativeFastLate.Apply)));

            if (judgements != null)
            {
                host.Own(judgements.OnNoteJudged(OnNoteJudged));
                host.Own(judgements.OnNoteCompleted(OnNoteCompleted));
            }

            NativeFastLate.Apply();
        }

        internal static void ApplySettings(bool showRing, int centerDisplayMode, bool pixelFastLate)
        {
            bool nextFastLate = showRing && pixelFastLate;
            var nextMode = (CenterDisplayLayout)Mathf.Clamp(centerDisplayMode, 0, 2);
            if (_showRing == showRing && _centerDisplayMode == nextMode && _pixelFastLate == nextFastLate)
                return;

            _showRing = showRing;
            _centerDisplayMode = nextMode;
            _pixelFastLate = nextFastLate;

            NativeFastLate.Apply();
            ReticleView.SyncAll();
            CentreDisplayAdapter.SyncAll();
        }

        internal static void RefreshCentreDisplay() => CentreDisplayAdapter.SyncAll();

        internal static void Shutdown()
        {
            _showRing = false;
            _pixelFastLate = false;
            NativeFastLate.Restore();
            ReticleView.DestroyAll();
            CentreDisplayAdapter.DestroyAll();
            _host = null;
        }

        private static void AfterGameCtrlInitialize(GameCtrl __instance, int monIndex, GameMonitor.GameModeEnum gameMode)
        {
            try
            {
                var ud = Singleton<UserDataManager>.Instance?.GetUserData(monIndex);
                if (ud != null && !ud.IsEntry) return;
                NativeFastLate.Apply();
                if (JudgeField.TryGetCentre(__instance, gameMode, out var centre, out var outline))
                {
                    ReticleView.RegisterTrackAnchor(monIndex, centre, outline);
                    CentreDisplayAdapter.RegisterTrackAnchor(monIndex, centre);
                }
                else
                {
                    ReticleView.DestroyFor(monIndex);
                    CentreDisplayAdapter.DestroyFor(monIndex);
                }
            }
            catch (Exception e)
            {
                _host?.Log("CenterReticle attach error: " + e.Message);
            }
        }

        private static void OnNoteJudged(NoteJudgement hit)
        {
            if (!_showRing) return;
            if (hit.Kind == NoteKind.HoldHead || hit.Kind == NoteKind.BreakHoldHead || hit.Kind == NoteKind.TouchHoldHead)
                return;
            var score = Singleton<GamePlayManager>.Instance?.GetGameScore(hit.Player);
            if (score != null && score.IsTrackSkip) return;
            ReticleView.For(hit.Player)?.Hit(hit.Grade);
        }

        private static void OnNoteCompleted(NoteCompletion end)
        {
            if (!_showRing) return;
            var score = Singleton<GamePlayManager>.Instance?.GetGameScore(end.Player);
            if (score != null && score.IsTrackSkip) return;
            ReticleView.For(end.Player)?.Hit(end.Grade);
        }

        private sealed class ReticleView : MonoBehaviour
        {
            private const int PixelScale = 5;
            private const float GlowIn = 0.05f, GlowHold = 0.12f, GlowOut = 0.35f, GlowPeak = 0.85f;

            private static readonly ReticleView[] ByMonitor = new ReticleView[2];
            private static readonly Transform[] Anchors = new Transform[2];
            private static readonly SpriteRenderer[] Outlines = new SpriteRenderer[2];

            private SpriteRenderer _ring, _left, _right;
            private int _monitor;
            private float _leftT = 99f, _rightT = 99f;

            internal static ReticleView For(int monitor) =>
                monitor >= 0 && monitor < ByMonitor.Length ? ByMonitor[monitor] : null;

            internal static void DestroyAll()
            {
                for (int m = 0; m < ByMonitor.Length; m++)
                {
                    Anchors[m] = null;
                    Outlines[m] = null;
                    DestroyFor(m);
                }
            }

            internal static void DestroyFor(int monitor)
            {
                var view = For(monitor);
                if (view == null) return;
                ByMonitor[monitor] = null;
                view.gameObject.SetActive(false);
                Destroy(view.gameObject);
            }

            internal static void RegisterTrackAnchor(int monitor, Transform centre, SpriteRenderer outline)
            {
                if (monitor < 0 || monitor >= ByMonitor.Length) return;
                Anchors[monitor] = centre;
                Outlines[monitor] = outline;
                SyncMonitor(monitor);
            }

            internal static void SyncAll()
            {
                for (int m = 0; m < ByMonitor.Length; m++) SyncMonitor(m);
            }

            private static void SyncMonitor(int monitor)
            {
                if (monitor < 0 || monitor >= ByMonitor.Length) return;
                var centre = Anchors[monitor];
                var outline = Outlines[monitor];
                if (!_showRing || centre == null || outline == null)
                {
                    DestroyFor(monitor);
                    return;
                }
                var existing = For(monitor);
                if (existing != null && existing.transform.parent == centre) return;
                DestroyFor(monitor);
                Attach(monitor, centre, outline);
            }

            private static void Attach(int monitor, Transform centre, SpriteRenderer outline)
            {
                if (!TimingArt.EnsureLoaded(_host)) return;
                var go = JudgeField.CreateView("AmeCenterReticle", centre);
                var view = go.AddComponent<ReticleView>();
                view._monitor = monitor;
                var s = new Vector3(PixelScale, PixelScale, 1f);
                view._left = JudgeField.AddSprite(go.transform, "GlowEarly", TimingArt.HaloLeft, outline, 1, s);
                view._right = JudgeField.AddSprite(go.transform, "GlowLate", TimingArt.HaloRight, outline, 1, s);
                view._left.enabled = view._right.enabled = false;
                view._ring = JudgeField.AddSprite(go.transform, "Ring", TimingArt.Ring, outline, 2, s);
                view._ring.color = TimingArt.RingColor;
                ByMonitor[monitor] = view;
            }

            internal void Hit(JudgeGrade grade)
            {
                switch (grade)
                {
                    case JudgeGrade.FastPerfect:
                    case JudgeGrade.FastPerfect2nd:
                        _leftT = 0f;
                        _left.enabled = true;
                        break;
                    case JudgeGrade.LatePerfect:
                    case JudgeGrade.LatePerfect2nd:
                        _rightT = 0f;
                        _right.enabled = true;
                        break;
                }
            }

            private void Update()
            {
                if (!_left.enabled && !_right.enabled) return;
                float dt = Mathf.Min(Time.unscaledDeltaTime, 1f / 30f);
                Glow(_left, ref _leftT, TimingArt.FastColor, dt);
                Glow(_right, ref _rightT, TimingArt.LateColor, dt);
            }

            private static void Glow(SpriteRenderer r, ref float t, Color c, float dt)
            {
                if (!r.enabled) return;
                t += dt;
                float a = t < GlowIn ? t / GlowIn : t < GlowIn + GlowHold ? 1f : 1f - (t - GlowIn - GlowHold) / GlowOut;
                if (a <= 0f) { r.enabled = false; return; }
                a = a * a * (3f - 2f * a);
                r.color = new Color(c.r, c.g, c.b, GlowPeak * a);
            }

            private void OnDestroy()
            {
                if (_monitor >= 0 && _monitor < ByMonitor.Length && ByMonitor[_monitor] == this)
                    ByMonitor[_monitor] = null;
            }
        }

        private sealed class CentreDisplayAdapter : MonoBehaviour
        {
            private const float Scale = 0.42f;
            private const float NumberY = 24f;
            private const float DecimalX = -10f;
            private const float StockNumberDy = -76f;

            private static readonly AccessTools.FieldRef<GameAchiveNum, int> MonitorRef =
                AccessTools.FieldRefAccess<GameAchiveNum, int>("_monitorIndex");
            private static readonly AccessTools.FieldRef<GameAchiveNum, OptionCenterdisplayID> ModeRef =
                AccessTools.FieldRefAccess<GameAchiveNum, OptionCenterdisplayID>("_displayCenter");
            private static readonly AccessTools.FieldRef<GameAchiveNum, MultipleImage> TitleRef =
                AccessTools.FieldRefAccess<GameAchiveNum, MultipleImage>("_title");
            private static readonly AccessTools.FieldRef<GameAchiveNum, MultipleImage> DxRef =
                AccessTools.FieldRefAccess<GameAchiveNum, MultipleImage>("_titleDxScore");

            private static readonly CentreDisplayAdapter[] ByMonitor = new CentreDisplayAdapter[2];
            private static readonly Transform[] TrackAnchors = new Transform[2];

            private int _monitor;
            private GameAchiveNum _owner;
            private float _nextLook;
            private readonly Part[] _parts = new Part[2];

            private sealed class Part
            {
                public Transform T;
                public Vector3 StockPos, StockScale, WrotePos, WroteScale;
                public bool Have;
            }

            internal static void RegisterTrackAnchor(int monitor, Transform centre)
            {
                if (monitor < 0 || monitor >= TrackAnchors.Length) return;
                TrackAnchors[monitor] = centre;
                SyncMonitor(monitor);
            }

            internal static void SyncAll()
            {
                for (int m = 0; m < ByMonitor.Length; m++) SyncMonitor(m);
            }

            private static void SyncMonitor(int monitor)
            {
                if (monitor < 0 || monitor >= ByMonitor.Length) return;
                var anchor = TrackAnchors[monitor];
                if (!ShouldCompactCentreDisplay || anchor == null)
                {
                    DestroyFor(monitor);
                    return;
                }
                var existing = ByMonitor[monitor];
                if (existing != null && existing.transform.parent == anchor) return;
                DestroyFor(monitor);
                var go = JudgeField.CreateView("AmeCentreDisplayLayout", anchor);
                var adapter = go.AddComponent<CentreDisplayAdapter>();
                adapter._monitor = monitor;
                ByMonitor[monitor] = adapter;
            }

            internal static void DestroyAll()
            {
                for (int m = 0; m < ByMonitor.Length; m++)
                {
                    TrackAnchors[m] = null;
                    DestroyFor(m);
                }
            }

            internal static void DestroyFor(int monitor)
            {
                if (monitor < 0 || monitor >= ByMonitor.Length) return;
                var adapter = ByMonitor[monitor];
                if (adapter == null) return;
                ByMonitor[monitor] = null;
                adapter.Restore();
                adapter.gameObject.SetActive(false);
                Destroy(adapter.gameObject);
            }

            private void Find()
            {
                if (Time.unscaledTime < _nextLook) return;
                _nextLook = Time.unscaledTime + 0.5f;
                var displays = Object.FindObjectsOfType<GameAchiveNum>();
                for (int i = 0; i < displays.Length; i++)
                {
                    var candidate = displays[i];
                    if (candidate == null || MonitorRef(candidate) != _monitor) continue;
                    var title = TitleRef(candidate);
                    var dx = DxRef(candidate);
                    _parts[0] = title != null ? new Part { T = title.transform } : null;
                    _parts[1] = dx != null ? new Part { T = dx.transform } : null;
                    _owner = candidate;
                    return;
                }
            }

            private static bool IsDecimalMode(OptionCenterdisplayID mode) =>
                mode == OptionCenterdisplayID.AchivePlus ||
                mode == OptionCenterdisplayID.AchiveMinus1 ||
                mode == OptionCenterdisplayID.AchiveMinus2 ||
                mode == OptionCenterdisplayID.BoarderS ||
                mode == OptionCenterdisplayID.BoarderSS ||
                mode == OptionCenterdisplayID.BoarderSSS ||
                mode == OptionCenterdisplayID.BoarderBest;

            private void LateUpdate()
            {
                if (_owner == null || _parts[0] == null)
                {
                    Find();
                    if (_owner == null || _parts[0] == null) return;
                }

                float dxShift = IsDecimalMode(ModeRef(_owner)) ? DecimalX : 0f;
                for (int i = 0; i < _parts.Length; i++)
                {
                    var p = _parts[i];
                    if (p == null || p.T == null) continue;
                    var pos = p.T.localPosition;
                    var sc = p.T.localScale;
                    if (!p.Have || pos != p.WrotePos || sc != p.WroteScale)
                    {
                        p.StockPos = pos;
                        p.StockScale = sc;
                        p.Have = true;
                    }
                    var np = new Vector3(
                        p.StockPos.x * Scale + dxShift,
                        NumberY - StockNumberDy * Scale + (p.StockPos.y - 76f) * Scale,
                        p.StockPos.z);
                    var ns = p.StockScale * Scale;
                    p.T.localPosition = np;
                    p.T.localScale = ns;
                    p.WrotePos = np;
                    p.WroteScale = ns;
                }
            }

            private void Restore()
            {
                for (int i = 0; i < _parts.Length; i++)
                {
                    var p = _parts[i];
                    if (p != null && p.T != null && p.Have)
                    {
                        p.T.localPosition = p.StockPos;
                        p.T.localScale = p.StockScale;
                    }
                }
            }

            private void OnDestroy()
            {
                Restore();
                if (_monitor >= 0 && _monitor < ByMonitor.Length && ByMonitor[_monitor] == this)
                    ByMonitor[_monitor] = null;
            }
        }

        private static class NativeFastLate
        {
            private static readonly FieldInfo Fast = AccessTools.Field(typeof(GameNoteImageContainer), "_judgeFast");
            private static readonly FieldInfo Late = AccessTools.Field(typeof(GameNoteImageContainer), "_judgeLate");
            private static Sprite _stockFast, _stockLate;

            internal static void Apply() => SetSprites(_pixelFastLate);
            internal static void Restore() => SetSprites(false);

            private static void SetSprites(bool on)
            {
                try
                {
                    if (Fast == null || Late == null) return;
                    var fast = (Sprite)Fast.GetValue(null);
                    var late = (Sprite)Late.GetValue(null);
                    if (fast != null && fast != TimingArt.FastNative) _stockFast = fast;
                    if (late != null && late != TimingArt.LateNative) _stockLate = late;
                    if (_stockFast == null || _stockLate == null) return;

                    bool usePixelWords = on && TimingArt.EnsureLoaded(_host);
                    Fast.SetValue(null, usePixelWords ? TimingArt.FastNative : _stockFast);
                    Late.SetValue(null, usePixelWords ? TimingArt.LateNative : _stockLate);
                }
                catch (Exception e)
                {
                    _host?.Log("NativeFastLate error: " + e.Message);
                }
            }
        }
    }
}
