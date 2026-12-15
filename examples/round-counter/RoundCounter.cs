using System;
using System.IO;
using Ame.Api;

namespace Ame.Examples
{
    // Counts only completed tracks in the current session. No disk writes,
    // frame polling, user identifiers or dependencies on game assemblies.
    public sealed class RoundCounter : IPlugin
    {
        private IPluginContext host;
        private int tracks;
        private bool playing;

        public void OnLoad(IPluginContext context)
        {
            host = context;
            host.Log(File.ReadAllText(host.ResourcePath("welcome.txt")).Trim());
        }

        public void OnEnable()
        {
            tracks = 0;
            playing = host.Phase == Phase.Game;
            host.OnPhaseChanged(Changed);
        }

        private void Changed(Phase previous, Phase current)
        {
            if (current == Phase.Game) playing = true;
            if (current == Phase.Result && playing)
            {
                playing = false;
                host.Log(host.Get("label", "本次已完成") + " " + (++tracks) + " 首");
            }
            if (current == Phase.MusicSelect || current == Phase.Entry || current == Phase.Logout)
                playing = false;
        }

        public void OnDisable()
        {
            // The host also releases the phase subscription when startup fails.
            host.Log("本次共完成 " + tracks + " 首");
        }
    }
}
