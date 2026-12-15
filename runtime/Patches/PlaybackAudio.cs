using System;
using HarmonyLib;
using Manager;

namespace AmeRuntime.Patches
{
    // Set the format before CRI creates its render client. The cabinet default is
    // 8ch/24-in-32. Consumer endpoints must receive stereo at the source so CRI
    // keeps the correct channel stride, including when the endpoint is shared.
    internal static class PlaybackAudio
    {
        private static string _plan;

        internal static void Install(Harmony h)
        {
            _plan = Environment.GetEnvironmentVariable("AME_SESSION_SOUND");
            if (string.IsNullOrEmpty(_plan) || _plan == "native8" || _plan == "off") return;
            if (_plan != "pcm16" && _plan != "ext16" && _plan != "ext24" && _plan != "shared") return;
            h.Patch(AccessTools.Method(typeof(WasapiExclusive), nameof(WasapiExclusive.Intialize)),
                prefix: new HarmonyMethod(typeof(PlaybackAudio), nameof(Configure)));
        }

        private static bool Configure()
        {
            try
            {
                bool shared = _plan == "shared";
                bool plain = _plan == "pcm16";
                bool wide = _plan == "ext24" || shared;
                int ms = Math.Max(3, Math.Min(AmeRuntimeConfig.Current.Audio.BufferMs, 20));
                if (shared) ms = Math.Max(12, ms);
                var wave = new CriAtomUserExtension.WaveFormatExtensible();
                wave.Format = new CriAtomUserExtension.WaveFormatEx();
                wave.Format.nSamplesPerSec = 48000;
                wave.Format.nChannels = 2;
                wave.Format.wBitsPerSample = (ushort)(wide ? 32 : 16);
                wave.Format.nBlockAlign = (ushort)(wide ? 8 : 4);
                wave.Format.nAvgBytesPerSec = wave.Format.nSamplesPerSec * wave.Format.nBlockAlign;
                wave.Format.wFormatTag = (ushort)(plain ? 1 : 0xfffe);
                wave.Format.cbSize = (ushort)(plain ? 0 : 22);
                wave.dwChannelMask = 3;
                wave.Samples.wValidBitsPerSample = (ushort)(wide ? 24 : 16);
                wave.SubFormat = new Guid("00000001-0000-0010-8000-00aa00389b71");
                CriAtomUserExtension.SetAudioClientShareMode(shared ?
                    CriAtomUserExtension.AudioClientShareMode.Shared : CriAtomUserExtension.AudioClientShareMode.Exclusive);
                CriAtomUserExtension.SetAudioBufferTime((ulong)ms * 10000UL);
                CriAtomUserExtension.SetAudioClientFormat(ref wave);
                AmeLog.Info($"[Audio] source=stereo format={_plan} targetMs={ms}");
                return false;
            }
            catch (Exception ex)
            {
                AmeLog.Warn("[Audio] failed to select endpoint format, using original settings", ex);
                return true;
            }
        }
    }
}
