using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using Ame.Packages;

namespace AmeLauncher
{
    // DataContractJsonSerializer never runs constructors: without this a key missing from ame.json reads as false
    // or 0 instead of its default, and the launcher would then show and save that.
    internal static class ConfigDefaults
    {
        internal static void Fill<T>(T target) where T : new()
        {
            var fresh = new T();
            foreach (var property in typeof(T).GetProperties())
                if (property.CanRead && property.CanWrite) property.SetValue(target, property.GetValue(fresh));
        }
    }

    [DataContract]
    public sealed class AmeConfig : IExtensibleDataObject
    {
        public ExtensionDataObject ExtensionData { get; set; }
        [OnDeserializing] private void Begin(StreamingContext _) => ConfigDefaults.Fill(this);
        [DataMember(Name = "schemaVersion")] public int SchemaVersion { get; set; } = 1;
        [DataMember(Name = "cartridgePath")] public string CartridgePath { get; set; } = "";
        [DataMember(Name = "network")]       public AmeNetwork Network { get; set; } = new AmeNetwork();
        [DataMember(Name = "aime")]          public AmeAime Aime { get; set; } = new AmeAime();
        [DataMember(Name = "display")]       public AmeDisplay Display { get; set; } = new AmeDisplay();
        [DataMember(Name = "audio")]         public AmeAudio Audio { get; set; } = new AmeAudio();
        [DataMember(Name = "timing")]        public AmeTiming Timing { get; set; } = new AmeTiming();
        [DataMember(Name = "gameplay")]      public AmeGameplay Gameplay { get; set; } = new AmeGameplay();
        [DataMember(Name = "visuals")]       public AmeVisuals Visuals { get; set; } = new AmeVisuals();
        [DataMember(Name = "pulse")]         public AmePulseConfig Pulse { get; set; } = new AmePulseConfig();
        [DataMember(Name = "mods")]          public Dictionary<string, Dictionary<string, string>> Mods { get; set; }
            = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
    }

    [DataContract]
    public sealed class AmeChannelProfile : IExtensibleDataObject
    {
        public ExtensionDataObject ExtensionData { get; set; }
        [OnDeserializing] private void Begin(StreamingContext _) => ConfigDefaults.Fill(this);
        [DataMember(Name = "id")]      public string Id { get; set; } = "";
        [DataMember(Name = "name")]    public string Name { get; set; } = "";
        [DataMember(Name = "mode")]    public string Mode { get; set; } = "online";
        [DataMember(Name = "server")]  public string Server { get; set; } = "";
        [DataMember(Name = "aimeDb", EmitDefaultValue = false)]  public string AimeDb { get; set; }
        [DataMember(Name = "keychip", EmitDefaultValue = false)] public string Keychip { get; set; }
    }

    [DataContract]
    public sealed class AmeNetwork : IExtensibleDataObject
    {
        public ExtensionDataObject ExtensionData { get; set; }
        [OnDeserializing] private void Begin(StreamingContext _) => ConfigDefaults.Fill(this);
        [DataMember(Name = "mode", EmitDefaultValue = false)] public string Mode { get; set; } = "online";
        [DataMember(Name = "server")]     public string Server { get; set; } = "play.mumur.net";
        [DataMember(Name = "aimeDb")]     public string AimeDb { get; set; } = "aime.mumur.net";
        [DataMember(Name = "keychip")]    public string Keychip { get; set; } = "";
        [DataMember(Name = "subnet")]     public string Subnet { get; set; } = "192.168.172.0";
        [DataMember(Name = "platformId")] public string PlatformId { get; set; } = "ACA2-99A00000206";
        [DataMember(Name = "region")]     public int Region { get; set; } = 1;
        [DataMember(Name = "useHttps")]   public bool UseHttps { get; set; }
        [DataMember(Name = "loginLanes")] public int LoginLanes { get; set; } = 4;
        [DataMember(Name = "primaryOnline", EmitDefaultValue = false)] public AmeChannelProfile PrimaryOnline { get; set; }
        [DataMember(Name = "activeProfile", EmitDefaultValue = false)] public string ActiveProfile { get; set; }
        [DataMember(Name = "profiles", EmitDefaultValue = false)]      public List<AmeChannelProfile> Profiles { get; set; }
    }

