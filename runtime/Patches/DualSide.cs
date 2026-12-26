using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using AMDaemon;
using HarmonyLib;
using MAI2.Util;
using Main;
using Manager;
using Net;
using Net.Packet;
using Net.Packet.Helper;
using Process;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Scripting;
using SinMod.Api;
using Credit = Manager.Credit;
using Object = UnityEngine.Object;
using Type = System.Type;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// Two independent games in one. The stock game is one ProcessManager walking one credit through its screens,
    /// drawn on two monitors, and that is how every credit begins. On the song select page the players may part
    /// (SideChoice): then side A (left cabinet, 1P) keeps that manager and side B (right cabinet, 2P) gets its own,
    /// each with one real monitor and one nobody sees, so either believes it is a cabinet with a single player on it.
    /// They take turns within a frame; SideState, SideInput and SideSound make sure the one that runs finds its own
    /// credit, hears its own player and speaks to its own cabinet. When the players join again, or both are done,
    /// side B ends and side A has the whole cabinet.
    /// </summary>
    internal static class DualSide
    {
        private const int MaxRestarts = 3;
        private const long HeldGarbageLimit = 1500L << 20;      // bytes the managed heap may grow while the other side plays

        internal static bool Enabled { get; private set; }
        /// <summary>The players have parted: side B exists.</summary>
        internal static bool Seeded { get; private set; }
        /// <summary>Whose flow is running: 0 = A, 1 = B, -1 = the machine (values at rest are A's).</summary>
        internal static int Current { get; private set; } = -1;
        internal static PageFlow PagesB { get; private set; } = new PageFlow(null);
        internal static bool CanMaintain => !Seeded || PagesB.CanMaintain;

        private static SideState _state;
        private static ProcessDataContainer _boxA, _boxB;
        private static ProcessManager _flowB;
        private static Transform _left, _right, _hiddenA, _hiddenB, _cover;
        private static int _restarts;
        private static bool _failed;
        private static bool _warmingStarted;
        private static readonly List<Object> WarmAssets = new List<Object>();
        private static AccessTools.FieldRef<long> _freedomTime;
        private static Action<bool> _setFreedomCountDown;
        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.StdCall)]
        private delegate void PreferReader(int player);
        private static PreferReader _preferReader, _shareReader;
        private static int _askingForCard = -1;

        internal static void Install(Harmony h)
        {
            if (!AmeRuntimeConfig.Current.Display.DualSide) return;
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(DualSide), name);
            MethodInfo Of(Type type, string name, Type[] args = null) =>
                AccessTools.Method(type, name, args) ?? throw new MissingMethodException(type.Name, name);

            _freedomTime = AccessTools.StaticFieldRefAccess<long>(AccessTools.Field(typeof(GameManager), "_freedomTime"));
            _setFreedomCountDown = (Action<bool>)Delegate.CreateDelegate(typeof(Action<bool>), AccessTools.PropertySetter(typeof(GameManager), "IsFreedomCountDown"));
            IntPtr prefer = ExoskeletonLink.GetKernelProc("AmeAllsPreferReader");
            if (prefer != IntPtr.Zero) _preferReader = System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<PreferReader>(prefer);
            IntPtr share = ExoskeletonLink.GetKernelProc("AmeAllsShareReader");
            if (share != IntPtr.Zero) _shareReader = System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<PreferReader>(share);
            SideInput.Install(h);
            SideSound.Install(h);

            h.Patch(Of(typeof(GameMainObject), "Start"), postfix: Hook(nameof(ShowBoth)));
            SideRest.Install(h);
            SideChoice.Install(h);
            FreedomForTwo.Install(h);

            // where side B begins and ends
            h.Patch(Of(typeof(WarningProcess), "EndWarning"), prefix: Hook(nameof(Seed)));
            h.Patch(Of(typeof(ProcessManager), nameof(ProcessManager.OnGotoTestMode)), prefix: Hook(nameof(FoldWith)));
            h.Patch(Of(typeof(ProcessManager), nameof(ProcessManager.OnGotoErrorMode)), prefix: Hook(nameof(FoldWith)));
            h.Patch(Of(typeof(GameMain), nameof(GameMain.OnApplicationQuit)), prefix: Hook(nameof(Fold)));

            // whose turn it is
            foreach (string step in new[] { nameof(ProcessManager.Update), nameof(ProcessManager.LateUpdate) })
                h.Patch(Of(typeof(ProcessManager), step), prefix: Hook(nameof(TurnBegins)), finalizer: Hook(step == nameof(ProcessManager.Update) ? nameof(UpdateEnds) : nameof(LateUpdateEnds)));
            h.Patch(Of(typeof(MonoBehaviour), nameof(MonoBehaviour.StartCoroutine), new[] { typeof(IEnumerator) }), prefix: Hook(nameof(Coroutine)));
            h.Patch(Of(typeof(PacketHelper), nameof(PacketHelper.StartPacket)), postfix: Hook(nameof(PacketStarted)));
            h.Patch(Of(typeof(PacketComponent), "Update"), prefix: Hook(nameof(TaggedBegins)), finalizer: Hook(nameof(TurnEnds)));
            h.Patch(Of(typeof(ShopPartnerGetWindow), "Update"), prefix: Hook(nameof(PlacedBegins)), finalizer: Hook(nameof(TurnEnds)));
            foreach (string cue in new[] { "Bgm", "Jingle", "Se", "SeLoop", "Voice" })
            {
                var type = AccessTools.TypeByName("Process.TimelineSound." + cue + "PlayableBehaviour") ?? throw new TypeLoadException(cue);
                foreach (string step in new[] { "OnBehaviourPlay", "OnBehaviourPause", "PrepareFrame", "OnGraphStop" })
                {
                    var method = AccessTools.DeclaredMethod(type, step);
                    if (method != null) h.Patch(method, prefix: Hook(nameof(TimelineBegins)), finalizer: Hook(nameof(TurnEnds)));
                }
            }

            // the machine's services, once per side
            h.Patch(Of(typeof(AmManager), "Execute_Run"), postfix: Hook(nameof(ServeB)), transpiler: Hook(nameof(AnyWidth)));
            h.Patch(Of(typeof(Credit), "CheckUpdate"), prefix: Hook(nameof(CreditBefore)), postfix: Hook(nameof(CreditAfter)));
            h.Patch(Of(typeof(Credit), "OnCoinInHook"), postfix: Hook(nameof(CoinForB)));
            h.Patch(Of(typeof(GameManager), nameof(GameManager.UpdateGameTimer)), postfix: Hook(nameof(FreedomClockB)));
            foreach (string name in new[] { nameof(AimeReaderManager.EnableRead), nameof(AimeReaderManager.Execute) })
                h.Patch(Of(typeof(AimeReaderManager), name), transpiler: Hook(nameof(OwnReader)));
            foreach (string name in new[] { "OnStart", "OnRelease", "ForceGC" })
                h.Patch(Of(typeof(GameProcess), name), transpiler: Hook(nameof(PoliteCollection)));

            Enabled = true;
            AmeLog.Info("[Dual] two players may part on the song select page");
        }

        // The camera always shows 1920 units of height; both cabinets are 2160 wide.
        // With two physical screens (DualScreen portals), Unity renders the native 2160x1920 two-cabinet canvas at full size;
        // on a single narrower screen, the camera steps back so both cabinets fit side-by-side.
        private static void ShowBoth()
        {
            var screen = AmeRuntimeConfig.Current.Display;
            if (Camera.main == null) return;
            if (ExoskeletonLink.TryQuery(out var exo) && exo.IsDualScreen)
            {
                Camera.main.aspect = 2160f / 1920f;
                Camera.main.orthographicSize = 960f;
                return;
            }
            int w = Screen.width > 0 ? Screen.width : screen.Width;
            int h = Screen.height > 0 ? Screen.height : screen.Height;
            if (w <= 0 || h <= 0) return;
            Camera.main.orthographicSize = Mathf.Max(Camera.main.orthographicSize, 1080f * h / w);
        }

        private static IEnumerator WarmScreensRoutine()
        {
            yield return null;
            string[] prefabs =
            {
                "Process/MusicSelect/MusicSelectProcess",
                "Process/TrackStart/TrackStartProcess",
                "Process/Game/GameProcess",
                "Process/Result/ResultProcess",
                "Process/NextTrack/NextTrackProcess",
            };
            GameObject musicSelectPrefab = null;
            foreach (string path in prefabs)
            {
                while (InSong(0) || InSong(1)) yield return null;
                var req = Resources.LoadAsync<GameObject>(path);
                if (req == null) continue;
                while (!req.isDone) yield return null;
                if (req.asset != null)
                {
                    req.asset.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                    WarmAssets.Add(req.asset);
                    if (path.EndsWith("MusicSelectProcess", StringComparison.Ordinal))
                        musicSelectPrefab = req.asset as GameObject;
                }
                yield return null;
            }
            foreach (string sheet in new[] { "Process/MusicSelect/Sprites/Option", "Process/MusicSelect/Sprites/Sort" })
            {
                while (InSong(0) || InSong(1)) yield return null;
                var sprites = Resources.LoadAll<Sprite>(sheet);
                if (sprites != null)
                {
                    foreach (var sp in sprites)
                    {
                        if (sp == null) continue;
                        sp.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                        WarmAssets.Add(sp);
                    }
                }
                yield return null;
            }
            if (musicSelectPrefab != null)
                PreparedCards.BeginDualPool(musicSelectPrefab);
            AmeLog.Info($"[Dual] pinned {WarmAssets.Count} core UI assets resident to minimize cross-side page load stalls");
        }

        // The cabinet's graphics board fault: a picture under 2160 wide is error 912. Any screen will do here.
        private static IEnumerable<CodeInstruction> AnyWidth(IEnumerable<CodeInstruction> code)
        {
            foreach (var op in code)
            {
                if (op.opcode == OpCodes.Ldc_R4 && (float)op.operand == 2160f) op.operand = 0f;
                yield return op;
            }
        }

        /// <summary>What a side plays and what it scored, so a mix-up between the sides shows in the log.</summary>
        internal static void Report(GamePhase phase)
        {
            if (!Enabled || phase != GamePhase.Game && phase != GamePhase.Result) return;
            for (int player = 0; player < 2; player++)
            {
                if (Seeded ? player != Current : !Singleton<UserDataManager>.Instance.GetUserData(player).IsEntry) continue;
                var score = Singleton<GamePlayManager>.Instance.GetGameScore(player);
                AmeLog.Info($"[Dual] {player + 1}P {phase}{(Seeded ? " on their own" : "")}: song={GameManager.SelectMusicID[player]} level={GameManager.SelectDifficultyID[player]} track={GameManager.MusicTrackNumber}"
                    + (phase == GamePhase.Result && score != null ? $" achievement={score.GetAchivement():0.0000}" : ""));
            }
        }

        // ---- turns

        /// <summary>Makes a side the running one and returns whose turn it was. Undo with another Switch.</summary>
        internal static int Switch(int to)
        {
            int from = Current;
            if (from == to || !Seeded) return from;
            if (from == 1 || to == 1) _state.Trade();
            SideInput.Switch(from, to);
            Current = to;
            return from;
        }

        private static void TurnBegins(ProcessManager __instance, out int __state)
        {
            bool b = ReferenceEquals(__instance, _flowB);
            __state = Switch(b ? 1 : 0);
        }

        /// <summary>
        /// Both sides share the main thread: a screen one of them loads holds up the other one's song. Counts, for the
        /// side in a song, the frames that came late and names what the other side was showing at the worst of them.
        /// </summary>
        private static class Hitches
        {
            private sealed class Song { internal int Frames, Over25, Over50, Over100, Hit; internal string[] At = new string[8]; internal float[] Ms = new float[8]; }
            private static readonly Song[] Playing = new Song[2];

            internal static void Frame(float ms)
            {
                for (int side = 0; side < 2; side++)
                {
                    bool inSong = InSong(side);
                    if (!inSong) { if (Playing[side] != null) Report(side); continue; }
                    if (Playing[side] == null) { Playing[side] = new Song(); continue; }     // its own loading frame
                    var song = Playing[side];
                    song.Frames++;
                    if (ms <= 25f) continue;
                    song.Over25++;
                    if (ms > 50f) { song.Over50++; song.Hit += SideRest.Hit(side, ms); }
                    if (ms > 100f) song.Over100++;
                    int least = 0;
                    for (int i = 1; i < song.Ms.Length; i++) if (song.Ms[i] < song.Ms[least]) least = i;
                    if (ms > song.Ms[least]) { song.Ms[least] = ms; song.At[least] = PageOf(1 - side) + "@" + song.Frames; }
                }
            }

            private static void Report(int side)
            {
                var song = Playing[side];
                Playing[side] = null;
                Array.Sort(song.Ms, song.At);
                var worst = new List<string>();
                for (int i = song.Ms.Length - 1; i >= 0 && song.Ms[i] > 0; i--) worst.Add($"{song.Ms[i]:0}ms({song.At[i]})");
                AmeLog.Info($"[Dual] {side + 1}P song: frames={song.Frames} over25={song.Over25} over50={song.Over50} over100={song.Over100} notesDuringOver50={song.Hit} worst, with the other side's screen: {string.Join(" ", worst.ToArray())}");
            }
        }

        internal static bool InSong(int side) => PageOf(side) == GamePhase.Game && _noGc[side];

        private static GamePhase PageOf(int side) => (side == 1 ? PagesB : ModHost.AmePluginHost.Lifecycle?.Pages)?.Phase ?? GamePhase.Other;

        private static void TurnEnds(int __state) => Switch(__state);

        private static void UpdateEnds(ProcessManager __instance, int __state)
        {
            Switch(__state);
            if (_boxA == null || ReferenceEquals(__instance, _flowB)) return;
            if (!InSong(0) && !InSong(1)) PreparedCards.StepDualPool();
            if (!Seeded) { Choice(); return; }
            SideRest.Frame(Time.unscaledDeltaTime * 1000f);
            Hitches.Frame(Time.unscaledDeltaTime * 1000f);
            _flowB.Update();
            if (_failed) Restart();
            // One reader, and both title screens listen to it: the side already at its card prompt goes first.
            int asking = PageOf(1) == GamePhase.Entry && PageOf(0) != GamePhase.Entry ? 1 : 0;
            if (asking != _askingForCard) _preferReader?.Invoke(_askingForCard = asking);
            Choice();
        }

        private static void Choice()
        {
            try { SideChoice.Frame(_boxA, _boxB); }
            catch (Exception ex) { AmeLog.Error("[Dual] joining or parting the players", ex); }
        }

        private static void LateUpdateEnds(ProcessManager __instance, int __state)
        {
            Switch(__state);
            if (!Seeded || ReferenceEquals(__instance, _flowB)) return;
            _flowB.LateUpdate();
            if (_failed) Restart();
        }

        // Work a side leaves behind to run on its own later still belongs to it. Side B's ends with that side B:
        // once it is closed, a step of it would run on side A's values (Switch does nothing then), or after a
        // restart on the next side B's.
        private sealed class SideRoutine : IEnumerator
        {
            private readonly IEnumerator _work;
            private readonly int _side, _life;
            internal SideRoutine(IEnumerator work, int side, int life) { _work = work; _side = side; _life = life; }
            public bool MoveNext()
            {
                if (_side == 1 && (!Seeded || _life != _lifeB)) return false;
                int was = Switch(_side);
                try { return _work.MoveNext(); }
                finally { Switch(was); }
            }
            public object Current
            {
                get
                {
                    object step = _work.Current;
                    return step is IEnumerator nested && !(step is SideRoutine) ? new SideRoutine(nested, _side, _life) : step;
                }
            }
            public void Reset() => _work.Reset();
        }

        /// <summary>Counts the side Bs that were closed; work started by one carries the count of its time.</summary>
        private static int _lifeB;

        private static void Coroutine(ref IEnumerator routine)
        {
            if (Current >= 0 && routine != null && !(routine is SideRoutine)) routine = new SideRoutine(routine, Current, _lifeB);
        }

        private sealed class SideTag : MonoBehaviour { internal int Side; }

        private static void PacketStarted(GameObject __result)
        {
            if (Current >= 0 && __result != null) __result.AddComponent<SideTag>().Side = Current;
        }

        private static void TaggedBegins(PacketComponent __instance, out int __state)
        {
            var tag = Seeded ? __instance.GetComponent<SideTag>() : null;
            __state = Switch(tag != null ? tag.Side : Current);
        }

        private static void PlacedBegins(Component __instance, out int __state) => __state = Switch(SideOf(__instance.transform));

        private static readonly Dictionary<object, int> Timelines = new Dictionary<object, int>();

        private static void TimelineBegins(object __instance, Playable playable, MethodBase __originalMethod, out int __state)
        {
            __state = Current;
            if (!Seeded) return;
            var director = playable.GetGraph().GetResolver() as Component;
            int side = director != null ? SideOf(director.transform) : -1;
            if (side < 0) Timelines.TryGetValue(__instance, out side);      // its screen is already gone
            else Timelines[__instance] = side;
            if (__originalMethod.Name == "OnGraphStop") Timelines.Remove(__instance);
            Switch(side);
        }

        private static int SideOf(Transform at)
        {
            for (; at != null; at = at.parent)
            {
                if (at == _left || at == _hiddenA) return 0;
                if (at == _right || at == _hiddenB) return 1;
            }
            return Current;
        }

        // ---- beginning and end

        // WarningProcess.EndWarning is about to put the title screen on: nobody has played yet, so what is here now is
        // what a side starts from.
        private static void Seed(ProcessDataContainer ___container)
        {
            if (Seeded || ReferenceEquals(___container, _boxB)) return;
            try
            {
                if (_state == null) _state = new SideState();
                _boxA = ___container;
                _left = _boxA.LeftMonitor;
                _right = _boxA.RightMonitor;
                SideChoice.Forget();
                SideSound.Split(false);
                _shareReader?.Invoke(1);
                if (!_warmingStarted && _boxA.monoBehaviour != null)
                {
                    _warmingStarted = true;
                    _boxA.monoBehaviour.StartCoroutine(WarmScreensRoutine());
                }
                AmeLog.Info($"[Dual] one cabinet, ready to part: {_state.Count} per-side values, {Aime.UnitCount} card reader(s)");
            }
            catch (Exception ex) { AmeLog.Error("[Dual] the players cannot part in this game", ex); _boxA = null; }
        }

        /// <summary>
        /// The credit becomes two, behind side A's closed curtain. Side A goes on with player 1 and side B begins on its
        /// own song select page with player 2.
        /// </summary>
        internal static void Part(Transform curtain)
        {
            bool moved = false;
            try
            {
                _hiddenA = Hidden(_right, "A");
                _hiddenB = Hidden(_left, "B");
                // What stands on the right belongs to side A, except its curtain: that covers side B's page until it is there.
                for (int i = _right.childCount - 1; i >= 0; i--)
                    if (_right.GetChild(i) != curtain) _right.GetChild(i).SetParent(_hiddenA, false);
                _boxA.RightMonitor = _hiddenA;
                _cover = curtain;
                _state.HandOver();
                moved = true;
                SideSound.Split(true);
                _shareReader?.Invoke(0);
                Seeded = true;
                _restarts = 0;
                EmptySeat(1);
                Tell(_boxA, ProcessType.CommonProcess, 20000);
                Tell(_boxA, ProcessType.PleaseWaitProcess, 20006);
                Begin(true);
                AmeLog.Info($"[Dual] parted at track {GameManager.MusicTrackNumber}");
            }
            catch (Exception ex)
            {
                AmeLog.Error("[Dual] could not part, playing on together", ex);
                Switch(-1);
                if (moved) _state.HandBack();
                Seeded = false;
                _flowB = null;
                SideSound.Split(false);
                _shareReader?.Invoke(1);
                Join();
            }
        }

        // As the game leaves a seat whose player cancelled.
        private static void EmptySeat(int seat)
        {
            var user = Singleton<UserDataManager>.Instance.GetUserData(seat);
            user.SetEntry(false);
            user.Initialize();
            Singleton<UserDataManager>.Instance.SetDefault(seat);
            Singleton<NetDataManager>.Instance.GetNetUserData(seat)?.Clear();
        }

        private static void Tell(ProcessDataContainer box, ProcessType to, int what, params object[] args) =>
            box.processManager.SendMessage(new Message(to, (ushort)what, args));

        private static void Begin(bool credit)
        {
            _failed = false;
            _flowB = new ProcessManager(FailedB);
            _boxB = new ProcessDataContainer
            {
                monoBehaviour = _boxA.monoBehaviour, assetManager = _boxA.assetManager, processManager = _flowB,
                LeftMonitor = _hiddenB, RightMonitor = _right,
            };
            int was = Switch(1);
            try
            {
                if (credit) EmptySeat(0);
                else
                {
                    Singleton<NetDataManager>.Instance.Initialize();
                    GameManager.Initialize();
                }
                var windows = new GenericProcess(_boxB);        // as StartupProcess does
                _flowB.AddProcess(windows, 51);
                _flowB.SetMessageManager(windows);
                _flowB.AddProcess(new CommonProcess(_boxB), 10);
                if (!credit) { _flowB.AddProcess(new AdvertiseProcess(_boxB), 49); return; }
                _flowB.AddProcess(new PleaseWaitProcess(_boxB), 50);
                _flowB.Update();                                // they are there before the first page that speaks to them
                Tell(_boxB, ProcessType.CommonProcess, 30001);
                Tell(_boxB, ProcessType.CommonProcess, 60001);   // not the title's "press to start"
                Tell(_boxB, ProcessType.CommonProcess, 50000);
                Tell(_boxB, ProcessType.CommonProcess, 50002, Monitor.CommonMonitor.SkyDaylight.MorningNow);
                _flowB.AddProcess(new MusicSelectProcess(_boxB), 20);
            }
            finally { Switch(was); }
        }

        private static Transform Hidden(Transform real, string side)
        {
            var spot = new GameObject("AmeRuntime.Unseen" + side) { layer = real.gameObject.layer }.transform;
            spot.SetParent(real.parent, false);
            spot.localPosition = real.localPosition;
            spot.localRotation = real.localRotation;
            spot.localScale = Vector3.zero;
            return spot;
        }

        // An error in side B costs side B its credit, not side A.
        private static void FailedB(Exception ex)
        {
            AmeLog.Error("[Dual] side B stopped", ex);
            _failed = true;
        }

        private static void Restart()
        {
            _failed = false;
            SideChoice.Forget();
            CloseB(true);
            if (++_restarts > MaxRestarts) { AmeLog.Warn("[Dual] side B stays off until the game restarts"); _flowB = new ProcessManager(FailedB); return; }
            Begin(false);
            AmeLog.Info($"[Dual] side B back on its title screen (restart {_restarts}/{MaxRestarts})");
        }

        private static void CloseB(bool logout)
        {
            int was = Switch(1);
            try
            {
                if (logout) NetPacketUtil.ForcedUserLogout();
                _state.ReaderB.EnableRead(false);
                _state.ReaderB.Execute();
                _flowB.OnApplicationQuit();
                SoundManager.StopAll();
            }
            catch (Exception ex) { AmeLog.Warn("[Dual] closing side B", ex); }
            finally
            {
                PagesB.Dispose();
                PagesB = new PageFlow(null);
                _noGc[1] = false;
                _lifeB++;
                Switch(was);
            }
            for (int i = _right.childCount - 1; i >= 0; i--) if (_right.GetChild(i) != _cover) Object.Destroy(_right.GetChild(i).gameObject);
            for (int i = _hiddenB.childCount - 1; i >= 0; i--) Object.Destroy(_hiddenB.GetChild(i).gameObject);
        }

        private static void FoldWith(ProcessManager __instance)
        {
            if (_boxA == null || !ReferenceEquals(__instance, _boxA.processManager)) return;
            SideChoice.Forget();
            Fold();
        }

        /// <summary>Both players are done: the title screen is one again.</summary>
        internal static void Unite() => Fold();

        /// <summary>Both players on one credit again, behind side A's closed curtain. Side A keeps running.</summary>
        internal static void Rejoin()
        {
            Fold(true);
            Tell(_boxA, ProcessType.CommonProcess, 20000);
            Tell(_boxA, ProcessType.PleaseWaitProcess, 20006);
        }

        private static void Fold() => Fold(false);

        private static void Fold(bool credit)
        {
            if (!Seeded) return;
            CloseB(!credit);
            Switch(-1);
            if (credit) _state.HandBack();
            Seeded = false;
            SideRest.Forget();
            _flowB = null;
            _noGc[0] = false;
            Join();
            SideSound.Split(false);
            _shareReader?.Invoke(1);
            AmeLog.Info(credit ? "[Dual] joined again" : "[Dual] one cabinet again");
        }

        private static void Join()
        {
            if (_boxA != null) _boxA.RightMonitor = _right;
            if (_hiddenA != null) for (int i = _hiddenA.childCount - 1; i >= 0; i--) _hiddenA.GetChild(i).SetParent(_right, false);
            foreach (var spot in new[] { _hiddenA, _hiddenB }) if (spot != null) Object.Destroy(spot.gameObject);
        }

        // ---- the machine's services

        private static void ServeB()
        {
            if (!Seeded) return;
            int was = Switch(1);
            try
            {
                _state.CreditB.Execute();
                _state.ReaderB.Execute();
            }
            finally { Switch(was); }
        }

        // "A coin just went in" is any change of the counter, which used to be right: nobody else could be paying.
        private static void CreditBefore(int ____prevCredit, out int __state) => __state = ____prevCredit;
        private static void CreditAfter(int ____prevCredit, ref bool ____addCoinNow, int __state)
        {
            if (Seeded && ____prevCredit < __state) ____addCoinNow = false;
        }

        // The daemon knows one listener, side A's.
        private static void CoinForB()
        {
            if (!Seeded) return;
            int was = Switch(1);
            try { _state.CreditB.OnCoinIn?.Invoke(); }
            finally { Switch(was); }
        }

        private static void FreedomClockB()
        {
            if (!Seeded || Current == 1) return;
            int was = Switch(1);
            try
            {
                bool counting = GameManager.IsFreedomCountDown;
                ref long left = ref _freedomTime();
                if (left <= 0) _setFreedomCountDown(false);
                FreedomForTwo.Ends(counting);
                if (GameManager.IsFreedomMode && GameManager.IsFreedomCountDown && !GameManager.IsFreedomTimerPause) left -= GameManager.GetGameMSecAdd();
            }
            finally { Switch(was); }
        }

        private static int ReaderIndex() => Current == 1 && Aime.UnitCount > 1 ? 1 : 0;

        private static IEnumerable<CodeInstruction> OwnReader(IEnumerable<CodeInstruction> code)
        {
            var units = AccessTools.PropertyGetter(typeof(Aime), nameof(Aime.Units));
            bool next = false;
            int found = 0;
            foreach (var op in code)
            {
                if (next)
                {
                    if (op.opcode != OpCodes.Ldc_I4_0) throw new NotSupportedException("AimeReaderManager no longer asks for reader 0");
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(DualSide), nameof(ReaderIndex))).MoveLabelsFrom(op);
                    next = false;
                    found++;
                    continue;
                }
                next = op.Calls(units);
                yield return op;
            }
            if (found == 0) throw new NotSupportedException("AimeReaderManager reader not found");
        }

        // ---- memory: one collector for two songs

        private static readonly bool[] _noGc = new bool[2];
        private static long _heapAfter;

        private static void SetGcMode(GarbageCollector.Mode mode)
        {
            // Together there is one flow, side A's, and its song must count as one (InSong(0)): the card pool and the
            // screen warm-up wait for it. Before, nothing was recorded then, and both ran in the middle of songs.
            int side = Current < 0 ? 0 : Current;
            _noGc[side] = mode == GarbageCollector.Mode.Disabled;
            GarbageCollector.GCMode = _noGc[0] || _noGc[1] ? GarbageCollector.Mode.Disabled : GarbageCollector.Mode.Enabled;
        }

        // The end of a song is when the stock game sweeps, and the sweep stops both sides. While the other side
        // plays it waits for that song's end instead, unless too much has piled up.
        private static void Collect()
        {
            bool busy = Current >= 0 && _noGc[1 - Current];
            long heap = GC.GetTotalMemory(false);
            if (busy && heap - _heapAfter < HeldGarbageLimit)
            {
                AmeLog.Info($"[Dual] side {(Current == 0 ? "A" : "B")} leaves its garbage ({heap >> 20} MB heap): the other side is playing");
                return;
            }
            var mode = GarbageCollector.GCMode;
            if (busy) { GarbageCollector.GCMode = GarbageCollector.Mode.Enabled; AmeLog.Warn($"[Dual] heap {heap >> 20} MB, sweeping during the other side's song"); }
            GC.Collect();
            if (busy) GarbageCollector.GCMode = mode;
            _heapAfter = GC.GetTotalMemory(false);
        }

        private static IEnumerable<CodeInstruction> PoliteCollection(IEnumerable<CodeInstruction> code)
        {
            var setMode = AccessTools.PropertySetter(typeof(GarbageCollector), nameof(GarbageCollector.GCMode));
            var collect = AccessTools.Method(typeof(GC), nameof(GC.Collect), Type.EmptyTypes);
            var tracks = AccessTools.Method(typeof(GameManager), nameof(GameManager.SetMaxTrack));
            foreach (var op in code)
            {
                if (op.Calls(setMode)) op.operand = AccessTools.Method(typeof(DualSide), nameof(SetGcMode));
                else if (op.Calls(collect)) op.operand = AccessTools.Method(typeof(DualSide), nameof(Collect));
                else if (op.Calls(tracks)) op.operand = AccessTools.Method(typeof(DualSide), nameof(LongSongTaken));
                yield return op;
            }
        }

        // A long song costs one track more. How many the credit has was settled at login, perhaps with a second player there.
        private static void LongSongTaken(bool useExternalSetting, bool isEntry1P, bool isEntry2P)
        {
            if (Seeded) GameManager.TempMaxTrackCount = GameManager.ThisMaxTrackCount - GameManager.PlayedLongMusicNum;
            else GameManager.SetMaxTrack(useExternalSetting, isEntry1P, isEntry2P);
        }
    }
}
