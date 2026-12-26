using System;
using Ame.Api;
using Ame.Api.Unity;
using HarmonyLib;
using Manager;
using Monitor;
using Monitor.Game;
using UnityEngine;
using UnityEngine.UI;
using JudgeGrade = Ame.Api.Unity.JudgeGrade;
using Object = UnityEngine.Object;
using Screen = UnityEngine.Screen;

namespace AmeHud
{
    internal static class TimingDisplayController
    {
        private static IPluginContext _host;
        private static bool _enabled;
        private static readonly int[] LastClearedFrame = { -1, -1 };

        internal static bool IsEnabled => _enabled;

        private static readonly AccessTools.FieldRef<MonitorBase, int> MonitorIndexRef =
            AccessTools.FieldRefAccess<MonitorBase, int>("monitorIndex");
        private static readonly AccessTools.FieldRef<MonitorBase, bool> PlayerActiveRef =
            AccessTools.FieldRefAccess<MonitorBase, bool>("isPlayerActive");
        private static readonly AccessTools.FieldRef<MonitorBase, CanvasGroup> SubGroupRef =
            AccessTools.FieldRefAccess<MonitorBase, CanvasGroup>("Sub");
        private static readonly AccessTools.FieldRef<MonitorBase, CanvasGroup> MainGroupRef =
            AccessTools.FieldRefAccess<MonitorBase, CanvasGroup>("Main");
        private static readonly AccessTools.FieldRef<ResultMonitor, GameObject> FastLateObjRef =
            AccessTools.FieldRefAccess<ResultMonitor, GameObject>("_fastLateGameObject");

        internal static void Install(Harmony harmony, IPluginContext host, INoteJudgements judgements, bool initialEnabled)
        {
            _host = host;
            _enabled = initialEnabled;

            var gameCtrlInit = AccessTools.Method(typeof(GameCtrl), "Initialize");
            if (gameCtrlInit != null)
                harmony.Patch(gameCtrlInit, postfix: new HarmonyMethod(typeof(TimingDisplayController), nameof(AfterGameCtrlInitialize)));

            var resultInit = AccessTools.Method(typeof(ResultMonitor), "Initialize");
            if (resultInit != null)
                harmony.Patch(resultInit, postfix: new HarmonyMethod(typeof(TimingDisplayController), nameof(AfterResultMonitorInitialize)));

            var resultStart = AccessTools.Method(typeof(ResultMonitor), "SetStartData");
            if (resultStart != null)
                harmony.Patch(resultStart, postfix: new HarmonyMethod(typeof(TimingDisplayController), nameof(AfterResultSetStartData)));

            var resultRelease = AccessTools.Method(typeof(Process.ResultProcess), "OnRelease");
            if (resultRelease != null)
                harmony.Patch(resultRelease, prefix: new HarmonyMethod(typeof(TimingDisplayController), nameof(BeforeResultProcessRelease)));

            if (judgements != null)
                host.Own(judgements.OnNoteJudged(OnNoteJudged));
        }

        internal static void SetEnabled(bool enabled)
        {
            if (_enabled == enabled) return;
            _enabled = enabled;
            if (!_enabled)
            {
                for (int i = 0; i < 2; i++) OffsetBar.DestroyFor(i);
                ResultPanel.HideAll();
            }
            CenterReticleController.RefreshCentreDisplay();
        }

        internal static void HideResults() => ResultPanel.HideAll();

        internal static void HideInactiveResults() => ResultPanel.HideInactive();

        private static readonly AccessTools.FieldRef<Process.ResultProcess, ResultMonitor[]> ResultMonitorsRef =
            AccessTools.FieldRefAccess<Process.ResultProcess, ResultMonitor[]>("_monitors");

        private static void BeforeResultProcessRelease(Process.ResultProcess __instance)
        {
            try
            {
                var monitors = __instance != null && ResultMonitorsRef != null ? ResultMonitorsRef(__instance) : null;
                if (monitors == null) return;
                for (int i = 0; i < monitors.Length; i++)
                    if (monitors[i] != null && ResultPanel.IsAttachedTo(i, monitors[i].gameObject))
                        ResultPanel.HideFor(i);
            }
            catch { }
        }

