using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Ame.Api.Unity;
using SinMod.Api.Input;

namespace AmeRuntime.ModHost
{
    internal sealed partial class PluginScope : INoteJudgements, IKernelStatus, IOverlayHost
    {
        [DllImport("ame_kernel.dll", CharSet = CharSet.Unicode)]
        private static extern void AmeAllsSetActiveCard(string accessCode20);

        public IDisposable OnNoteJudged(Action<NoteJudgement> callback) =>
            Track(AmeJudgeHooks.Judged.Subscribe(Guard(callback)));

        public IDisposable OnNoteCompleted(Action<NoteCompletion> callback) =>
            Track(AmeJudgeHooks.Completed.Subscribe(Guard(callback)));

        public IDisposable OnTrackCompleted(Action<TrackSummary> callback) =>
            Track(AmeJudgeHooks.TrackDone.Subscribe(Guard(callback)));

        public KernelTelemetry SampleTelemetry()
        {
            bool ok = ExoskeletonLink.TryQuery(out var exo);
            string root = Boot.RootDir ?? "";
            string saves = string.IsNullOrEmpty(root) ? "" : Path.Combine(root, "saves");
            return new KernelTelemetry(
                isActive: ok && exo.IsActive,
                isVideoPaced: ok && exo.IsVideoPaced,
                isSingularity: ok && exo.IsSingularity,
                isTearing: ok && exo.IsTearingActive,
                isAudioArmed: ok && exo.IsAudioArmed,
                isAudioExclusive: ok && exo.IsAudioExclusive,
                isRtBoost: ok && exo.IsRtBoost,
                audioBufferFrames: ok ? exo.AudioBufferFrames : 0u,
                audioSampleRate: ok ? exo.AudioSampleRate : 0u,
                audioLatencyMs: ok ? exo.AudioLatencyMs : 0f,
                presentCount: ok ? exo.PresentCount : 0u,
                activeBuses: Patches.AmePulseBridge.ActiveBusSummary,
                activeModsCount: AmePluginHost.LoadedCount,
                activeCardName: Patches.ArcadeFlow.ActiveCardLabel,
                rootDirectory: root,
                savesDirectory: saves,
                configPath: AmeRuntimeConfig.ConfigPath ?? "");
        }

        public IReadOnlyList<AmeCardItem> GetAimeCards(out string activeCard)
        {
            var aime = AmeRuntimeConfig.Current.Aime;
            activeCard = aime?.ActiveCard ?? "";
            var list = new List<AmeCardItem>();
            if (aime?.Cards == null) return list;
            for (int i = 0; i < aime.Cards.Length; i++)
            {
                var c = aime.Cards[i];
                if (c == null || string.IsNullOrWhiteSpace(c.AccessCode)) continue;
                bool active = string.Equals(c.Name, activeCard, StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(c.AccessCode, activeCard, StringComparison.OrdinalIgnoreCase);
                list.Add(new AmeCardItem(c.Name, c.AccessCode, active));
            }
            return list;
        }

        public bool SelectAimeCard(string nameOrCode, bool tapNow = false)
        {
            if (_closed || Faulted || string.IsNullOrWhiteSpace(nameOrCode)) return false;
            var aime = AmeRuntimeConfig.Current.Aime;
            string targetName = nameOrCode.Trim();
            string targetCode = null;
            if (aime?.Cards != null)
            {
                for (int i = 0; i < aime.Cards.Length; i++)
                {
                    var c = aime.Cards[i];
                    if (c == null || string.IsNullOrWhiteSpace(c.AccessCode)) continue;
                    if (string.Equals(c.Name, targetName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(c.AccessCode, targetName, StringComparison.OrdinalIgnoreCase))
                    {
                        targetName = string.IsNullOrWhiteSpace(c.Name) ? c.AccessCode : c.Name;
                        targetCode = c.AccessCode.Trim();
                        break;
                    }
                }
            }
            if (targetCode == null && IsTwentyDigits(targetName))
                targetCode = targetName;
            if (string.IsNullOrEmpty(targetCode)) return false;

            if (aime != null) aime.ActiveCard = targetName;
            AmeRuntimeConfig.PatchSection("aime", new Dictionary<string, string> { ["activeCard"] = targetName });
            if (tapNow)
            {
                try { AmeAllsSetActiveCard(targetCode); }
                catch (Exception ex) { AmeLog.Warn("[Aime] AmeAllsSetActiveCard failed", ex); return false; }
            }
            return true;
        }

        public bool AddAimeCard(string name, string accessCode, bool makeActive = true)
        {
            if (_closed || Faulted || !IsTwentyDigits(accessCode)) return false;
            string cleanCode = accessCode.Trim();
            string cleanName = string.IsNullOrWhiteSpace(name) ? ("Card " + cleanCode.Substring(16)) : name.Trim();
            return AmeRuntimeConfig.UpsertAimeCard(cleanName, cleanCode, makeActive, tapCode =>
            {
                try { AmeAllsSetActiveCard(tapCode); } catch { }
            });
        }

        private static bool IsTwentyDigits(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim();
            if (s.Length != 20) return false;
            for (int i = 0; i < 20; i++)
                if (s[i] < '0' || s[i] > '9') return false;
            return true;
        }

        public string ReadConfigJson() => AmeRuntimeConfig.ReadRawJson();

        public bool PatchConfigSection(string section, IReadOnlyDictionary<string, string> updates)
        {
            if (_closed || Faulted || string.IsNullOrWhiteSpace(section) || updates == null) return false;
            return AmeRuntimeConfig.PatchSection(section, updates);
        }

        public IDisposable SuppressFallbackStatusStrip()
        {
            if (_closed || Faulted) return new CallbackDisposable(null);
            Patches.AmeUnityTicker.SuppressStrip(1);
            return Track(new CallbackDisposable(() => Patches.AmeUnityTicker.SuppressStrip(-1)));
        }

        public uint RawButtonMask => Patches.AmePulseBridge.RawButtonMask;
        public ulong RawTouchMask => Patches.AmePulseBridge.RawTouchMask;
        public bool IsModalCaptured => AmePluginHost.FocusStack?.AnyCaptured == true;

        public IDisposable AcquireModalFocus(int player = 0, int priority = 100, Action onPreempted = null)
        {
            if (_closed || Faulted || AmePluginHost.Lifecycle.IsInGameplay)
                return new CallbackDisposable(null);
            var prio = priority >= 200 ? FocusPriority.SinModOverlay : FocusPriority.PluginModal;
            var req = new FocusRequest(player, prio, Id)
            {
                OnPreempted = onPreempted == null ? null : Guard(onPreempted)
            };
            return Track(AmePluginHost.FocusStack.Acquire(req));
        }

        public IDisposable RegisterAction(string actionId, string label, Action<int> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            var safe = Guard(handler);
            return Track(AmePluginHost.Actions.RegisterDescribed(actionId, label, Id, ev => safe(ev.Player)));
        }

        public bool InvokeAction(string actionId, int player = 0) =>
            !_closed && !Faulted && AmePluginHost.Actions.TryInvoke(actionId, player);

        public IReadOnlyList<ActionBindingInfo> GetRegisteredActions() =>
            AmePluginHost.Actions.GetRegisteredActions();
    }
}
