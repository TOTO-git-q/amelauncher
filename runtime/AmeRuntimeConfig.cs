using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Ame.Packages;

namespace AmeRuntime
{
    public sealed class AmeConfigRoot
    {
        [JsonKey("schemaVersion")] public int SchemaVersion { get; set; } = 1;
        [JsonKey("cartridgePath")] public string CartridgePath { get; set; } = "";
        [JsonKey("network")]       public AmeNetworkConfig Network { get; set; }
        [JsonKey("aime")]          public AmeAimeConfig Aime { get; set; }
        [JsonKey("display")]       public AmeDisplayConfig Display { get; set; }
        [JsonKey("audio")]         public AmeAudioConfig Audio { get; set; }
        [JsonKey("timing")]        public AmeTimingConfig Timing { get; set; }
        [JsonKey("gameplay")]      public AmeGameplayConfig Gameplay { get; set; }
        [JsonKey("visuals")]       public AmeVisualsConfig Visuals { get; set; }
        [JsonKey("pulse")]         public AmePulseConfig Pulse { get; set; }
        [JsonKey("mods")]          public Dictionary<string, Dictionary<string, string>> Mods { get; set; }
    }

    public sealed class AmeNetworkConfig
    {
        [JsonKey("mode")] public string Mode { get; set; } = "online";
        [JsonKey("server")]     public string Server { get; set; } = "play.mumur.net";
        [JsonKey("aimeDb")]     public string AimeDb { get; set; } = "aime.mumur.net";
        [JsonKey("keychip")]    public string Keychip { get; set; } = "";
        [JsonKey("subnet")]     public string Subnet { get; set; } = "192.168.172.0";
        [JsonKey("platformId")] public string PlatformId { get; set; } = "ACA2-99A00000206";
        [JsonKey("region")]     public int Region { get; set; } = 1;
        [JsonKey("useHttps")]   public bool UseHttps { get; set; }
        // Login downloads in flight at once (LoginDownloads). 1 = the game's own one-by-one order.
        [JsonKey("loginLanes")] public int LoginLanes { get; set; } = 4;
    }

    public sealed class AmeCardConfig
    {
        [JsonKey("name")]       public string Name { get; set; }
        [JsonKey("accessCode")] public string AccessCode { get; set; }
    }

    public sealed class AmeAimeConfig
    {
        [JsonKey("activeCard")] public string ActiveCard { get; set; }
        [JsonKey("secondCard")] public string SecondCard { get; set; } = "";
        [JsonKey("cards")]      public AmeCardConfig[] Cards { get; set; }
        // A real card reader's segatools aimeio DLL, in the game folder unless rooted; "" = none (CardReader).
        [JsonKey("readerDll")]  public string ReaderDll { get; set; } = "hinata.dll";
    }

    public sealed class AmeDisplayConfig
    {
        [JsonKey("monitorIndex")]   public int MonitorIndex { get; set; } = 1;
        [JsonKey("width")]          public int Width { get; set; } = 1080;
        [JsonKey("height")]         public int Height { get; set; } = 1920;
        [JsonKey("singlePlayer")]   public bool SinglePlayer { get; set; } = true;
        // Two players on one cabinet, who may part on the song select page and play on independently (DualSide).
        // Needs the two-cabinet picture, so it overrides singlePlayer.
        [JsonKey("dualSide")]       public bool DualSide { get; set; }
        [JsonKey("secondMonitorIndex")] public int SecondMonitorIndex { get; set; }
        [JsonKey("secondDisplay")]  public string SecondDisplay { get; set; } = "";
        [JsonKey("singularity")]    public bool Singularity { get; set; } = true;
        [JsonKey("exoskeletonV6")]  public bool ExoskeletonV6 { get; set; } = true;
        [JsonKey("targetDisplay")]  public string TargetDisplay { get; set; } = "";
        [JsonKey("selfHealOrient")] public int SelfHealOrient { get; set; }
        [JsonKey("selfHealW")]      public int SelfHealW { get; set; }
        [JsonKey("selfHealH")]      public int SelfHealH { get; set; }
        [JsonKey("selfHealHz")]     public int SelfHealHz { get; set; }
        [JsonKey("rotateFlip180")]  public bool RotateFlip180 { get; set; }
    }