        internal static void Shutdown()
        {
            _enabled = false;
            for (int monitor = 0; monitor < OffsetStats.Live.Length; monitor++)
            {
                LastClearedFrame[monitor] = -1;
                OffsetStats.Live[monitor].Clear();
                OffsetStats.Finished[monitor] = null;
                OffsetBar.DestroyFor(monitor);
            }
            ResultPanel.HideAll();
            _host = null;
        }

        private static void OnNoteJudged(NoteJudgement hit)
        {
            if (!_enabled) return;
            if (GameManager.IsAutoPlay()) return;
            if (hit.Grade == JudgeGrade.None || hit.Grade == JudgeGrade.TooFast || hit.Grade == JudgeGrade.TooLate)
                return;
            if (hit.Player >= 0 && hit.Player < LastClearedFrame.Length && hit.FrameIndex == LastClearedFrame[hit.Player])
                return;
            var bar = OffsetBar.For(hit.Player);
            if (bar != null)
                bar.Record(hit.ErrorMs);
            else if ((uint)hit.Player < (uint)OffsetStats.Live.Length)
                OffsetStats.Live[hit.Player].Add(hit.ErrorMs);
        }

        private static void AfterGameCtrlInitialize(GameCtrl __instance, int monIndex, GameMonitor.GameModeEnum gameMode)
        {
            try
            {
                if (monIndex < 0 || monIndex >= OffsetStats.Live.Length) return;
                var ud = MAI2.Util.Singleton<UserDataManager>.Instance?.GetUserData(monIndex);
                if (ud != null && !ud.IsEntry) return;
                ResultPanel.HideFor(monIndex);
                OffsetBar.DestroyFor(monIndex);
                LastClearedFrame[monIndex] = -1;
                var stats = new OffsetStats();
                OffsetStats.Live[monIndex] = stats;
                OffsetStats.Finished[monIndex] = null;
                if (_enabled && JudgeField.TryGetCentre(__instance, gameMode, out var centre, out var outline))
                    OffsetBar.Attach(centre, outline, monIndex, stats);
            }
            catch (Exception e)
            {
                _host?.Log("OffsetBar attach error: " + e.Message);
            }
        }

        private static void AfterResultMonitorInitialize(ResultMonitor __instance, int playerIndex, bool isActive)
        {
            TryAttachResultPanel(__instance, playerIndex, isActive);
        }

        private static void AfterResultSetStartData(ResultMonitor __instance)
        {
            if (__instance == null) return;
            int playerIndex = MonitorIndexRef != null ? MonitorIndexRef(__instance) : __instance.MonitorIndex;
            bool isActive = PlayerActiveRef != null ? PlayerActiveRef(__instance) : true;
            TryAttachResultPanel(__instance, playerIndex, isActive);
        }

        private static void TryAttachResultPanel(ResultMonitor instance, int playerIndex, bool isActive)
        {
            try
            {
                if (instance == null || !isActive || !_enabled || playerIndex < 0 || playerIndex >= OffsetStats.Finished.Length)
                    return;
                if (ResultPanel.IsAttachedTo(playerIndex, instance.gameObject))
                    return;
                var s = OffsetStats.Finished[playerIndex];
                if (s == null && OffsetStats.Live[playerIndex].Count > 0)
                    s = OffsetStats.Live[playerIndex].Copy();
                if (s == null || s.Count < 3) return;
                ResultPanel.Show(instance, playerIndex, s);
            }
            catch (Exception e)
            {
                _host?.Log("ResultPanel error: " + e.Message);
            }
        }

        private sealed class OffsetBar : MonoBehaviour
        {
            private const int Px = 3, NumPx = 2;
            private const float BarY = -36f;
            private const float NumberY = -52f;
            private const int W = 41;
            private const float MsPerCol = 7.5f;
            private const int TriTop = 0, CurveTop = 3, CurveBottom = 10, Track = 11, H = 14;
            private const int NumW = 40, NumH = 12;
            private const float Frame = 16.666666f;
            private const float Redraw = 0.35f;
            private static readonly float[] FrameNotches = { 1f, 3f, 6f };
            private static readonly Color32 Lemon = TimingPixelCanvas.C(0xfffb83), Paper = TimingPixelCanvas.C(0xfff8ff);