    [DataContract]
    public sealed class AmeCard : IExtensibleDataObject
    {
        public ExtensionDataObject ExtensionData { get; set; }
        [OnDeserializing] private void Begin(StreamingContext _) => ConfigDefaults.Fill(this);
        [DataMember(Name = "name")]       public string Name { get; set; } = "";
        [DataMember(Name = "accessCode")] public string AccessCode { get; set; } = "";
    }

    [DataContract]
    public sealed class AmeAime : IExtensibleDataObject
    {
        public ExtensionDataObject ExtensionData { get; set; }
        [OnDeserializing] private void Begin(StreamingContext _) => ConfigDefaults.Fill(this);
        [DataMember(Name = "activeCard")] public string ActiveCard { get; set; } = "Main";
        [DataMember(Name = "secondCard", EmitDefaultValue = false)] public string SecondCard { get; set; } = "";
        [DataMember(Name = "cards")]      public List<AmeCard> Cards { get; set; } = new List<AmeCard>();
        [DataMember(Name = "readerDll")]  public string ReaderDll { get; set; } = "hinata.dll";
    }

    [DataContract]
    public sealed class AmeDisplay : IExtensibleDataObject
    {
        public ExtensionDataObject ExtensionData { get; set; }
        [OnDeserializing] private void Begin(StreamingContext _) => ConfigDefaults.Fill(this);
        [DataMember(Name = "monitorIndex")]   public int MonitorIndex { get; set; } = 1;
        [DataMember(Name = "width")]          public int Width { get; set; } = 1080;
        [DataMember(Name = "height")]         public int Height { get; set; } = 1920;
        [DataMember(Name = "singlePlayer")]   public bool SinglePlayer { get; set; } = true;
        [DataMember(Name = "dualSide", EmitDefaultValue = false)] public bool DualSide { get; set; }
        [DataMember(Name = "secondMonitorIndex", EmitDefaultValue = false)] public int SecondMonitorIndex { get; set; }
        [DataMember(Name = "secondDisplay", EmitDefaultValue = false)] public string SecondDisplay { get; set; } = "";
        [DataMember(Name = "singularity")]    public bool Singularity { get; set; } = true;
        [DataMember(Name = "singularityQueueAhead", EmitDefaultValue = false)] public bool? SingularityQueueAhead { get; set; }
        [DataMember(Name = "singularityTearing", EmitDefaultValue = false)] public bool? SingularityTearing { get; set; }
        [DataMember(Name = "pacer", EmitDefaultValue = false)] public string Pacer { get; set; }
        [DataMember(Name = "exoskeletonV6")]  public bool ExoskeletonV6 { get; set; } = true;
        [DataMember(Name = "targetDisplay", EmitDefaultValue = false)]  public string TargetDisplay { get; set; } = "";
        [DataMember(Name = "selfHealOrient", EmitDefaultValue = false)] public int SelfHealOrient { get; set; }
        [DataMember(Name = "selfHealW", EmitDefaultValue = false)]      public int SelfHealW { get; set; }
        [DataMember(Name = "selfHealH", EmitDefaultValue = false)]      public int SelfHealH { get; set; }
        [DataMember(Name = "selfHealHz", EmitDefaultValue = false)]     public int SelfHealHz { get; set; }
        [DataMember(Name = "rotateFlip180", EmitDefaultValue = false)]  public bool RotateFlip180 { get; set; }
        [DataMember(Name = "rtBoost", EmitDefaultValue = false)] public bool? RtBoost { get; set; }
    }

