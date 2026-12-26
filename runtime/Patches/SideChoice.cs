using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using DB;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Monitor;
using Process;
using Process.AdvertiseCommercial;
using UnityEngine;
using UnityEngine.UI;
using Area = Manager.InputManager.TouchPanelArea;
using Cue = Mai2.Mai2Cue.Cue;
using Object = UnityEngine.Object;
using Page = Process.MusicSelectProcess.SubSequence;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// The plate at the bottom of the song and category pages of a two-player credit. Touching it parts the players:
    /// each goes on with a song select page of their own. Touching it again joins them, once both are choosing the
    /// same track. When both are through with their credits the title screen is one again.
    /// </summary>
    internal static class SideChoice
    {
        private enum Offer { None, Apart, Together, Wait, Uneven }

        // The two sensors under the plate; the game leaves them alone on these pages.
        private static readonly Area[] Touch = { Area.E5, Area.D5 };

        private static readonly AccessTools.FieldRef<ProcessManager, LinkedList<ProcessManager.ProcessControle>> Running =
            AccessTools.FieldRefAccess<ProcessManager, LinkedList<ProcessManager.ProcessControle>>("_processList");
        private static readonly FieldInfo Stage = Need("_mainSequence"), Pages = Need("_currentPlayerSubSequence"), Extra = Need("_extraSlotFlag"),
            SongSort = Need("_musicSortSetting"), PlayStatus = Need("_playStatusSetting"), Curtains = AccessTools.Field(typeof(FadeProcess), "fadeObject");
        private static readonly MethodInfo Category = AccessTools.Method(typeof(MusicSelectProcess), "GetSelectCategoryID") ?? throw new MissingMethodException("GetSelectCategoryID");

        private static readonly Plate[] Plates = new Plate[2];
        private static bool _sameCredit;            // parted, and neither has finished the credit since
        private static FadeProcess _curtain;        // when it is closed, _behind happens
        private static Action _behind;

        private static FieldInfo Need(string name) => AccessTools.Field(typeof(MusicSelectProcess), name) ?? throw new MissingFieldException(nameof(MusicSelectProcess), name);

        internal static void Install(Harmony h) =>
            h.Patch(AccessTools.DeclaredMethod(typeof(FadeProcess), nameof(FadeProcess.ProcessingProcess)), prefix: new HarmonyMethod(typeof(SideChoice), nameof(CurtainClosed)));

        internal static void Forget() { _sameCredit = false; _curtain = null; _behind = null; }

        private static void CurtainClosed(FadeProcess __instance)
        {
            if (_curtain == null || !ReferenceEquals(__instance, _curtain)) return;
            var behind = _behind;
            _curtain = null;
            _behind = null;
            behind();
        }

        /// <summary>Once per frame, between the sides' turns.</summary>
        internal static void Frame(ProcessDataContainer boxA, ProcessDataContainer boxB)
        {
            if (!DualSide.Seeded) { Together(boxA); return; }
            bool titleA = AtTitle(boxA, out bool busyA), titleB = AtTitle(boxB, out bool busyB);
            if (titleA || titleB) _sameCredit = false;
            if (titleA && titleB && !busyA && !busyB) { DualSide.Unite(); return; }
            Parted(boxA, boxB);
        }

        private static void Together(ProcessDataContainer box)
        {
            var select = Select(box);
            bool offer = select != null && select.IsEntry(0) && select.IsEntry(1) && Choosing(select, 0) && Choosing(select, 1)
                && !GameManager.IsCourseMode && !GameManager.IsEventMode && !GameManager.IsTutorial && !select.IsConnectionFolder();
            for (int player = 0; player < 2; player++) Show(player, select, offer ? Offer.Apart : Offer.None);
            if (!offer || !(Touched(0) || Touched(1))) return;
            for (int player = 0; player < 2; player++) SoundManager.PlaySE(Cue.SE_SYS_FIX, player);
            Behind(Leave(select, box, true), curtain =>
            {
                _sameCredit = true;
                DualSide.Part(((GameObject[])Curtains.GetValue(curtain))[1].transform);
            });
        }

        private static void Parted(ProcessDataContainer boxA, ProcessDataContainer boxB)
        {
            var boxes = new[] { boxA, boxB };
            var select = new[] { Select(boxA), Select(boxB) };
            bool both = _sameCredit && select[0] != null && Choosing(select[0], 0) && select[1] != null && Choosing(select[1], 1);
            bool even = both && Tracks(0) == Tracks(1);
            for (int player = 0; player < 2; player++)
            {
                bool here = _sameCredit && select[player] != null && Choosing(select[player], player);
                Show(player, select[player], !here ? Offer.None : even ? Offer.Together : both ? Offer.Uneven : Offer.Wait);
                if (!here || _curtain != null || !Touched(player)) continue;
                SoundManager.PlaySE(even ? Cue.SE_SYS_FIX : Cue.SE_ENTRY_AIME_ERROR, player);
                if (!even) continue;
                SoundManager.PlaySE(Cue.SE_SYS_FIX, 1 - player);
                As(1, () => Leave(select[1], boxB, false));
                As(0, () => Behind(Leave(select[0], boxA, true), _ => { if (_sameCredit) DualSide.Rejoin(); _sameCredit = false; }));
                return;
            }
        }

        private static void As(int side, Action what)
        {
            int was = DualSide.Switch(side);
            try { what(); }
            finally { DualSide.Switch(was); }
        }

        // What must agree before one credit can hold both: its log has one line per track with a score for each player.
        private static string Tracks(int side)
        {
            string tracks = null;
            As(side, () => tracks = GameManager.MusicTrackNumber + "/" + Singleton<GamePlayManager>.Instance.GetScoreListCount() + "/" + GameManager.GetMaxTrackCount());
            return tracks;
        }

        private static bool Touched(int player)
        {
            foreach (var area in Touch) if (InputManager.GetTouchPanelAreaDown(player, area)) return true;
            return false;
        }

        // ---- the screens of a flow

        private static MusicSelectProcess Select(ProcessDataContainer box)
        {
            foreach (var step in Running(box.processManager))
                if (step.State == ProcessManager.ProcessState.Update && step.Process is MusicSelectProcess select) return Stage.GetValue(select).ToString() == "Update" ? select : null;
            return null;
        }

        private static bool Choosing(MusicSelectProcess select, int player)
        {
            var page = ((Page[])Pages.GetValue(select))[player];
            return (page == Page.Music || page == Page.Genre) && !select.IsInputLocking(player);
        }

        // Busy: a curtain is moving. A flow that was switched off for good has nothing on and does not hold the other one up.
        private static bool AtTitle(ProcessDataContainer box, out bool busy)
        {
            bool title = Running(box.processManager).Count == 0;
            busy = false;
            foreach (var step in Running(box.processManager))
            {
                if (step.State == ProcessManager.ProcessState.Released) continue;
                if (step.Process is FadeProcess) busy = true;
                else if (step.Process is AdvertiseProcess || step.Process is AdvDemoProcess || step.Process is AdvertiseCommercialProcess) title = true;
            }
            return title;
        }

        private static void Behind(FadeProcess curtain, Action<FadeProcess> what)
        {
            _curtain = curtain;
            _behind = () => what(curtain);
        }

        /// <summary>Closes the curtain on a song select page; a new one opens at the same song if the flow goes on.</summary>
        private static FadeProcess Leave(MusicSelectProcess select, ProcessDataContainer box, bool goesOn)
        {
            KeepPlace(select);
            if (GameManager.IsFreedomMode) GameManager.PauseFreedomModeTimer(true);
            box.processManager.ClearTimeoutAction();
            box.processManager.IsTimeCounting(false);
            box.processManager.SetVisibleTimers(false);
            SoundManager.PreviewEnd();
            SoundManager.StopBGM(2);
            Stage.SetValue(select, Enum.Parse(Stage.FieldType, "Release"));
            var curtain = goesOn ? new FadeProcess(box, select, new MusicSelectProcess(box)) : new FadeProcess(box, select);
            box.processManager.AddProcess(curtain, 50);
            return curtain;
        }

        // As MusicSelectProcess.OnGameStart leaves it for the page after the song.
        private static void KeepPlace(MusicSelectProcess select)
        {
            GameManager.SortMusicSetting = (SortMusicID)SongSort.GetValue(select);
            GameManager.SortCategorySetting = select.CategorySortSetting;
            GameManager.PlayStatusSetting = (PlaystatusTabID)PlayStatus.GetValue(select);
            GameManager.CategoryIndex = (int)Category.Invoke(select, null);
            GameManager.MusicIndex = select.CurrentMusicSelect;
            GameManager.ExtraFlag = (int)Extra.GetValue(select);
            GameManager.SelectScoreType = (int)select.ScoreType;
            var song = select.GetCombineMusic(0);
            int id = song?.musicSelectData == null ? 0 : song.GetID(select.ScoreType);
            for (int player = 0; player < 2; player++)
            {
                var user = Singleton<UserDataManager>.Instance.GetUserData(player);
                if (!user.IsEntry) continue;
                user.Extend.SortMusicSetting = GameManager.SortMusicSetting;
                user.Extend.SortCategorySetting = GameManager.SortCategorySetting;
                user.Extend.PlayStatusSetting = GameManager.PlayStatusSetting;
                user.Extend.CategoryIndex = GameManager.CategoryIndex;
                user.Extend.MusicIndex = GameManager.MusicIndex;
                user.Extend.ExtraFlag = GameManager.ExtraFlag;
                user.Extend.SelectScoreType = GameManager.SelectScoreType;
                user.Extend.SelectDifficultyID = GameManager.SelectDifficultyID[player] = (int)select.CurrentDifficulty[player];
                if (id > 3) user.Extend.SelectMusicID = GameManager.SelectMusicID[player] = id;      // 2 and 3 are the random cards
            }
        }

        // ---- the plate

        private static readonly Dictionary<Offer, Sprite> Faces = new Dictionary<Offer, Sprite>();

        private static void Show(int player, MusicSelectProcess select, Offer offer)
        {
            var monitor = select != null ? select.MonitorArray[player] : null;
            var plate = Plates[player];
            if (monitor == null) { plate?.Hide(); return; }
            if (plate == null || plate.Monitor != monitor)
            {
                if (offer == Offer.None) return;
                plate = Plates[player] = new Plate(monitor);
            }
            plate.Show(offer);
        }

        private static Sprite Face(Offer offer)
        {
            if (Faces.TryGetValue(offer, out var face)) return face;
            using (var from = typeof(SideChoice).Assembly.GetManifestResourceStream("side-" + offer.ToString().ToLowerInvariant() + ".png") ?? throw new FileNotFoundException(offer.ToString()))
            {
                var bytes = new byte[from.Length];
                from.Read(bytes, 0, bytes.Length);
                var image = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                image.LoadImage(bytes);
                image.filterMode = FilterMode.Point;
                face = Sprite.Create(image, new Rect(0, 0, image.width, image.height), new Vector2(0.5f, 0.5f));
                face.hideFlags = HideFlags.HideAndDontSave;         // the game sweeps unused assets at every curtain
                return Faces[offer] = face;
            }
        }

        // One OS font for every plate: a new song select page builds a new plate, and each used to load its own.
        private static Font _clockFont;

        private static Font ClockFont()
        {
            if (_clockFont != null) return _clockFont;
            _clockFont = Font.CreateDynamicFontFromOSFont(new[] { "Bahnschrift", "Segoe UI", "Arial" }, 42);
            _clockFont.hideFlags = HideFlags.HideAndDontSave;      // the game sweeps unused assets at every curtain
            return _clockFont;
        }

        private sealed class Plate
        {
            private const float AtY = -352f, ClockY = -480f, StockClock = 100000f;      // below 100 s the game shows its own countdown, unless its timers stand still
            internal readonly MusicSelectMonitor Monitor;
            private readonly GameObject _root, _clock;
            private readonly Image _face;
            private readonly Text _time;
            private Offer _offer;
            private float _since;
            private int _second = -1;

            internal Plate(MusicSelectMonitor monitor)
            {
                Monitor = monitor;
                var main = monitor.transform.Find("Canvas/Main") ?? throw new MissingMemberException("MusicSelectMonitor Canvas/Main");
                _root = Child(main, "Ame.Side", Vector2.zero);
                var front = _root.AddComponent<Canvas>();
                front.overrideSorting = true;
                front.sortingLayerID = main.GetComponentInParent<Canvas>().sortingLayerID;
                front.sortingOrder = 32000;
                _face = Child(_root.transform, "Plate", new Vector2(0, AtY)).AddComponent<Image>();
                _face.raycastTarget = false;
                _clock = Child(_root.transform, "Clock", new Vector2(0, ClockY));
                var pill = _clock.AddComponent<Image>();
                pill.color = new Color32(58, 16, 110, 235);
                pill.raycastTarget = false;
                ((RectTransform)_clock.transform).sizeDelta = new Vector2(150, 58);
                _time = Child(_clock.transform, "Time", Vector2.zero).AddComponent<Text>();
                _time.font = ClockFont();
                _time.fontSize = 42;
                _time.fontStyle = FontStyle.Bold;
                _time.alignment = TextAnchor.MiddleCenter;
                _time.raycastTarget = false;
                ((RectTransform)_time.transform).sizeDelta = new Vector2(150, 58);
            }

            private static GameObject Child(Transform parent, string name, Vector2 at)
            {
                var child = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
                var place = (RectTransform)child.transform;
                place.SetParent(parent, false);
                place.anchorMin = place.anchorMax = place.pivot = new Vector2(0.5f, 0.5f);
                place.anchoredPosition = at;
                return child;
            }

            internal void Hide() { if (_root) _root.SetActive(false); }

            internal void Show(Offer offer)
            {
                if (offer == Offer.None) { _offer = offer; Hide(); return; }
                if (_offer != offer)
                {
                    _offer = offer;
                    _since = Time.unscaledTime;
                    _face.sprite = Face(offer);
                    _face.SetNativeSize();
                }
                _root.SetActive(true);
                float grown = Mathf.Clamp01((Time.unscaledTime - _since) / 0.18f);
                _face.transform.localScale = Vector3.one * (0.7f + 0.3f * Mathf.Sin(grown * Mathf.PI * 0.62f) / Mathf.Sin(Mathf.PI * 0.62f));
                bool runs = GameManager.IsFreedomMode && GameManager.IsFreedomCountDown && !AmeRuntimeConfig.Current.Gameplay.InfiniteFreedomTime;
                long left = runs ? GameManager.GetFreedomModeMSec() : 0;
                _clock.SetActive(left > (AmeRuntimeConfig.Current.Gameplay.InfiniteTime ? 0 : StockClock));
                int second = (int)(left / 1000);
                if (second == _second) return;
                _second = second;
                _time.text = $"{second / 60}:{second % 60:00}";
            }
        }
    }
}