            private static readonly OffsetBar[] ByMonitor = new OffsetBar[2];

            private OffsetStats _stats;
            private TimingPixelCanvas _canvas, _number;
            private Sprite _chartSprite, _numberSprite;
            private readonly float[] _col = new float[W];
            private int _lastLabelMs = int.MinValue;
            private string _lastLabel;
            private float _since = 99f;
            private bool _needsRedraw;
            private int _monitor;

            internal static OffsetBar For(int monitor) =>
                monitor >= 0 && monitor < ByMonitor.Length ? ByMonitor[monitor] : null;

            internal static void DestroyFor(int monitor)
            {
                var bar = For(monitor);
                if (bar == null) return;
                ByMonitor[monitor] = null;
                bar.gameObject.SetActive(false);
                Destroy(bar.gameObject);
            }

            internal static void Attach(Transform centre, SpriteRenderer outline, int monitor, OffsetStats stats)
            {
                if (!TimingArt.EnsureLoaded(_host)) return;
                var go = JudgeField.CreateView("AmeOffsetBar", centre);
                var bar = go.AddComponent<OffsetBar>();
                ByMonitor[monitor] = bar;
                bar._monitor = monitor;
                bar._stats = stats;
                bar._canvas = new TimingPixelCanvas(W, H);
                bar._chartSprite = bar._canvas.Sprite();
                var chartView = JudgeField.AddSprite(go.transform, "Chart", bar._chartSprite, outline, 2, new Vector3(Px, Px, 1f));
                chartView.transform.localPosition = new Vector3(0f, BarY - (H / 2f - Track - 0.5f) * Px, 0f);
                bar._number = new TimingPixelCanvas(NumW, NumH);
                bar._numberSprite = bar._number.Sprite();
                var numberView = JudgeField.AddSprite(go.transform, "Number", bar._numberSprite, outline, 2, new Vector3(NumPx, NumPx, 1f));
                numberView.transform.localPosition = new Vector3(0f, NumberY, 0f);
                bar.Draw();
            }

            internal void Record(float ms) => _stats.Add(ms);

            private static Color32 Side(float ms, int a) =>
                ms < -Frame ? Tint(TimingArt.FastColor, a) : ms > Frame ? Tint(TimingArt.LateColor, a) : new Color32(Paper.r, Paper.g, Paper.b, (byte)a);

            private static Color32 Tint(Color c, int a) =>
                new Color32((byte)(c.r * 255), (byte)(c.g * 255), (byte)(c.b * 255), (byte)a);

            private void Draw()
            {
                var cv = _canvas;
                cv.Clear(new Color32(0, 0, 0, 0));
                _number.Clear(new Color32(0, 0, 0, 0));
                var line = Tint(TimingArt.RingColor, 235);
                int mid = W / 2;

                if (_stats.Count >= 3)
                {
                    if (_stats.Dirty) _stats.Compute();
                    var col = _col;
                    float max = 0f;
                    for (int c = 0; c < W; c++)
                    {
                        float sum = 0f;
                        for (int k = -3; k <= 3; k++)
                        {
                            int b = Mathf.RoundToInt((c - mid) * MsPerCol) + k + OffsetStats.RangeMs;
                            if (b >= 0 && b < OffsetStats.Bins) sum += _stats.Density[b];
                        }
                        col[c] = sum;
                        if (sum > max) max = sum;
                    }
                    int span = CurveBottom - CurveTop + 1;
                    for (int c = 0; c < W && max > 0f; c++)
                    {
                        int hgt = Mathf.RoundToInt(col[c] / max * span);
                        if (hgt <= 0) continue;
                        float ms = (c - mid) * MsPerCol;
                        int top = CurveBottom - hgt + 1;
                        cv.Rect(c, top + 1, 1, hgt - 1, Side(ms, 120));
                        cv.Set(c, top, Side(ms, 255));
                    }
                    int mx = mid + Mathf.Clamp(Mathf.RoundToInt(_stats.Centre / MsPerCol), -mid, mid);
                    cv.Rect(mx - 2, TriTop, 5, 1, Lemon);
                    cv.Rect(mx - 1, TriTop + 1, 3, 1, Lemon);
                    cv.Set(mx, TriTop + 2, Lemon);
                    cv.Rect(mx, CurveTop, 1, CurveBottom - CurveTop + 1, new Color32(Lemon.r, Lemon.g, Lemon.b, 170));

                    int ms0 = Mathf.RoundToInt(_stats.Centre);
                    if (_lastLabel == null || _lastLabelMs != ms0)
                    {
                        _lastLabelMs = ms0;
                        _lastLabel = (ms0 > 0 ? "+" : "") + ms0 + "ms";
                    }
                    string s = _lastLabel;
                    var tint = ms0 < 0 ? Tint(TimingArt.FastColor, 255) : ms0 > 0 ? Tint(TimingArt.LateColor, 255) : Paper;
                    _number.Text(s, (NumW - TimingPixelCanvas.TextWidth(s)) / 2, 0, tint);
                }

                cv.Rect(0, Track, W, 1, line);
                Notch(mid, 5, line);
                Notch(0, 5, line);
                Notch(W - 1, 5, line);
                for (int i = 0; i < FrameNotches.Length; i++)
                {
                    int d = Mathf.RoundToInt(FrameNotches[i] * Frame / MsPerCol);
                    Notch(mid - d, 3, line);
                    Notch(mid + d, 3, line);
                }
                cv.Apply();
                _number.Apply();
            }