    [DataContract]
    public sealed class AmeAudio : IExtensibleDataObject
    {
        public ExtensionDataObject ExtensionData { get; set; }
        [OnDeserializing] private void Begin(StreamingContext _) => ConfigDefaults.Fill(this);
        [DataMember(Name = "mode", EmitDefaultValue = false)] public string Mode { get; set; }
        [DataMember(Name = "exclusiveWasapi")] public bool ExclusiveWasapi { get; set; } = true;
        [DataMember(Name = "bufferMs")]        public int BufferMs { get; set; } = 4;
        [DataMember(Name = "criServerHz")]     public int CriServerHz { get; set; } = 480;
        /// <summary>Whether the game asks for the device alone. A mode set by hand wins over the switch.</summary>
        internal bool Exclusive => string.IsNullOrWhiteSpace(Mode) ? ExclusiveWasapi : string.Equals(Mode,"exclusive",StringComparison.OrdinalIgnoreCase);
        internal string SessionFormat(TopologySnapshotDto topology) =>
            string.Equals(Mode,"off",StringComparison.OrdinalIgnoreCase) ? "off" : topology?.Output?.OutputFormat(Exclusive) ?? "shared";
    }

    [DataContract]
    public sealed class AmeTiming : IExtensibleDataObject
    {
        public ExtensionDataObject ExtensionData { get; set; }
        [OnDeserializing] private void Begin(StreamingContext _) => ConfigDefaults.Fill(this);
        [DataMember(Name = "adjustOffsetFrames")] public float AdjustOffsetFrames { get; set; } = 0f;
        [DataMember(Name = "judgeOffsetFrames")]  public float JudgeOffsetFrames { get; set; } = 0f;
        [DataMember(Name = "touchOffsetMs")]      public float TouchOffsetMs { get; set; } = 0f;
        [DataMember(Name = "musicLock")]          public bool MusicLock { get; set; } = true;
        [DataMember(Name = "answerOnTime")]       public bool AnswerOnTime { get; set; } = true;
    }

    [DataContract]
    public sealed class AmeGameplay : IExtensibleDataObject
    {
        public ExtensionDataObject ExtensionData { get; set; }
        [OnDeserializing] private void Begin(StreamingContext _) => ConfigDefaults.Fill(this);
        [DataMember(Name = "infiniteTime")]        public bool InfiniteTime { get; set; } = true;
        [DataMember(Name = "infiniteFreedomTime")] public bool InfiniteFreedomTime { get; set; } = true;
        [DataMember(Name = "freedomTimeSeconds")]  public int FreedomTimeSeconds { get; set; } = 600;
        [DataMember(Name = "unlockAll")]           public bool UnlockAll { get; set; } = true;
        [DataMember(Name = "inifTicket")]          public bool InifTicket { get; set; } = true;
        [DataMember(Name = "utageRatingUnlock")]   public bool UtageRatingUnlock { get; set; } = true;
        [DataMember(Name = "quickRetry")]          public bool QuickRetry { get; set; } = true;
        [DataMember(Name = "quickRetryWaitMs")]    public double QuickRetryWaitMs { get; set; } = 300;
        [DataMember(Name = "fastTrackSkip")]       public bool FastTrackSkip { get; set; } = true;
        [DataMember(Name = "warningSkip")]         public bool WarningSkip { get; set; } = true;
        [DataMember(Name = "categoryInput", EmitDefaultValue = false)] public string CategoryInput { get; set; }
        [DataMember(Name = "photoMode", EmitDefaultValue = false)] public string PhotoMode { get; set; }
        [DataMember(Name = "scoreAutoSave")]       public bool ScoreAutoSave { get; set; } = true;
        [DataMember(Name = "scoreCarryOver")]      public bool ScoreCarryOver { get; set; } = true;
        [DataMember(Name = "offlineScores")]       public bool OfflineScores { get; set; } = true;
        [DataMember(Name = "levelDecimal")]        public bool LevelDecimal { get; set; } = true;
        [DataMember(Name = "answerSoundOffsetMs")] public float AnswerSoundOffsetMs { get; set; } = 0f;
        [DataMember(Name = "lockCredits")]         public int LockCredits { get; set; } = 22;
        [DataMember(Name = "freeplay")]            public bool Freeplay { get; set; } = false;
    }

