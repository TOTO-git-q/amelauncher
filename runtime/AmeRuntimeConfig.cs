using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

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
        [JsonKey("serialNo")]   public string SerialNo { get; set; } = "ACAE01A99999999";
        [JsonKey("region")]     public int Region { get; set; } = 1;
        [JsonKey("useHttps")]   public bool UseHttps { get; set; }
    }

    public sealed class AmeCardConfig
    {
        [JsonKey("name")]       public string Name { get; set; }
        [JsonKey("accessCode")] public string AccessCode { get; set; }
    }

    public sealed class AmeAimeConfig
    {
        [JsonKey("activeCard")] public string ActiveCard { get; set; }
        [JsonKey("cards")]      public AmeCardConfig[] Cards { get; set; }
    }

    public sealed class AmeDisplayConfig
    {
        [JsonKey("monitorIndex")]   public int MonitorIndex { get; set; } = 1;
        [JsonKey("width")]          public int Width { get; set; } = 1080;
        [JsonKey("height")]         public int Height { get; set; } = 1920;
        [JsonKey("singlePlayer")]   public bool SinglePlayer { get; set; } = true;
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
    }

    public sealed class AmeTimingConfig
    {
        [JsonKey("adjustOffsetFrames")] public float AdjustOffsetFrames { get; set; } = 0f;
        [JsonKey("judgeOffsetFrames")]  public float JudgeOffsetFrames { get; set; } = 0f;
        [JsonKey("touchOffsetMs")]      public float TouchOffsetMs { get; set; } = 0f;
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
        [JsonKey("fastEndGame")]         public bool FastEndGame { get; set; } = true;
        [JsonKey("warningSkip")]         public bool WarningSkip { get; set; } = true;
        [JsonKey("categoryInput")]       public string CategoryInput { get; set; }
        [JsonKey("photoMode")]           public string PhotoMode { get; set; }
        [JsonKey("scoreAutoSave")]       public bool ScoreAutoSave { get; set; } = true;
        [JsonKey("levelDecimal")]        public bool LevelDecimal { get; set; } = true;
        [JsonKey("flipCardDetails")]     public bool FlipCardDetails { get; set; } = true;
        [JsonKey("chartFilter")]         public string ChartFilter { get; set; } = "all";
        [JsonKey("quickSwipe")]          public bool QuickSwipe { get; set; } = true;
        [JsonKey("answerSoundOffsetMs")] public float AnswerSoundOffsetMs { get; set; } = 0f;
        [JsonKey("lockCredits")]         public int LockCredits { get; set; } = 22;
        [JsonKey("freeplay")]            public bool Freeplay { get; set; } = false;
        [JsonKey("maimollerIo")]         public bool MaimollerIo { get; set; } = true;
    }

    public sealed class AmeVisualsConfig
    {
        [JsonKey("centerReticle")]    public bool CenterReticle { get; set; } = true;
        [JsonKey("timingBar")]        public bool TimingBar { get; set; } = true;
        [JsonKey("statusStrip")]      public bool StatusStrip { get; set; } = true;
        [JsonKey("disableMask")]      public bool DisableMask { get; set; } = false;
        [JsonKey("pixelLaundryBoot")] public bool PixelLaundryBoot { get; set; } = false;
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
        [JsonKey("controllerKind")]  public string ControllerKind { get; set; } = "auto";
        [JsonKey("ledSync")]         public bool LedSync { get; set; } = true;
        [JsonKey("fn1Action")]       public string Fn1Action { get; set; } = "menu.toggle";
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
        /// Persists what the runtime owns, the per-mod settings under "mods", into ame.json.
        /// The file is re-read and patched in place, so every other key, including ones only the
        /// launcher or the native kernel understand (display.pacer, audio.mode, ...), stays as found.
        /// </summary>
        public static string ReadRawJson()
        {
            lock (Gate)
            {
                try { return !string.IsNullOrWhiteSpace(ConfigPath) && File.Exists(ConfigPath) ? File.ReadAllText(ConfigPath, Encoding.UTF8) : "{}"; }
                catch { return "{}"; }
            }
        }

        public static bool PatchSection(string sectionName, IReadOnlyDictionary<string, string> updates)
        {
            if (string.IsNullOrWhiteSpace(sectionName) || updates == null) return false;
            lock (Gate)
            {
                if (string.IsNullOrWhiteSpace(ConfigPath)) return false;
                try
                {
                    JsonObject root = new JsonObject();
                    bool bom = false;
                    if (File.Exists(ConfigPath))
                    {
                        byte[] raw = File.ReadAllBytes(ConfigPath);
                        bom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
                        int skip = bom ? 3 : 0;
                        root = AmeJson.Parse(Encoding.UTF8.GetString(raw, skip, raw.Length - skip)) as JsonObject
                               ?? new JsonObject();
                    }
                    JsonObject sec = root.GetOrAddObject(sectionName, ignoreCase: true);
                    foreach (var kv in updates)
                    {
                        if (string.IsNullOrWhiteSpace(kv.Key)) continue;
                        string v = kv.Value ?? "";
                        if (string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)) sec.Set(kv.Key, true, ignoreCase: true);
                        else if (string.Equals(v, "false", StringComparison.OrdinalIgnoreCase)) sec.Set(kv.Key, false, ignoreCase: true);
                        else if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double num) && v.Length < 20 && !(v.Length == 20))
                            sec.Set(kv.Key, num, ignoreCase: true);
                        else sec.Set(kv.Key, v, ignoreCase: true);
                    }
                    string jsonOut = AmeJson.Write(root);
                    string tmp = $"{ConfigPath}.{System.Diagnostics.Process.GetCurrentProcess().Id}.{Guid.NewGuid():N}.tmp";
                    try
                    {
                        File.WriteAllText(tmp, jsonOut, new UTF8Encoding(bom));
                        if (File.Exists(ConfigPath)) File.Replace(tmp, ConfigPath, null, true);
                        else File.Move(tmp, ConfigPath);
                    }
                    finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }

                    var reloaded = AmeJson.Bind<AmeConfigRoot>(root);
                    if (reloaded != null) Current = Complete(reloaded);
                    return true;
                }
                catch (Exception ex)
                {
                    AmeLog.Warn("Config PatchSection failed", ex);
                    return false;
                }
            }
        }

        public static bool UpsertAimeCard(string name, string accessCode, bool makeActive, Action<string> onTap)
        {
            lock (Gate)
            {
                if (string.IsNullOrWhiteSpace(ConfigPath)) return false;
                try
                {
                    JsonObject root = new JsonObject();
                    bool bom = false;
                    if (File.Exists(ConfigPath))
                    {
                        byte[] raw = File.ReadAllBytes(ConfigPath);
                        bom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
                        int skip = bom ? 3 : 0;
                        root = AmeJson.Parse(Encoding.UTF8.GetString(raw, skip, raw.Length - skip)) as JsonObject
                               ?? new JsonObject();
                    }
                    JsonObject aimeObj = root.GetOrAddObject("aime", ignoreCase: true);
                    var list = new List<AmeCardConfig>(Current.Aime?.Cards ?? Array.Empty<AmeCardConfig>());
                    int existing = list.FindIndex(c => c != null &&
                        (string.Equals(c.AccessCode, accessCode, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)));
                    if (existing >= 0) list[existing] = new AmeCardConfig { Name = name, AccessCode = accessCode };
                    else list.Add(new AmeCardConfig { Name = name, AccessCode = accessCode });

                    var arr = new List<object>();
                    foreach (var c in list)
                    {
                        if (c == null || string.IsNullOrWhiteSpace(c.AccessCode)) continue;
                        var item = new JsonObject();
                        item.Set("name", c.Name ?? "");
                        item.Set("accessCode", c.AccessCode);
                        arr.Add(item);
                    }
                    aimeObj.Set("cards", arr, ignoreCase: true);
                    if (makeActive) aimeObj.Set("activeCard", name, ignoreCase: true);

                    string tmp = $"{ConfigPath}.{System.Diagnostics.Process.GetCurrentProcess().Id}.{Guid.NewGuid():N}.tmp";
                    try
                    {
                        File.WriteAllText(tmp, AmeJson.Write(root), new UTF8Encoding(bom));
                        if (File.Exists(ConfigPath)) File.Replace(tmp, ConfigPath, null, true);
                        else File.Move(tmp, ConfigPath);
                    }
                    finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }

                    Current.Aime.Cards = list.ToArray();
                    if (makeActive)
                    {
                        Current.Aime.ActiveCard = name;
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

        public static bool Save()
        {
            lock (Gate) return SaveLocked();
        }

        private static bool SaveLocked()
        {
            if (string.IsNullOrWhiteSpace(ConfigPath)) return false;
            try
            {
                JsonObject root = new JsonObject();
                bool bom = false;
                if (File.Exists(ConfigPath))
                {
                    byte[] raw = File.ReadAllBytes(ConfigPath);
                    bom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
                    int skip = bom ? 3 : 0;
                    root = AmeJson.Parse(Encoding.UTF8.GetString(raw, skip, raw.Length - skip)) as JsonObject
                           ?? throw new FormatException("ame.json is not a JSON object");
                }

                if (Current.Mods.Count > 0)
                {
                    JsonObject mods = root.GetOrAddObject("mods");
                    foreach (var mod in Current.Mods)
                    {
                        if (mod.Value == null) continue;
                        JsonObject section = mods.GetOrAddObject(mod.Key, ignoreCase: true);
                        foreach (var kv in mod.Value) section.Set(kv.Key, kv.Value ?? "", ignoreCase: true);
                    }
                }

                string tmp = $"{ConfigPath}.{System.Diagnostics.Process.GetCurrentProcess().Id}.{Guid.NewGuid():N}.tmp";
                try
                {
                    File.WriteAllText(tmp, AmeJson.Write(root), new UTF8Encoding(bom));
                    if (File.Exists(ConfigPath)) File.Replace(tmp, ConfigPath, null, true);
                    else File.Move(tmp, ConfigPath);
                }
                finally
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
                return true;
            }
            catch (Exception ex)
            {
                AmeLog.Warn("Config save failed", ex);
                return false;
            }
        }
    }
}