            private void Notch(int x, int h, Color32 c) => _canvas.Rect(x, Track - h / 2, 1, h, c);

            private void Update()
            {
                _since += Time.unscaledDeltaTime;
                if (_since < Redraw || (_stats != null && !_stats.Dirty && !_needsRedraw)) return;
                _since = 0f;
                _needsRedraw = false;
                if (_stats != null) Draw();
            }

            private void OnDestroy()
            {
                if (_monitor >= 0 && _monitor < ByMonitor.Length && ByMonitor[_monitor] == this)
                    ByMonitor[_monitor] = null;
                if (_chartSprite != null) Destroy(_chartSprite);
                if (_numberSprite != null) Destroy(_numberSprite);
                if (_canvas?.Texture != null) Destroy(_canvas.Texture);
                if (_number?.Texture != null) Destroy(_number.Texture);
                if (_stats == null || _stats.Count == 0) return;
                var done = _stats.Copy();
                if (_monitor >= 0 && _monitor < OffsetStats.Live.Length && ReferenceEquals(OffsetStats.Live[_monitor], _stats))
                    OffsetStats.Finished[_monitor] = done;
            }
        }

        private sealed class ResultPanel : MonoBehaviour
        {
            private const int W = 140, H = 74;
            // Placed in the visible upper SubMonitor right-hand slot (x=+375, y=+740 in 1080x1920 monitor Canvas space,
            // directly between TRACK 1/4 at y>=+817 and the native FAST/LATE capsule nudged to y=+516..+664),
            // completely above the physical cabinet bezel covering y=+120..+509.
            private const float SlotX = 375f;
            private const float SlotYAboveFastLate = 740f;
            private const float SlotYSolo = 664f;
            private const float FastLateShiftY = -36f;
            private const float FastLateScale = 0.90f;
            private const float Delay = 0.75f, FadeIn = 0.25f;
            private static readonly Color32 Ink = TimingPixelCanvas.C(0x4d23cf),
                Mint = TimingPixelCanvas.C(0x90f4e4),
                Title = TimingPixelCanvas.C(0xf0d1f1),
                Body = TimingPixelCanvas.C(0xfff8ff),
                Lavender = TimingPixelCanvas.C(0xefe6ff),
                Lemon = TimingPixelCanvas.C(0xfffb83);

            private static readonly ResultPanel[] Current = new ResultPanel[2];

            private GameObject _owner;
            private Transform _fastLate;
            private Vector3 _fastLateBasePos;
            private Vector3 _fastLateBaseScale;
            private bool _fastLateCaptured;
            private RectTransform _panelRect;
            private float _unitScale = 1f;
            private CanvasGroup _group;
            private Texture2D _texture;
            private float _t;
            private bool _loggedVisible;

            private int _monitor = -1;

            internal static bool IsAttachedTo(int monitor, GameObject owner) =>
                monitor >= 0 && monitor < Current.Length && Current[monitor] != null && Current[monitor]._owner == owner;

