using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Cache;
using System.Net.Security;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Manager.UserDatas;
using Net;
using Net.Packet;
using Net.Packet.Helper;
using Net.Packet.Mai2;
using Process;
using Process.UserDataNet.State.UserDataULState;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// Per-song checkpoint ScoreAutoSave so mid-session crashes/exits never lose plays.
    /// </summary>
    internal static class ScoreAndNetwork
    {
        private static readonly Queue<Action<Action<bool>>> Pending = new Queue<Action<Action<bool>>>();
        private static readonly HashSet<string> Scheduled = new HashSet<string>();
        private static readonly HashSet<string> Saved = new HashSet<string>();
        private static bool _busy;
        private static MethodInfo _resumeUpload;
        private static StateULUserAime _pausedUpload;

        internal static void Install(Harmony h)
        {
            // AME-ZERO v7.0: Silicon-Boundary Cake.dll guard — ensures stock NetHttpClient accepts
            // any private server TLS cert and never rejects missing/custom Cake.dll hash on disk.
            try
            {
                var checkHash = AccessTools.Method(typeof(NetHttpClient), "CheckServerHash",
                    new[] { typeof(object), typeof(X509Certificate), typeof(X509Chain), typeof(SslPolicyErrors) });
                if (checkHash != null)
                    h.Patch(checkHash, prefix: new HarmonyMethod(typeof(ScoreAndNetwork), nameof(CheckServerHashPrefix)));

                if (GuestOnly)
                    AmeLog.Info("[Net] offline guest, game HTTP requests disabled");
                var createHttp = AccessTools.Method(typeof(NetHttpClient), "Create", new[] { typeof(string) });
                if (createHttp != null)
                    h.Patch(createHttp, prefix: new HarmonyMethod(typeof(ScoreAndNetwork), nameof(NetHttpCreatePrefix)));
                AmeLog.Info("ScoreAndNetwork (AME-ZERO NetHttpClient TLS/Cake guard) installed.");
            }
            catch (Exception ex) { AmeLog.Warn("[ScoreAndNetwork] NetHttpClient guard error", ex); }

            try
            {
                h.Patch(AccessTools.Method(typeof(OperationManager), "CheckAuth_Proc"), postfix: new HarmonyMethod(typeof(ScoreAndNetwork), nameof(CheckAuthPostfix)));
            }
            catch (Exception ex) { AmeLog.Warn("[ScoreAndNetwork] game server URI fix", ex); }

            try
            {
                h.Patch(AccessTools.Method(typeof(Packet), "ProcImpl"), postfix: new HarmonyMethod(typeof(ScoreAndNetwork), nameof(PacketProcPostfix)));
                h.Patch(AccessTools.Method(typeof(EntryProcess), "OnStart"), postfix: new HarmonyMethod(typeof(ScoreAndNetwork), nameof(LogOnlineChecks)));
            }
            catch (Exception ex) { AmeLog.Warn("[ScoreAndNetwork] net log hooks", ex); }

            if (!AmeRuntimeConfig.Current.Gameplay.ScoreAutoSave) return;
            try
            {
                _resumeUpload = AccessTools.Method(typeof(StateULUserAime), "RequestUploadUserPlayLogData");
                if (_resumeUpload == null) return;

                h.Patch(AccessTools.Method(typeof(EntryProcess), "OnStart"), postfix: new HarmonyMethod(typeof(ScoreAndNetwork), nameof(OnEntryStart)));
                h.Patch(AccessTools.Method(typeof(ResultProcess), "OnStart"), postfix: new HarmonyMethod(typeof(ScoreAndNetwork), nameof(OnResultCheckpoint)));
                h.Patch(_resumeUpload, prefix: new HarmonyMethod(typeof(ScoreAndNetwork), nameof(BeforeFinalLogs)));
                AmeLog.Info("ScoreAndNetwork (ScoreAutoSave) installed.");
            }
            catch (Exception ex) { AmeLog.Warn("[ScoreAndNetwork] Install error", ex); }
        }

        private static bool GuestOnly => string.Equals(AmeRuntimeConfig.Current.Network?.Mode,
            "offline",StringComparison.OrdinalIgnoreCase);

        private static readonly FieldInfo NetIsTrueDllField   = AccessTools.Field(typeof(NetHttpClient), "isTrueDll");
        private static readonly FieldInfo NetRequestField     = AccessTools.Field(typeof(NetHttpClient), "_request");
        private static readonly FieldInfo NetCachePolicyField = AccessTools.Field(typeof(NetHttpClient), "_cachePolicy");

        private static string ExtractConfiguredHost(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string s = raw.Trim();
            if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) s = s.Substring(7);
            else if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) s = s.Substring(8);
            int slash = s.IndexOf('/');
            if (slash >= 0) s = s.Substring(0, slash);
            int colon = s.IndexOf(':');
            if (colon >= 0) s = s.Substring(0, colon);
            return s.Trim();
        }

        private static bool ValidateGameServerCert(object sender, X509Certificate cert, X509Chain chain, SslPolicyErrors sslErrors)
        {
            if (sslErrors == SslPolicyErrors.None) return true;
            // Allow self-signed / private-server TLS ONLY for configured game server / loopback (never blindly for unrelated hosts)
            if (sender is HttpWebRequest req && req.RequestUri != null)
            {
                string reqHost = req.RequestUri.Host ?? "";
                string cfgHost = ExtractConfiguredHost(AmeRuntimeConfig.Current?.Network?.Server);
                if (reqHost.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                    reqHost == "127.0.0.1" ||
                    (!string.IsNullOrEmpty(cfgHost) && reqHost.Equals(cfgHost, StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
            return false;
        }

        // Stock NetHttpClient.Create(string url) minus its Plugins\Cake.dll SHA-256 gate, which throws when the file is
        // absent and blanks the URL when it is not SEGA's build. Harmony binds prefix arguments by name: keep "url".
        // Certificate checks stay per request instead of the stock process-wide ServicePointManager callback.
        private static bool NetHttpCreatePrefix(string url, ref NetHttpClient __result)
        {
            // Explicit offline mode has no server. Use the existing unavailable
            // client path without starting HTTP retries or faking a response.
            if (GuestOnly) { __result=null; return false; }
            try { NetIsTrueDllField?.SetValue(null, true); } catch { }
            if (NetRequestField == null || NetCachePolicyField == null) return true;
            var client = new NetHttpClient();
            try
            {
                var request = WebRequest.Create(url) as HttpWebRequest;
                if (request == null) { client.Dispose(); __result = null; return false; }
                request.CachePolicy = (RequestCachePolicy)NetCachePolicyField.GetValue(client);
                request.ServerCertificateValidationCallback = ValidateGameServerCert;
                NetRequestField.SetValue(client, request);
                client.State = 1;
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; // as stock Create does
                __result = client;
            }
            catch
            {
                client.Dispose();
                __result = null;
            }
            return false;
        }

        private static bool CheckServerHashPrefix(
            object sender, X509Certificate certificate, X509Chain chain, SslPolicyErrors sslPolicyErrors,
            ref bool __result)
        {
            __result = ValidateGameServerCert(sender, certificate, chain, sslPolicyErrors);
            return false;
        }

        // ---- game server URI. Stock CheckAuth_Proc builds ServerUri as "https://" + Auth.GameServerUri, i.e. it
        // expects ALL.Net to hand back a bare host/path. Private servers (and amdaemon, which passes the PowerOn uri
        // through) hand back a full "http://host:port/token/", so stock ends up with "https://http://..." and every
        // game-server request fails, leaving card login greyed out. Take the server's own scheme when it gave one.
        private static readonly FieldInfo OpDataField = AccessTools.Field(typeof(OperationManager), "_operationData");
        private static readonly FieldInfo ServerUriField = AccessTools.Field(typeof(Manager.Operation.OperationData), "_serverUri");

        private static void CheckAuthPostfix(OperationManager __instance)
        {
            try
            {
                var od = OpDataField?.GetValue(__instance);
                string uri = od == null ? null : ServerUriField?.GetValue(od) as string;
                if (string.IsNullOrEmpty(uri)) return;
                foreach (var inner in new[] { "http://", "https://" })
                {
                    if (!uri.StartsWith("https://" + inner, StringComparison.OrdinalIgnoreCase)) continue;
                    string fixedUri = uri.Substring("https://".Length);
                    ServerUriField.SetValue(od, fixedUri);
                    var u = new Uri(fixedUri);
                    AmeLog.Info($"[Net] game server {u.Scheme}://{u.Authority}/... (scheme as ALL.Net gave it)");
                    return;
                }
            }
            catch (Exception ex) { AmeLog.Warn("[Net] game server URI fix failed", ex); }
        }

        // ---- network log: one line per game-server request when it finishes or fails (API name, outcome, HTTP
        // status), so "card login unavailable" can be traced to the request that failed. No URLs, no bodies: the
        // server address can carry a per-cabinet token.
        private static readonly Dictionary<int, PacketState> NetSeen = new Dictionary<int, PacketState>();

        private static void PacketProcPostfix(Packet __instance, PacketState __result)
        {
            try
            {
                int key = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(__instance);
                PacketState before;
                bool known = NetSeen.TryGetValue(key, out before);
                if (known && before == __result) return;
                if (NetSeen.Count > 512) NetSeen.Clear();
                NetSeen[key] = __result;
                if (__result != PacketState.Done && __result != PacketState.Error) return;
                string api = __instance.Query?.Api ?? "?";
                if (__result == PacketState.Done)
                    AmeLog.Info($"[Net] {api}: ok");
                else if (GuestOnly)
                    AmeLog.Info($"[Net] {api}: {__instance.Status} (offline mode: no server, expected)");
                else
                    AmeLog.Warn($"[Net] {api}: {__instance.Status} (http {__instance.HttpStatus}, {__instance.WebException})");
            }
            catch { }
        }

        // The login screen turns the card reader on only when all four hold; otherwise it greys the network icon
        // and offers guest play only (stock behaviour, same as a cabinet with its line down).
        private static void LogOnlineChecks()
        {
            try
            {
                var op = Singleton<OperationManager>.Instance;
                AmeLog.Info($"[Net] login screen: auth={op.IsAuthGood} aimeDb={op.IsAliveAimeServer} gameServer={op.IsAliveServer} " +
                            $"downloadedOnce={op.WasDownloadSuccessOnce} -> card login {(op.IsAuthGood && op.IsAliveAimeServer && op.IsAliveServer && op.WasDownloadSuccessOnce ? "available" : "UNAVAILABLE (guest only)")}");
            }
            catch (Exception ex) { AmeLog.Warn("[Net] online check read failed", ex); }
        }

        private static void OnEntryStart()
        {
            if (_busy) return;
            Pending.Clear();
            Scheduled.Clear();
            Saved.Clear();
            _pausedUpload = null;
        }

        private static void OnResultCheckpoint()
        {
            try
            {
                int latest = Singleton<GamePlayManager>.Instance.GetScoreListCount() - 1;
                if (latest < 0) return;
                for (int p = 0; p < 2; p++)
                {
                    int player = p;
                    UserData profile = Singleton<UserDataManager>.Instance.GetUserData(player);
                    if (profile == null || !profile.IsEntry || profile.IsGuest()) continue;
                    string receipt = player + ":" + latest;
                    if (!Scheduled.Add(receipt)) continue;
                    Pending.Enqueue(done => SendPlaylog(player, profile, latest, receipt, done));
                }
                Pump();
            }
            catch (Exception ex) { AmeLog.Warn("[ScoreAutoSave] Checkpoint error", ex); }
        }

        private static void SendPlaylog(int player, UserData profile, int track, string receipt, Action<bool> done)
        {
            bool finished = false;
            Action<bool> finish = ok =>
            {
                if (finished) return;
                finished = true;
                if (ok) Saved.Add(receipt);
                AmeLog.Info($"[ScoreAutoSave] player={player} track={track} ok={ok}");
                done(ok);
            };
            try
            {
                var token = Singleton<OperationManager>.Instance.GetAccessToken(player);
                PacketHelper.StartPacket(new PacketUploadUserPlaylog(player, profile, track, token, r => finish(r == 1), _ => finish(false)));
            }
            catch (Exception ex)
            {
                AmeLog.Warn("[ScoreAutoSave] Packet error", ex);
                finish(false);
            }
        }

        private static void Pump()
        {
            if (_busy) return;
            if (Pending.Count == 0)
            {
                if (_pausedUpload != null)
                {
                    var u = _pausedUpload;
                    _pausedUpload = null;
                    try { _resumeUpload?.Invoke(u, Array.Empty<object>()); } catch { }
                }
                return;
            }
            _busy = true;
            var next = Pending.Dequeue();
            next(_ =>
            {
                _busy = false;
                Pump();
            });
        }

        private static bool BeforeFinalLogs(StateULUserAime __instance, int ____index, ref int ____trackNo)
        {
            if (_busy || Pending.Count > 0)
            {
                _pausedUpload = __instance;
                return false;
            }
            while (Saved.Contains(____index + ":" + ____trackNo)) ++____trackNo;
            return true;
        }
    }
}