    public sealed class AmeAudioConfig
    {
        [JsonKey("exclusiveWasapi")] public bool ExclusiveWasapi { get; set; } = true;
        [JsonKey("bufferMs")]        public int BufferMs { get; set; } = 4;
        // CRI server rate in Hz (CriServer); every sound start waits for one of its ticks. 0 = the scene's own rate.
        [JsonKey("criServerHz")]     public int CriServerHz { get; set; } = 480;
    }

    public sealed class AmeTimingConfig
    {
        [JsonKey("adjustOffsetFrames")] public float AdjustOffsetFrames { get; set; } = 0f;
        [JsonKey("judgeOffsetFrames")]  public float JudgeOffsetFrames { get; set; } = 0f;
        [JsonKey("touchOffsetMs")]      public float TouchOffsetMs { get; set; } = 0f;
        // Hold the score clock to the music (MusicClock). false = stock free-running stopwatch.
        [JsonKey("musicLock")]          public bool MusicLock { get; set; } = true;
        // Send each answer sound early with CRI pre-delay so it lands on time (AnswerSound). false = stock per-frame send.
        [JsonKey("answerOnTime")]       public bool AnswerOnTime { get; set; } = true;
    }

    public sealed class AmeGameplayConfig
    {
        [JsonKey("infiniteTime")]        public bool InfiniteTime { get; set; } = true;
        [JsonKey("infiniteFreedomTime")] public bool InfiniteFreedomTime { get; set; } = true;
        [JsonKey("freedomTimeSeconds")]  public int FreedomTimeSeconds { get; set; } = 600;
        [JsonKey("unlockAll")]           public bool UnlockAll { get; set; } = true;
        [JsonKey("inifTicket")]          public bool InifTicket { get; set; } = true;
        [JsonKey("utageRatingUnlock")]   public bool UtageRatingUnlock { get; set; } = true;
        [JsonKey("quickRetry")]          public bool QuickRetry { get; set; } = true;
        [JsonKey("quickRetryWaitMs")]    public double QuickRetryWaitMs { get; set; } = 300;
        [JsonKey("fastTrackSkip")]       public bool FastTrackSkip { get; set; } = true;
        [JsonKey("warningSkip")]         public bool WarningSkip { get; set; } = true;
        [JsonKey("categoryInput")]       public string CategoryInput { get; set; }
        [JsonKey("photoMode")]           public string PhotoMode { get; set; }
        [JsonKey("scoreAutoSave")]       public bool ScoreAutoSave { get; set; } = true;
        // At login, send this server the bests made here on other channels or offline (ScoreKeeper, ScoreLedger).
        [JsonKey("scoreCarryOver")]      public bool ScoreCarryOver { get; set; } = true;
        // Offline mode: play on the bests and rating of the launcher's active card instead of an empty guest table.
        [JsonKey("offlineScores")]       public bool OfflineScores { get; set; } = true;
        [JsonKey("levelDecimal")]        public bool LevelDecimal { get; set; } = true;
        [JsonKey("answerSoundOffsetMs")] public float AnswerSoundOffsetMs { get; set; } = 0f;
        [JsonKey("lockCredits")]         public int LockCredits { get; set; } = 22;
        [JsonKey("freeplay")]            public bool Freeplay { get; set; } = false;
    }

    public sealed class AmeVisualsConfig
    {
        [JsonKey("centerReticle")]    public bool CenterReticle { get; set; } = true;
        [JsonKey("timingBar")]        public bool TimingBar { get; set; } = true;
        [JsonKey("statusStrip")]      public bool StatusStrip { get; set; } = true;
        [JsonKey("disableMask")]      public bool DisableMask { get; set; } = false;
    }