            internal static void HideFor(int monitor)
            {
                if (monitor < 0 || monitor >= Current.Length) return;
                var panel = Current[monitor];
                if (panel != null)
                {
                    panel.RestoreFastLate();
                    panel.gameObject.SetActive(false);
                    Destroy(panel.gameObject);
                }
                Current[monitor] = null;
            }

            internal static void HideInactive()
            {
                for (int i = 0; i < Current.Length; i++)
                {
                    var p = Current[i];
                    if (p != null && (p._owner == null || !p._owner.activeInHierarchy))
                        HideFor(i);
                }
            }

            internal static void HideAll()
            {
                for (int i = 0; i < Current.Length; i++) HideFor(i);
            }

            internal static void Show(ResultMonitor owner, int monitor, OffsetStats stats)
            {
                if (!TimingArt.EnsureLoaded(_host)) return;
                if (Current[monitor] != null)
                {
                    Current[monitor].RestoreFastLate();
                    Destroy(Current[monitor].gameObject);
                    Current[monitor] = null;
                }

                Canvas rootCanvas = null;
                var subGroup = SubGroupRef != null ? SubGroupRef(owner) : null;
                var mainGroup = MainGroupRef != null ? MainGroupRef(owner) : null;
                if (subGroup != null) rootCanvas = subGroup.GetComponentInParent<Canvas>();
                if (rootCanvas == null && mainGroup != null) rootCanvas = mainGroup.GetComponentInParent<Canvas>();
                if (rootCanvas == null) rootCanvas = owner.GetComponentInChildren<Canvas>(true);
                while (rootCanvas != null && !rootCanvas.isRootCanvas && rootCanvas.transform.parent != null)
                {
                    var up = rootCanvas.transform.parent.GetComponentInParent<Canvas>();
                    if (up == null) break;
                    rootCanvas = up;
                }

                Transform parentTransform = rootCanvas != null ? rootCanvas.transform : owner.transform;
                var pc = Paint(stats);

                var go = new GameObject("AmeOffsetResultPanel", typeof(RectTransform));
                go.layer = parentTransform.gameObject.layer;
                var rt = go.GetComponent<RectTransform>();
                rt.SetParent(parentTransform, false);
                rt.SetAsLastSibling();

                // Match the monitor's own camera/canvas sorting layer while sorting just above SubMonitor & CommonTimer
                // (never ScreenSpaceOverlay, so Singularity 90-degree portal and KAngel FadeProcess curtains work naturally).
                if (rootCanvas != null)
                {
                    int topLayerId = rootCanvas.sortingLayerID;
                    int topOrder = rootCanvas.sortingOrder + 5;
                    foreach (var c in owner.GetComponentsInChildren<Canvas>(true))
                    {
                        if (c == null) continue;
                        if (SortingLayer.GetLayerValueFromID(c.sortingLayerID) > SortingLayer.GetLayerValueFromID(topLayerId) ||
                            (c.sortingLayerID == topLayerId && c.sortingOrder >= topOrder))
                        {
                            topLayerId = c.sortingLayerID;
                            topOrder = c.sortingOrder + 2;
                        }
                    }
                    foreach (var timer in Object.FindObjectsOfType<CommonTimer>())
                    {
                        if (timer == null || timer.MonitorIndex != monitor) continue;
                        var tc = timer.GetComponentInParent<Canvas>();
                        if (tc != null && tc.sortingLayerID == topLayerId && tc.sortingOrder >= topOrder)
                            topOrder = tc.sortingOrder + 1;
                    }
                    var subCanvas = go.AddComponent<Canvas>();
                    subCanvas.overrideSorting = true;
                    subCanvas.sortingLayerID = topLayerId;
                    subCanvas.sortingOrder = topOrder;
                }

                var panel = go.AddComponent<ResultPanel>();
                panel._monitor = monitor;
                panel._owner = owner.gameObject;
                panel._panelRect = rt;
                panel._group = go.AddComponent<CanvasGroup>();
                panel._group.alpha = 0f;
                panel._group.blocksRaycasts = false;
                panel._group.interactable = false;
                panel._texture = pc.Texture;

                var fastLateGo = FastLateObjRef != null ? FastLateObjRef(owner) : null;
                if (fastLateGo != null)
                {
                    panel._fastLate = fastLateGo.transform;
                    panel._fastLateBasePos = panel._fastLate.localPosition;
                    panel._fastLateBaseScale = panel._fastLate.localScale;
                    panel._fastLateCaptured = true;
                }

                var canvasRect = parentTransform as RectTransform;
                float cw = (canvasRect != null && canvasRect.rect.width > 10f) ? canvasRect.rect.width : 1080f;
                panel._unitScale = cw / 1080f;

                var raw = go.AddComponent<RawImage>();
                raw.texture = pc.Texture;
                raw.raycastTarget = false;

                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.localScale = Vector3.one;
                rt.localRotation = Quaternion.identity;
                rt.sizeDelta = new Vector2(W * 2f * panel._unitScale, H * 2f * panel._unitScale);
                bool hasFastLate = panel._fastLate != null && panel._fastLate.gameObject.activeSelf;
                float targetY = hasFastLate ? SlotYAboveFastLate : SlotYSolo;
                rt.anchoredPosition = new Vector2(SlotX * panel._unitScale, targetY * panel._unitScale);

                Current[monitor] = panel;
                _host?.Log($"[ResultPanel] attached monitor={monitor} hits={stats.Count} centre={stats.Centre:+0.0;-0.0;0.0}ms spread={stats.Spread:0.0}ms canvas={rootCanvas?.name ?? "self"} fastLate={hasFastLate}");
            }

