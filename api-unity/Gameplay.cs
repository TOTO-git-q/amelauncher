using System;
using System.Collections.Generic;

namespace Ame.Api.Unity
{
    public enum NoteKind
    {
        Tap, ExTap, HoldHead, Break, BreakHoldHead, Slide, Touch, TouchHoldHead
    }

    public enum JudgeGrade
    {
        TooFast, FastGood, FastGreat3rd, FastGreat2nd, FastGreat, FastPerfect2nd, FastPerfect,
        Critical,
        LatePerfect, LatePerfect2nd, LateGreat, LateGreat2nd, LateGreat3rd, LateGood, TooLate,
        None
    }

    public readonly struct NoteJudgement
    {
        public readonly int Player;
        public readonly NoteKind Kind;
        public readonly JudgeGrade Grade;
        public readonly float ErrorMs;
        public readonly float WindowLowMs;
        public readonly float WindowHighMs;
        public readonly double ChartMs;
        public readonly int FrameIndex;
        public readonly int NoteIndex;
        public readonly int ButtonIndex;
        public readonly string Position;
        public readonly int EachGroup;
        public readonly bool IsBreak;
        public readonly bool IsEx;
        public readonly float AdjustMs;
        public readonly float JudgeFrames;

        public NoteJudgement(int player, NoteKind kind, JudgeGrade grade, float errorMs,
            float windowLowMs, float windowHighMs, double chartMs, int frameIndex,
            int noteIndex, int buttonIndex, string position, int eachGroup,
            bool isBreak, bool isEx, float adjustMs, float judgeFrames)
        {
            Player = player;
            Kind = kind;
            Grade = grade;
            ErrorMs = errorMs;
            WindowLowMs = windowLowMs;
            WindowHighMs = windowHighMs;
            ChartMs = chartMs;
            FrameIndex = frameIndex;
            NoteIndex = noteIndex;
            ButtonIndex = buttonIndex;
            Position = position;
            EachGroup = eachGroup;
            IsBreak = isBreak;
            IsEx = isEx;
            AdjustMs = adjustMs;
            JudgeFrames = judgeFrames;
        }
    }

    public readonly struct NoteCompletion
    {
        public readonly int Player;
        public readonly NoteKind Kind;
        public readonly JudgeGrade Grade;
        public readonly double ChartMs;
        public readonly double NoteChartMs;
        public readonly int FrameIndex;
        public readonly int NoteIndex;
        public readonly string Position;
        public readonly int EachGroup;
        public readonly bool HeadJudged;
        public readonly bool Timeout;
        public readonly double CompletionErrorMs;

        public NoteCompletion(int player, NoteKind kind, JudgeGrade grade, double chartMs,
            double noteChartMs, int frameIndex, int noteIndex, string position, int eachGroup,
            bool headJudged, bool timeout, double completionErrorMs)
        {
            Player = player;
            Kind = kind;
            Grade = grade;
            ChartMs = chartMs;
            NoteChartMs = noteChartMs;
            FrameIndex = frameIndex;
            NoteIndex = noteIndex;
            Position = position;
            EachGroup = eachGroup;
            HeadJudged = headJudged;
            Timeout = timeout;
            CompletionErrorMs = completionErrorMs;
        }
    }

    public readonly struct TrackSummary
    {
        public readonly int Player;
        public readonly int MusicId;
        public readonly int Difficulty;
        public readonly string Title;
        public readonly int LevelDecimal;
        public readonly uint Achievement;
        public readonly uint DeluxeScore;
        public readonly uint MaxDeluxeScore;
        public readonly uint MaxCombo;
        public readonly bool IsAutoPlay;
        public readonly bool IsOffline;
        public readonly uint FastCount;
        public readonly uint LateCount;
        public readonly uint CriticalCount;
        public readonly uint PerfectCount;
        public readonly uint GreatCount;
        public readonly uint GoodCount;
        public readonly uint MissCount;

        public TrackSummary(int player, int musicId, int difficulty, string title, int levelDecimal,
            uint achievement, uint deluxeScore, uint maxDeluxeScore, uint maxCombo,
            bool isAutoPlay, bool isOffline, uint fastCount, uint lateCount,
            uint criticalCount, uint perfectCount, uint greatCount, uint goodCount, uint missCount)
        {
            Player = player;
            MusicId = musicId;
            Difficulty = difficulty;
            Title = title;
            LevelDecimal = levelDecimal;
            Achievement = achievement;
            DeluxeScore = deluxeScore;
            MaxDeluxeScore = maxDeluxeScore;
            MaxCombo = maxCombo;
            IsAutoPlay = isAutoPlay;
            IsOffline = isOffline;
            FastCount = fastCount;
            LateCount = lateCount;
            CriticalCount = criticalCount;
            PerfectCount = perfectCount;
            GreatCount = greatCount;
            GoodCount = goodCount;
            MissCount = missCount;
        }
    }