    public sealed class AmePulseRuleConfig
    {
        [JsonKey("label")]      public string Label { get; set; } = "";
        [JsonKey("vid")]        public int Vid { get; set; }
        [JsonKey("pid")]        public int Pid { get; set; }
        [JsonKey("byteOffset")] public int ByteOffset { get; set; }
        [JsonKey("bitMask")]    public int BitMask { get; set; }
        [JsonKey("invert")]     public bool Invert { get; set; }
        [JsonKey("targetKind")] public string TargetKind { get; set; } = "btn";
        [JsonKey("targetBit")]  public int TargetBit { get; set; }
    }

    public sealed class AmePulseConfig
    {
        [JsonKey("ledSync")]         public bool LedSync { get; set; } = true;
        [JsonKey("fn1Action")]       public string Fn1Action { get; set; } = "none";
        [JsonKey("fn2Action")]       public string Fn2Action { get; set; } = "none";
        [JsonKey("fn3Action")]       public string Fn3Action { get; set; } = "none";
        [JsonKey("keyboardMatrix")]  public bool KeyboardMatrix { get; set; } = true;
        [JsonKey("polarTouch")]      public bool PolarTouch { get; set; } = true;
        [JsonKey("serialTouchPort")] public string SerialTouchPort { get; set; } = "";
        [JsonKey("serialTouchBaud")] public int SerialTouchBaud { get; set; } = 115200;
        [JsonKey("serialLedPort")]   public string SerialLedPort { get; set; } = "";
        [JsonKey("serialLedBaud")]   public int SerialLedBaud { get; set; } = 115200;
        [JsonKey("customRules")]     public List<AmePulseRuleConfig> CustomRules { get; set; } = new List<AmePulseRuleConfig>();
    }

    public static class AmeRuntimeConfig
    {
        private static readonly object Gate = new object();
        public static AmeConfigRoot Current { get; private set; } = Complete(new AmeConfigRoot());
        public static string ConfigPath { get; private set; } = "";

        public static void Load(string path)
        {
            lock (Gate)
            {
                if (!string.IsNullOrWhiteSpace(path)) ConfigPath = path;
                AmeConfigRoot loaded = null;
                try
                {
                    if (!string.IsNullOrWhiteSpace(ConfigPath) && File.Exists(ConfigPath))
                        loaded = AmeJson.Bind<AmeConfigRoot>(AmeJson.Parse(File.ReadAllText(ConfigPath, Encoding.UTF8)));
                }
                catch (Exception ex)
                {
                    AmeLog.Warn("Config load failed (using defaults)", ex);
                }
                Current = Complete(loaded ?? new AmeConfigRoot());
                _wallet = WalletText(Current.Aime);
                string offsets=Environment.GetEnvironmentVariable("AME_SESSION_CALIBRATION");
                if (!string.IsNullOrEmpty(offsets) && offsets.Length<256)
                {
                    try
                    {
                        var input=AmeJson.Bind<Ame.Packages.Calibration>(AmeJson.Parse(offsets));
                        if (input?.Valid==true)
                        {
                            Current.Timing.AdjustOffsetFrames=input.adjust;
                            Current.Timing.JudgeOffsetFrames=input.judge;
                            Current.Timing.TouchOffsetMs=input.touch;
                            AmeLog.Info("[Devices] matched=1");
                        }
                    }
                    catch (Exception) { AmeLog.Warn("[Devices] 保留原有偏移"); }
                }
                var display = Environment.GetEnvironmentVariable("AME_SESSION_DISPLAY");
                if (!string.IsNullOrEmpty(display))
                {
                    try
                    {
                        var selected = AmeJson.Bind<AmeDisplayConfig>(AmeJson.Parse(display));
                        if (selected != null && selected.Width > 0 && selected.Height > 0 &&
                            (!string.IsNullOrEmpty(selected.TargetDisplay) ||
                             (selected.MonitorIndex==0 && !selected.Singularity))) Current.Display = selected;
                    }
                    catch (Exception ex) { AmeLog.Warn("[Display] invalid session geometry", ex); }
                }
            }
        }

