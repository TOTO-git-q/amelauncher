using System;
using System.Linq;

namespace AmeLauncher
{
    // Server, Aime and keychip on the root are the effective session settings.
    // Keep the primary endpoint only while a custom online channel is active.
    internal static class ChannelProfiles
    {
        internal static AmeChannelProfile Find(AmeNetwork n, string id) =>
            n.Profiles?.FirstOrDefault(p => p != null && !string.IsNullOrWhiteSpace(id) &&
                string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

        internal static bool Offline(AmeNetwork n) => string.Equals(n.Mode, "offline", StringComparison.OrdinalIgnoreCase);

        internal static void Select(AmeNetwork n, string id)
        {
            bool builtin = id == "online" || id == "offline";
            var custom = builtin ? null : Find(n, id);
            if (!builtin && custom == null) throw new ArgumentException("找不到这个渠道。");
            bool offline = id == "offline" || string.Equals(custom?.Mode, "offline", StringComparison.OrdinalIgnoreCase);
            if (!builtin && !offline && string.IsNullOrWhiteSpace(custom.Server))
                throw new ArgumentException("该渠道缺少服务器地址。");

            var primary = n.PrimaryOnline ?? new AmeChannelProfile
            {
                Id = "online", Mode = "online", Server = n.Server, AimeDb = n.AimeDb, Keychip = n.Keychip
            };
            var active = offline || builtin ? primary : custom;
            n.PrimaryOnline = active == primary ? null : primary;
            n.Server = active.Server;
            n.AimeDb = string.IsNullOrWhiteSpace(active.AimeDb) ? CardServer(active.Server) : active.AimeDb;
            n.Keychip = string.IsNullOrWhiteSpace(active.Keychip) ? primary.Keychip : active.Keychip;
            n.ActiveProfile = custom?.Id ?? id;
            n.Mode = offline ? "offline" : "online";
        }

        /// <summary>
        /// Where a server's cards are looked up when nobody named another place: at the server itself. A different
        /// channel's card server answers with that channel's player number, and here it is somebody else's.
        /// </summary>
        internal static string CardServer(string server)
        {
            string host = Host(server);
            return string.Equals(host, "play.mumur.net", StringComparison.OrdinalIgnoreCase) ? "aime.mumur.net" : host;
        }

        private static string Host(string server)
        {
            string host = (server ?? "").Trim();
            int scheme = host.IndexOf("://", StringComparison.Ordinal);
            if (scheme >= 0) host = host.Substring(scheme + 3);
            return host.Split('/')[0].Split(':')[0];
        }

        /// <summary>Changes the settings of the channel in use; offline that is the main one. Blank fields stay as they are.</summary>
        internal static void UpdateAccount(AmeNetwork n, string server, string aimeDb, string key)
        {
            var custom = Find(n, n.ActiveProfile);
            if (Offline(n)) custom = null;
            if (!string.IsNullOrWhiteSpace(server) && !string.Equals(server, n.Server, StringComparison.OrdinalIgnoreCase))
            {
                n.Server = server;
                if (custom != null) custom.Server = server;
                // The old card server belongs to the old server.
                if (string.IsNullOrWhiteSpace(aimeDb) || string.Equals(aimeDb, n.AimeDb, StringComparison.OrdinalIgnoreCase)) aimeDb = CardServer(server);
            }
            if (!string.IsNullOrWhiteSpace(aimeDb))
            {
                n.AimeDb = aimeDb;
                if (custom != null) custom.AimeDb = aimeDb;
            }
            if (!string.IsNullOrWhiteSpace(key) && n.Keychip != key)
            {
                n.Keychip = key;
                if (custom != null) custom.Keychip = key;
            }
        }

        internal static void Remove(AmeNetwork n, string id)
        {
            if (string.Equals(n.ActiveProfile, id, StringComparison.OrdinalIgnoreCase)) Select(n, "online");
            n.Profiles?.RemoveAll(p => p != null && string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
        }
    }
}