    public interface INoteJudgements
    {
        IDisposable OnNoteJudged(Action<NoteJudgement> callback);
        IDisposable OnNoteCompleted(Action<NoteCompletion> callback);
        IDisposable OnTrackCompleted(Action<TrackSummary> callback);
    }

    public readonly struct AmeCardItem
    {
        public readonly string Name;
        public readonly string AccessCode;
        public readonly bool IsActive;

        public AmeCardItem(string name, string accessCode, bool isActive)
        {
            Name = name ?? "";
            AccessCode = accessCode ?? "";
            IsActive = isActive;
        }
    }

    public readonly struct KernelTelemetry
    {
        public readonly bool IsActive;
        public readonly bool IsVideoPaced;
        public readonly bool IsSingularity;
        public readonly bool IsTearing;
        public readonly bool IsAudioArmed;
        public readonly bool IsAudioExclusive;
        public readonly bool IsRtBoost;
        public readonly uint AudioBufferFrames;
        public readonly uint AudioSampleRate;
        public readonly float AudioLatencyMs;
        public readonly uint PresentCount;
        public readonly string ActiveBuses;
        public readonly int ActiveModsCount;
        public readonly string ActiveCardName;
        public readonly string RootDirectory;
        public readonly string SavesDirectory;
        public readonly string ConfigPath;

        public KernelTelemetry(bool isActive, bool isVideoPaced, bool isSingularity, bool isTearing,
            bool isAudioArmed, bool isAudioExclusive, bool isRtBoost,
            uint audioBufferFrames, uint audioSampleRate, float audioLatencyMs, uint presentCount,
            string activeBuses, int activeModsCount, string activeCardName,
            string rootDirectory, string savesDirectory, string configPath)
        {
            IsActive = isActive;
            IsVideoPaced = isVideoPaced;
            IsSingularity = isSingularity;
            IsTearing = isTearing;
            IsAudioArmed = isAudioArmed;
            IsAudioExclusive = isAudioExclusive;
            IsRtBoost = isRtBoost;
            AudioBufferFrames = audioBufferFrames;
            AudioSampleRate = audioSampleRate;
            AudioLatencyMs = audioLatencyMs;
            PresentCount = presentCount;
            ActiveBuses = activeBuses ?? "";
            ActiveModsCount = activeModsCount;
            ActiveCardName = activeCardName ?? "";
            RootDirectory = rootDirectory ?? "";
            SavesDirectory = savesDirectory ?? "";
            ConfigPath = configPath ?? "";
        }
    }

    public interface IKernelStatus
    {
        KernelTelemetry SampleTelemetry();
        IReadOnlyList<AmeCardItem> GetAimeCards(out string activeCard);
        bool SelectAimeCard(string nameOrCode, bool tapNow = false);
        bool AddAimeCard(string name, string accessCode, bool makeActive = true);
        string ReadConfigJson();
        bool PatchConfigSection(string section, IReadOnlyDictionary<string, string> updates);
        IDisposable SuppressFallbackStatusStrip();
    }

    public readonly struct ActionBindingInfo
    {
        public readonly string Id;
        public readonly string Label;
        public readonly string OwnerPluginId;

        public ActionBindingInfo(string id, string label, string ownerPluginId)
        {
            Id = id ?? "";
            Label = label ?? "";
            OwnerPluginId = ownerPluginId ?? "";
        }
    }

    public interface IOverlayHost
    {
        uint RawButtonMask { get; }
        ulong RawTouchMask { get; }
        bool IsModalCaptured { get; }
        IDisposable AcquireModalFocus(int player = 0, int priority = 100, Action onPreempted = null);
        IDisposable RegisterAction(string actionId, string label, Action<int> handler);
        bool InvokeAction(string actionId, int player = 0);
        IReadOnlyList<ActionBindingInfo> GetRegisteredActions();
    }
}