        /// <summary>Gives every section an instance, so absent sections read as their defaults.</summary>
        private static AmeConfigRoot Complete(AmeConfigRoot c)
        {
            if (c.Network == null) c.Network = new AmeNetworkConfig();
            if (c.Aime == null) c.Aime = new AmeAimeConfig();
            if (c.Display == null) c.Display = new AmeDisplayConfig();
            if (c.Audio == null) c.Audio = new AmeAudioConfig();
            if (c.Timing == null) c.Timing = new AmeTimingConfig();
            if (c.Gameplay == null) c.Gameplay = new AmeGameplayConfig();
            if (c.Visuals == null) c.Visuals = new AmeVisualsConfig();
            if (c.Pulse == null) c.Pulse = new AmePulseConfig();
            if (c.Pulse.CustomRules == null) c.Pulse.CustomRules = new List<AmePulseRuleConfig>();
            if (c.Mods == null) c.Mods = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            return c;
        }

        public static bool TryUpdateModSettings(string modId, IReadOnlyDictionary<string, string> updates)
        {
            lock (Gate)
            {
                if (string.IsNullOrWhiteSpace(modId) || updates == null) return false;
                try { Ame.Packages.ModPreferences.Write(ConfigPath,modId,updates); }
                catch (Exception e) { AmeLog.Warn("Plugin preferences not saved",e); return false; }
                if (!Current.Mods.TryGetValue(modId, out var dict) || dict == null)
                {
                    dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    Current.Mods[modId] = dict;
                }
                foreach (var kv in updates) dict[kv.Key] = kv.Value ?? "";
                return true;
            }
        }

        /// <summary>
        /// What the launcher may change while the game runs, as the file has it now: the on-screen switches (visuals)
        /// and the wallet.
        /// </summary>
        /// <returns>True when the file has another wallet than before. A card picked in the game stays until then.</returns>
        internal static bool TakeLive()
        {
            lock (Gate)
            {
                var fresh = Complete(AmeJson.Bind<AmeConfigRoot>(AmeJson.Parse(File.ReadAllText(ConfigPath, Encoding.UTF8))));
                Current.Visuals = fresh.Visuals;
                string wallet = WalletText(fresh.Aime);
                if (wallet == _wallet) return false;
                _wallet = wallet;
                Current.Aime = fresh.Aime;
                return true;
            }
        }

        private static string _wallet = "";

        /// <summary>The cards as name / access code pairs.</summary>
        internal static IEnumerable<KeyValuePair<string, string>> Wallet() =>
            (Current.Aime.Cards ?? Array.Empty<AmeCardConfig>()).Where(c => c != null).Select(c => new KeyValuePair<string, string>(c.Name, c.AccessCode));

        /// <summary>The 20 digits of the card in use, or "".</summary>
        internal static string ActiveCode => CardWallet.Active(Current.Aime.ActiveCard, Wallet());

        private static string WalletText(AmeAimeConfig aime) => aime.ActiveCard + "\n" +
            string.Join("\n", (aime.Cards ?? Array.Empty<AmeCardConfig>()).Where(c => c != null).Select(c => c.Name + "\t" + c.AccessCode));

        public static string ReadRawJson()
        {
            lock (Gate)
            {
                try { return !string.IsNullOrWhiteSpace(ConfigPath) && File.Exists(ConfigPath) ? File.ReadAllText(ConfigPath, Encoding.UTF8) : "{}"; }
                catch { return "{}"; }
            }
        }

