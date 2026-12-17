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
            n.AimeDb = string.IsNullOrWhiteSpace(active.AimeDb) ? primary.AimeDb : active.AimeDb;
            n.Keychip = string.IsNullOrWhiteSpace(active.Keychip) ? primary.Keychip : active.Keychip;
            n.ActiveProfile = custom?.Id ?? id;
            n.Mode = offline ? "offline" : "online";
        }

        internal static void UpdateAccount(AmeNetwork n, string server, string key)
        {
            var custom = Find(n, n.ActiveProfile);
            bool useCustom = custom != null && !string.Equals(n.Mode, "offline", StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(server))
            {
                n.Server = server;
                if (useCustom) custom.Server = server;
            }
            if (!string.IsNullOrWhiteSpace(key) && n.Keychip != key)
            {
                n.Keychip = key;
                if (useCustom) custom.Keychip = key;
            }
        }
    }
}
