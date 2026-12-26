using System;
using System.Reflection;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Type = System.Type;
using Player = Manager.SoundManager.PlayerID;
using Acb = Manager.SoundManager.AcbID;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// Every voice of the sound driver already belongs to the left or the right cabinet, except the music, of which
    /// there is one. Side B's music takes a voice the game creates and never uses. Within a side's flow a request
    /// for both cabinets means its own, and one for the other cabinet is dropped.
    /// </summary>
    internal static class SideSound
    {
        private const int Music = (int)Player.Music, MusicB = (int)Player.SystemEnd;
        private const int MusicSheet = (int)Acb.Music, MusicSheetB = (int)Acb.Max;
        private const int SpeakerLeft = 4, SpeakerRight = 5, HeadphoneLeft = 2, HeadphoneRight = 3;     // AISAC ids
        private static readonly float[] Master = { 1f, 1f };

        /// <summary>Every voice that ever carries a song.</summary>
        internal static int[] MusicVoices => AmeRuntimeConfig.Current.Display.DualSide ? new[] { Music, MusicB } : new[] { Music };
        /// <summary>The voice the running side's music plays on.</summary>
        internal static int MusicVoice => DualSide.Current == 1 ? MusicB : Music;

        internal static void Install(Harmony h)
        {
            void Pre(Type type, string name, string hook, Type[] args = null) =>
                h.Patch(AccessTools.Method(type, name, args) ?? throw new MissingMethodException(type.Name, name),
                    prefix: new HarmonyMethod(typeof(SideSound), hook));

            Pre(typeof(SoundManager), nameof(SoundManager.Play), nameof(OwnCue));
            Pre(typeof(SoundManager), nameof(SoundManager.Stop), nameof(OwnVoice));
            Pre(typeof(SoundManager), nameof(SoundManager.Pause), nameof(OwnVoice));
            Pre(typeof(SoundManager), nameof(SoundManager.IsPlaying), nameof(AskVoice), new[] { typeof(Player) });
            Pre(typeof(SoundManager), nameof(SoundManager.StopAll), nameof(StopOwn));
            Pre(typeof(SoundManager), nameof(SoundManager.PlayBGM), nameof(OwnTarget));
            Pre(typeof(SoundManager), nameof(SoundManager.StopBGM), nameof(OwnTarget));
            Pre(typeof(SoundManager), nameof(SoundManager.SetVoiceCue), nameof(OwnTarget));
            Pre(typeof(SoundManager), nameof(SoundManager.SetPartnerVoiceCue), nameof(OwnTarget));

            var ctrl = typeof(SoundCtrl);
            foreach (string name in new[] { "Stop", "Pause", "Seek", "SetVolume", "SetAisac", "ClearAisac", "ClearAisacAll" }) Pre(ctrl, name, nameof(OwnPlayer));
            foreach (string name in new[] { "GetPlayTiming", "IsPlaying", "IsPlayEnd" }) Pre(ctrl, name, nameof(AskPlayer));
            foreach (string name in new[] { "LoadCueSheet", "UnloadCueSheet" }) Pre(ctrl, name, nameof(OwnSheet));
            Pre(ctrl, "SetHeadPhoneVolume", nameof(OwnHeadphone));
            Pre(ctrl, "Play", nameof(OwnMaster));
            foreach (string name in new[] { "SetMasterVolume", "ResetMasterVolume" })
                h.Patch(AccessTools.Method(ctrl, name), postfix: new HarmonyMethod(typeof(SideSound), nameof(KeepMaster)));
        }

        /// <summary>Two flows, each with its own music on its own speaker; or one, whose music plays on both.</summary>
        internal static void Split(bool split)
        {
            SeatMusic(split);
            ShareStereo(split);
        }

        private static void SeatMusic(bool split)
        {
            var ctrl = Singleton<SoundCtrl>.Instance;
            var players = (System.Collections.IDictionary)AccessTools.Field(typeof(SoundCtrl), "_players").GetValue(ctrl);
            void Seat(int voice, object target, int speakerOff, int headphoneOff)
            {
                object player = players[voice] ?? throw new InvalidOperationException("no sound voice " + voice);
                AccessTools.Method(player.GetType(), "SetTarget").Invoke(player, new[] { target });
                ctrl.SetAisac(voice, speakerOff, 0f);
                ctrl.SetAisac(voice, headphoneOff, 0f);
            }
            var side = AccessTools.Field(players[Music].GetType(), "TargetID").FieldType;
            if (!split)
            {
                var headphone = (float[])AccessTools.Field(typeof(SoundCtrl), "_headPhoneVolume").GetValue(ctrl);
                AccessTools.Method(players[Music].GetType(), "SetTarget").Invoke(players[Music], new[] { Enum.Parse(side, "All") });
                ctrl.SetAisac(Music, SpeakerRight, Master[0]);
                ctrl.SetAisac(Music, HeadphoneRight, headphone[1]);
                return;
            }
            Seat(Music, Enum.Parse(side, "Left"), SpeakerRight, HeadphoneRight);
            Seat(MusicB, Enum.Parse(side, "Right"), SpeakerLeft, HeadphoneLeft);
            Master[0] = Master[1] = (float)AccessTools.Field(typeof(SoundCtrl), "_masterVolume").GetValue(ctrl);
        }

        /// <summary>
        /// The cabinet mixes eight channels: 1P's speakers and headphones on 0-3, 2P's headphones and speakers on 4-7.
        /// An eight-channel device gives both players their own stereo. On a stereo device each player gets one ear,
        /// 1P the left; the headphone copies stay out of it. One cabinet for two plays the mean of both speakers.
        /// </summary>
        private static void ShareStereo(bool split)
        {
            string plan = Environment.GetEnvironmentVariable("AME_SESSION_SOUND");
            if (string.IsNullOrEmpty(plan) || plan == "native8" || plan == "off") return;
            const int Channels = 8;
            foreach (var (bus, first, ear) in new[] { ("Speaker_L", 0, 0), ("Speaker_R", 6, 1), ("Headphone_L", 2, -1), ("Headphone_R", 4, -1) })
            {
                var matrix = new float[Channels * Channels];        // [from, to]
                for (int from = 0; from < Channels; from++)
                    if (ear >= 0 && (from == first || from == first + 1)) matrix[from * Channels + (split ? ear : from - first)] = 0.5f;
                CriAtomExAsr.SetBusMatrix(bus, Channels, Channels, matrix);
            }
            AmeLog.Info(split ? "[Dual] stereo device: 1P on the left channel, 2P on the right" : "[Dual] stereo device: both players in both channels");
        }

        // -1: a voice of the machine itself (coin and system sounds).
        private static int Owner(int voice)
        {
            if (voice == Music || voice == (int)Player.SystemAdvVoice0) return 0;
            if (voice == MusicB || voice == (int)Player.SystemAdvVoice1) return 1;
            if (voice < (int)Player.Sound_Sepalate_Start) return -1;
            return voice < (int)Player.Sound_Sepalate_Right ? 0 : 1;
        }

        private static bool Mine(int voice)
        {
            int owner = Owner(voice);
            return DualSide.Current < 0 || owner < 0 || owner == DualSide.Current;
        }

        private static bool OwnCue(ref Acb acbID, ref Player playerID, ref int target)
        {
            int side = DualSide.Current;
            if (side < 0 || playerID == Player.SystemStart) return true;
            if (playerID == Player.Music)
            {
                playerID = (Player)MusicVoice;
                if (side == 1 && acbID == Acb.Music) acbID = (Acb)MusicSheetB;
                target = side;
                return true;
            }
            if (target == 2) target = side;
            return target == side && Mine((int)playerID);
        }

        private static bool OwnVoice(ref Player playerID) { AskVoice(ref playerID); return Mine((int)playerID); }
        private static void AskVoice(ref Player playerID) { if (playerID == Player.Music) playerID = (Player)MusicVoice; }
        private static bool OwnPlayer(ref int playerID) { AskPlayer(ref playerID); return Mine(playerID); }
        private static void AskPlayer(ref int playerID) { if (playerID == Music) playerID = MusicVoice; }
        private static void OwnSheet(ref int id) { if (DualSide.Current == 1 && id == MusicSheet) id = MusicSheetB; }

        private static bool OwnTarget(ref int target)
        {
            if (DualSide.Current < 0) return true;
            if (target == 2) target = DualSide.Current;
            return target == DualSide.Current;
        }

        private static bool OwnHeadphone(int targerID) => DualSide.Current < 0 || targerID == DualSide.Current;

        private static bool StopOwn()
        {
            if (DualSide.Current < 0) return true;
            for (int voice = 0; voice < SoundManager.PlayingCueInfoList.Length; voice++)
                if (Owner(voice) == DualSide.Current) SoundManager.Stop((Player)voice);
            return false;
        }

        private static void KeepMaster(float ____masterVolume)
        {
            if (DualSide.Current != 1) Master[0] = ____masterVolume;
            if (DualSide.Current != 0) Master[1] = ____masterVolume;
        }

        // Cues start once a frame for both sides together, so the volume goes by the voice.
        private static void OwnMaster(SoundCtrl.PlaySetting setting, ref float ____masterVolume)
        {
            int owner = Owner(setting.PlayerID);
            if (DualSide.Seeded && owner >= 0) ____masterVolume = Master[owner];
        }
    }
}