        /// <summary>
        /// Changes keys of one section in ame.json and in <see cref="Current"/>. Every other key, including the ones
        /// only the launcher or the native kernel understand (display.pacer, audio.mode, ...) and values that hold
        /// for this session only, stays as it is.
        /// </summary>
        public static bool PatchSection(string sectionName, IReadOnlyDictionary<string, string> updates)
        {
            if (string.IsNullOrWhiteSpace(sectionName) || updates == null) return false;
            lock (Gate)
            {
                try
                {
                    var saved = ModPreferences.Update(ConfigPath, root =>
                    {
                        JsonObject section = root.GetOrAddObject(sectionName, ignoreCase: true);
                        foreach (var kv in updates)
                            if (!string.IsNullOrWhiteSpace(kv.Key)) section.Set(kv.Key, Typed(section, kv.Key, kv.Value ?? ""), ignoreCase: true);
                    });
                    var fresh = Complete(AmeJson.Bind<AmeConfigRoot>(saved));
                    var home = Keyed(typeof(AmeConfigRoot), sectionName);
                    if (home == null || !home.PropertyType.IsClass) return true;
                    if (home.PropertyType.IsGenericType) { home.SetValue(Current, home.GetValue(fresh, null), null); return true; }
                    foreach (string key in updates.Keys)
                    {
                        var property = Keyed(home.PropertyType, key);
                        if (property != null) property.SetValue(home.GetValue(Current, null), property.GetValue(home.GetValue(fresh, null), null), null);
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    AmeLog.Warn("Config PatchSection failed", ex);
                    return false;
                }
            }
        }

        private static PropertyInfo Keyed(Type type, string key)
        {
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                if (Attribute.GetCustomAttribute(property, typeof(JsonKeyAttribute)) is JsonKeyAttribute name &&
                    string.Equals(name.Name, key, StringComparison.OrdinalIgnoreCase)) return property;
            return null;
        }

        // A key the file already has as text stays text (a card may be called "123"); a new one becomes
        // true/false or a number when it reads like one.
        private static object Typed(JsonObject section, string key, string text)
        {
            foreach (var item in section.Items)
                if (string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase) && item.Value is string) return text;
            if (bool.TryParse(text, out bool flag)) return flag;
            if (text.Length < 20 && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) &&
                !double.IsNaN(number) && !double.IsInfinity(number))
                return new JsonNumber(number.ToString("R", CultureInfo.InvariantCulture));
            return text;
        }

        public static bool UpsertAimeCard(string name, string accessCode, bool makeActive, Action<string> onTap)
        {
            lock (Gate)
            {
                try
                {
                    string shown = name;
                    var saved = ModPreferences.Update(ConfigPath, root =>
                    {
                        JsonObject aime = root.GetOrAddObject("aime", ignoreCase: true);
                        var cards = aime.TryGet("cards", out object raw) && raw is List<object> list ? list : new List<object>();
                        string Text(JsonObject card, string key) => card.TryGet(key, out object v) ? v as string ?? "" : "";
                        shown = CardWallet.FreeName(name, accessCode, cards.OfType<JsonObject>()
                            .Select(c => new KeyValuePair<string, string>(Text(c, "name"), Text(c, "accessCode"))));
                        var held = cards.OfType<JsonObject>().FirstOrDefault(c => CardWallet.Digits(Text(c, "accessCode")) == CardWallet.Digits(accessCode));
                        if (held == null) cards.Add(held = new JsonObject());
                        held.Set("name", shown);
                        held.Set("accessCode", accessCode);
                        aime.Set("cards", cards, ignoreCase: true);
                        if (makeActive) aime.Set("activeCard", shown, ignoreCase: true);
                    });
                    Current.Aime.Cards = Complete(AmeJson.Bind<AmeConfigRoot>(saved)).Aime.Cards;
                    if (makeActive)
                    {
                        Current.Aime.ActiveCard = shown;
                        onTap?.Invoke(accessCode);
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    AmeLog.Warn("UpsertAimeCard failed", ex);
                    return false;
                }
            }
        }
    }
}