    [DataContract]
    public sealed class AmeVisuals : IExtensibleDataObject
    {
        public ExtensionDataObject ExtensionData { get; set; }
        [OnDeserializing] private void Begin(StreamingContext _) => ConfigDefaults.Fill(this);
        [DataMember(Name = "centerReticle")]    public bool CenterReticle { get; set; } = true;
        [DataMember(Name = "timingBar")]        public bool TimingBar { get; set; } = true;
        [DataMember(Name = "statusStrip")]      public bool StatusStrip { get; set; } = true;
        [DataMember(Name = "disableMask")]      public bool DisableMask { get; set; } = false;
    }

    [DataContract]
    public sealed class AmePulseRuleDto : IExtensibleDataObject
    {
        public ExtensionDataObject ExtensionData { get; set; }
        [OnDeserializing] private void Begin(StreamingContext _) => ConfigDefaults.Fill(this);
        [DataMember(Name = "label")]      public string Label { get; set; } = "";
        [DataMember(Name = "vid")]        public int Vid { get; set; }
        [DataMember(Name = "pid")]        public int Pid { get; set; }
        [DataMember(Name = "byteOffset")] public int ByteOffset { get; set; }
        [DataMember(Name = "bitMask")]    public int BitMask { get; set; }
        [DataMember(Name = "invert")]     public bool Invert { get; set; }
        [DataMember(Name = "targetKind")] public string TargetKind { get; set; } = "btn";
        [DataMember(Name = "targetBit")]  public int TargetBit { get; set; }
    }

    [DataContract]
    public sealed class AmePulseConfig : IExtensibleDataObject
    {
        public ExtensionDataObject ExtensionData { get; set; }
        [OnDeserializing] private void Begin(StreamingContext _) => ConfigDefaults.Fill(this);
        [DataMember(Name = "ledSync")]         public bool LedSync { get; set; } = true;
        [DataMember(Name = "fn1Action", EmitDefaultValue = false)] public string Fn1Action { get; set; } = "none";
        [DataMember(Name = "fn2Action", EmitDefaultValue = false)] public string Fn2Action { get; set; } = "none";
        [DataMember(Name = "fn3Action", EmitDefaultValue = false)] public string Fn3Action { get; set; } = "none";
        [DataMember(Name = "driverToolPath", EmitDefaultValue = false)]   public string DriverToolPath { get; set; }
        [DataMember(Name = "keyboardMatrix")]  public bool KeyboardMatrix { get; set; } = true;
        [DataMember(Name = "polarTouch")]      public bool PolarTouch { get; set; } = true;
        [DataMember(Name = "serialTouchPort")] public string SerialTouchPort { get; set; } = "";
        [DataMember(Name = "serialTouchBaud")] public int SerialTouchBaud { get; set; } = 115200;
        [DataMember(Name = "serialLedPort")]   public string SerialLedPort { get; set; } = "";
        [DataMember(Name = "serialLedBaud")]   public int SerialLedBaud { get; set; } = 115200;
        [DataMember(Name = "customRules")]     public List<AmePulseRuleDto> CustomRules { get; set; } = new List<AmePulseRuleDto>();
    }

    public static class LauncherPaths
    {
        public static string DistRoot
        {
            get
            {
                string exeDir = Path.GetDirectoryName(typeof(LauncherPaths).Assembly.Location);
                if (Directory.Exists(Path.Combine(exeDir, "runtime"))) return exeDir;
                // Running from launcher\bin\Release\net472 during dev
                var dir = new DirectoryInfo(exeDir);
                while (dir != null)
                {
                    string dist = Path.Combine(dir.FullName, "dist");
                    if (Directory.Exists(Path.Combine(dist, "runtime"))) return dist;
                    dir = dir.Parent;
                }
                return exeDir;
            }
        }

        public static string RuntimeDir => Path.Combine(DistRoot, "runtime");
        public static string SavesDir => Path.Combine(DistRoot, "saves");
        public static string ModsDir => Path.Combine(DistRoot, "mods");
        public static string AssetsDir => Path.Combine(DistRoot, "assets");
        public static string LogsDir => Path.Combine(DistRoot, "logs");