            private void RestoreFastLate()
            {
                if (_fastLateCaptured && _fastLate != null)
                {
                    _fastLate.localPosition = _fastLateBasePos;
                    _fastLate.localScale = _fastLateBaseScale;
                }
            }

            private void LateUpdate()
            {
                if (_owner == null)
                {
                    Destroy(gameObject);
                    return;
                }
                if (!_owner.activeInHierarchy)
                {
                    _group.alpha = 0f;
                    _t = 0f;
                    return;
                }

                bool hasFastLate = _fastLate != null && _fastLate.gameObject.activeInHierarchy;
                if (hasFastLate && _fastLateCaptured)
                {
                    _fastLate.localPosition = new Vector3(
                        _fastLateBasePos.x,
                        _fastLateBasePos.y + FastLateShiftY * _unitScale,
                        _fastLateBasePos.z);
                    _fastLate.localScale = new Vector3(
                        _fastLateBaseScale.x * FastLateScale,
                        _fastLateBaseScale.y * FastLateScale,
                        _fastLateBaseScale.z);
                }

                if (_panelRect != null)
                {
                    float targetY = hasFastLate ? SlotYAboveFastLate : SlotYSolo;
                    _panelRect.anchoredPosition = new Vector2(SlotX * _unitScale, targetY * _unitScale);
                }

                _t += Time.unscaledDeltaTime;
                float a = Mathf.Clamp01((_t - Delay) / FadeIn);
                _group.alpha = a * a * (3f - 2f * a);
                if (!_loggedVisible && _group.alpha >= 0.99f)
                {
                    _loggedVisible = true;
                    _host?.Log("[ResultPanel] visible alpha=1");
                }
            }

            private void OnDestroy()
            {
                if (_monitor >= 0 && _monitor < Current.Length && Current[_monitor] == this)
                    Current[_monitor] = null;
                RestoreFastLate();
                if (_texture != null) Destroy(_texture);
            }