        public static string ConfigPath
        {
            get
            {
                string local = Path.Combine(DistRoot, "ame.json");
                if (File.Exists(local)) return local;
                var parent = Directory.GetParent(DistRoot);
                if (parent != null)
                {
                    string shared = Path.Combine(parent.FullName, "config", "ame.json");
                    if (File.Exists(shared)) return shared;
                }
                return local;
            }
        }
    }

    public static class ConfigStore
    {
        private static readonly DataContractJsonSerializerSettings Settings = new DataContractJsonSerializerSettings
        {
            UseSimpleDictionaryFormat = true
        };

        /// <summary>The settings in the file, or the defaults when there is no file. Throws when it cannot be read.</summary>
        public static AmeConfig LoadChecked(string path) => FromJson(File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "{}");

        public static string ToJson(object obj)
        {
            using (var ms = new MemoryStream())
            {
                new DataContractJsonSerializer(obj.GetType(), Settings).WriteObject(ms, obj);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static AmeConfig FromJson(string json)
        {
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                var cfg = new DataContractJsonSerializer(typeof(AmeConfig), Settings).ReadObject(ms) as AmeConfig;
                Normalize(cfg);
                return cfg;
            }
        }

        /// <summary>
        /// Applies a change to the settings as the file has them now and writes only the keys it changed. A running
        /// game saves to the same file; its settings, and keys this launcher does not know, stay as they are.
        /// </summary>
        public static AmeConfig Change(string path, Action<AmeConfig> change)
        {
            AmeConfig cfg = null;
            ModPreferences.Update(path, root =>
            {
                bool created = root.Count == 0;
                cfg = FromJson(AmeJson.Write(root));
                var before = created ? new JsonObject() : Tree(cfg);
                change(cfg);
                Normalize(cfg);
                Patch(root, before, Tree(cfg));
            });
            return cfg;
        }

        /// <summary>Writes every setting of <paramref name="cfg"/>; keys this launcher does not know stay.</summary>
        public static void Save(string path, AmeConfig cfg)
        {
            Normalize(cfg);
            ModPreferences.Update(path, root => Patch(root, new JsonObject(), Tree(cfg)));
        }

        private static JsonObject Tree(AmeConfig cfg) => (JsonObject)AmeJson.Parse(ToJson(cfg));

        private static void Patch(JsonObject file, JsonObject before, JsonObject after)
        {
            foreach (var item in after.Items)
            {
                bool had = before.TryGet(item.Key, out object was);
                if (had && AmeJson.WriteLine(was) == AmeJson.WriteLine(item.Value)) continue;
                if (item.Value is JsonObject section) Patch(file.GetOrAddObject(item.Key, true), was as JsonObject ?? new JsonObject(), section);
                else file.Set(item.Key, item.Value, true);
            }
            foreach (var item in before.Items)
                if (!after.TryGet(item.Key, out _)) file.Remove(item.Key, true);
        }

        private static void Normalize(AmeConfig cfg)
        {
            if (cfg.Network == null) cfg.Network = new AmeNetwork();
            if (cfg.Aime == null) cfg.Aime = new AmeAime();
            if (cfg.Aime.Cards == null) cfg.Aime.Cards = new List<AmeCard>();
            if (cfg.Display == null) cfg.Display = new AmeDisplay();
            if (cfg.Audio == null) cfg.Audio = new AmeAudio();
            if (cfg.Timing == null) cfg.Timing = new AmeTiming();
            if (cfg.Gameplay == null) cfg.Gameplay = new AmeGameplay();
            if (cfg.Visuals == null) cfg.Visuals = new AmeVisuals();
            if (cfg.Pulse == null) cfg.Pulse = new AmePulseConfig();
            if (cfg.Pulse.CustomRules == null) cfg.Pulse.CustomRules = new List<AmePulseRuleDto>();
            var mods = new Dictionary<string,Dictionary<string,string>>(StringComparer.OrdinalIgnoreCase);
            if (cfg.Mods != null)
                foreach (var item in cfg.Mods)
                    mods[item.Key] = item.Value == null ? null :
                        new Dictionary<string,string>(item.Value, StringComparer.OrdinalIgnoreCase);
            cfg.Mods = mods;
        }
    }
}