            private static TimingPixelCanvas Paint(OffsetStats s)
            {
                var cv = new TimingPixelCanvas(W, H);
                cv.Clear(new Color32(0, 0, 0, 0));
                int w = W - 2, h = H - 2;
                cv.Rect(2, 2, w, h, new Color32(Ink.r, Ink.g, Ink.b, 128));
                cv.Rect(0, 0, w, h, Ink);
                cv.Rect(1, 1, w - 2, h - 2, Mint);
                cv.Rect(3, 3, w - 6, h - 6, Ink);
                int x0 = 4, y0 = 4, iw = w - 8;
                cv.Rect(x0, y0, iw, 14, Title);
                cv.DrawResultWindowTitle(x0 + 4, y0 + 1, Ink);
                for (int k = 0; k < 3; k++)
                {
                    int bx = x0 + iw - 3 - 9 * (3 - k) + 2;
                    cv.Rect(bx, y0 + 3, 7, 7, Ink);
                    cv.Rect(bx + 1, y0 + 4, 5, 5, Title);
                }
                cv.Rect(x0, y0 + 14, iw, 1, Ink);
                int by = y0 + 15, bh = h - 4 - by;
                cv.Rect(x0, by, iw, bh, Body);

                const int cols = 121, mid = 60, chartH = 26;
                const float msPerCol = 2.5f, frame = 16.666666f;
                int cx = x0 + (iw - cols) / 2, cy = by + 3, axis = cy + chartH;
                int crit = Mathf.RoundToInt(frame / msPerCol), perf = Mathf.RoundToInt(3 * frame / msPerCol);
                cv.Rect(cx + mid - perf, cy, 2 * perf + 1, chartH, Lavender);
                cv.Rect(cx + mid - crit, cy, 2 * crit + 1, chartH, new Color32(Lemon.r, Lemon.g, Lemon.b, 200));

                var col = new float[cols];
                float max = 0f;
                for (int c = 0; c < cols; c++)
                {
                    float ms = (c - mid) * msPerCol, sum = 0f;
                    for (int k = -1; k <= 1; k++)
                    {
                        int b = Mathf.RoundToInt(ms) + k + OffsetStats.RangeMs;
                        if (b >= 0 && b < OffsetStats.Bins) sum += s.Density[b];
                    }
                    col[c] = sum;
                    if (sum > max) max = sum;
                }
                for (int c = 0; c < cols && max > 0f; c++)
                {
                    int hg = Mathf.RoundToInt(col[c] / max * (chartH - 2));
                    if (hg <= 0) continue;
                    float ms = (c - mid) * msPerCol;
                    var sc = ms < -frame ? TimingArt.FastColor : ms > frame ? TimingArt.LateColor : (Color)Ink;
                    var full = new Color32((byte)(sc.r * 255), (byte)(sc.g * 255), (byte)(sc.b * 255), 255);
                    cv.Rect(cx + c, axis - hg + 1, 1, hg - 1, new Color32(full.r, full.g, full.b, 110));
                    cv.Set(cx + c, axis - hg, full);
                }
                cv.Rect(cx, axis, cols, 1, Ink);
                int[] ticks = { 0, mid - perf, mid - crit, mid, mid + crit, mid + perf, cols - 1 };
                for (int i = 0; i < ticks.Length; i++)
                {
                    int t = ticks[i];
                    cv.Rect(cx + t, axis + 1, 1, t == mid || t == 0 || t == cols - 1 ? 3 : 2, Ink);
                }
                int mx = cx + mid + Mathf.Clamp(Mathf.RoundToInt(s.Centre / msPerCol), -mid, mid);
                cv.Rect(mx, cy, 1, chartH, new Color32(Ink.r, Ink.g, Ink.b, 200));
                cv.Rect(mx - 2, cy - 1, 5, 1, Ink);
                cv.Rect(mx - 1, cy, 3, 1, Ink);

                cv.Blit(TimingArt.FastWord, cx + 1, cy + 1, new Color32(255, 255, 255, 255));
                if (TimingArt.LateWord != null)
                    cv.Blit(TimingArt.LateWord, cx + cols - TimingArt.LateWord.width - 1, cy + 1, new Color32(255, 255, 255, 255));

                int ty = axis + 5;
                int c0 = Mathf.RoundToInt(s.Centre);
                string centre = (c0 > 0 ? "+" : "") + c0 + "ms";
                string spread = "±" + Mathf.RoundToInt(s.Spread) + "ms";
                var ct = c0 < 0 ? TimingArt.FastColor : c0 > 0 ? TimingArt.LateColor : (Color)Ink;
                int tw = TimingPixelCanvas.TextWidth(centre) + 4 + TimingPixelCanvas.TextWidth(spread);
                int tx = cx + (cols - tw) / 2;
                tx += cv.Text(centre, tx, ty, new Color32((byte)(ct.r * 255), (byte)(ct.g * 255), (byte)(ct.b * 255), 255)) + 4;
                cv.Text(spread, tx, ty, TimingPixelCanvas.C(0x6f6290));
                cv.Apply();
                return cv;
            }
        }
    }
}
