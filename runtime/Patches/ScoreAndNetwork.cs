using System;
using System.Collections.Generic;
using System.Linq;
using DB;
using MAI2System;
using System.Net;
using System.Net.Cache;
using System.Net.Security;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using Ame.Packages;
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
    /// Only confirmed playlogs are skipped at final settlement. The native final profile save still runs.
    /// </summary>
    internal static class ScoreAndNetwork
    {
        [PerSide(Credit = true)] private static ResultUploads Uploads = new ResultUploads();
        private static MethodInfo _resumeUpload;
        private static ScoreLedger _ledger;
        [PerSide(Credit = true)] private static bool _carried;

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

            // Two switches: upload each result at once, and send bests made on other channels at login. The final
            // settlement waits for either.
            bool save = AmeRuntimeConfig.Current.Gameplay.ScoreAutoSave, carry = AmeRuntimeConfig.Current.Gameplay.ScoreCarryOver;
            if (GuestOnly || !(save || carry)) return;
            try
            {
                _resumeUpload = AccessTools.Method(typeof(StateULUserAime), "RequestUploadUserPlayLogData");
                if (_resumeUpload == null) throw new MissingMethodException("RequestUploadUserPlayLogData");

                h.Patch(AccessTools.Method(typeof(EntryProcess), "OnStart"), postfix: new HarmonyMethod(typeof(ScoreAndNetwork), nameof(OnEntryStart)));
                _ledger = new ScoreLedger(System.IO.Path.Combine(Boot.RootDir ?? "", "saves", "score-ledger.json"), LedgerWarning);
                if (_ledger.Count != 0) AmeLog.Info($"[ScoreLedger] {_ledger.Count} unconfirmed best(s) on file");
                if (save) h.Patch(AccessTools.Method(typeof(ResultProcess), "OnStart"), postfix: new HarmonyMethod(typeof(ScoreAndNetwork), nameof(OnResultCheckpoint)));
                h.Patch(_resumeUpload, prefix: new HarmonyMethod(typeof(ScoreAndNetwork), nameof(BeforeFinalLogs)));
                h.Patch(AccessTools.Method(typeof(MusicSelectProcess), "OnStart"), postfix: new HarmonyMethod(typeof(ScoreAndNetwork), nameof(CarryOverBests)));
                AmeLog.Info($"ScoreAndNetwork scores installed. Upload each result={save} (playlog + profile), bests from other channels={carry}; unconfirmed bests resent at login.");
            }
            catch (Exception ex) { AmeLog.Warn("[ScoreAndNetwork] Install error", ex); }
        }

        private static void LedgerWarning(string text, Exception ex) { if (ex == null) AmeLog.Warn(text); else AmeLog.Warn(text, ex); }

        internal static bool GuestOnly => string.Equals(AmeRuntimeConfig.Current.Network?.Mode,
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
            Uploads.Reset();
            _carried = false;
        }

        // The ledger key is the server the player chose in ame.json; ALL.Net may hand out a different address later.
        internal static string ServerKey => (AmeRuntimeConfig.Current.Network?.Server ?? "").Trim().ToLowerInvariant();

        private static void OnResultCheckpoint()
        {
            try
            {
                int track = Singleton<GamePlayManager>.Instance.GetScoreListCount() - 1;
                if (track < 0 || GuestOnly) return;
                for (int slot = 0; slot < 2; slot++)
                {
                    int player = slot;
                    UserData user = Singleton<UserDataManager>.Instance.GetUserData(player);
                    if (user == null || !user.IsEntry || user.IsGuest()) continue;
                    ulong userId = user.Detail.UserID;
                    int level = GameManager.SelectDifficultyID[player], music = GameManager.SelectMusicID[player];
                    if ((uint)level < (uint)user.ScoreDic.Length && user.ScoreDic[level] != null &&
                        user.ScoreDic[level].TryGetValue(music, out UserScore best))
                        _ledger.Record(ServerKey, userId, ScoreKeeper.Of(best, level));
                    Uploads.Enqueue(player, track, (snapshot, complete) =>
                    {
                        // Freeze both packets on the result screen. A late network callback
                        // must not export a different track or run rating work during play.
                        var token = Singleton<OperationManager>.Instance.GetAccessToken(player);
                        Action<int> accepted = code =>
                        {
                            if (snapshot && code == 1) _ledger.Accepted(ServerKey, userId, music, level);
                            complete(code == 1);
                        };
                        Action<PacketStatus> failed = status => complete(false);
                        Packet packet;
                        if (snapshot)
                        {
                            RefreshSnapshot(user);
                            packet = new PacketUpsertUserAll(player, user, token, accepted, failed);
                        }
                        else packet = new PacketUploadUserPlaylog(player, user, track, token, accepted, failed);
                        return () => PacketHelper.StartPacket(packet);
                    });
                }
            }
            catch (Exception ex) { AmeLog.Warn("[ScoreAutoSave] Checkpoint error", ex); }
            finally { Uploads.Pump(); }
        }

        // Once per login, on the first music select: recorded bests the downloaded profile does not show are merged
        // into it by the result screen's own rules, then sent as one profile upload.
        private static void CarryOverBests()
        {
            if (_carried) return;
            _carried = true;
            try
            {
                for (int player = 0; player < 2; player++)
                {
                    UserData user = Singleton<UserDataManager>.Instance.GetUserData(player);
                    if (user == null || !user.IsEntry || user.IsGuest()) continue;
                    ulong userId = user.Detail.UserID;
                    ScoreKeeper.Owe(player, user, _ledger);
                    var owed = _ledger.Of(ServerKey, userId);
                    if (owed.Count == 0) continue;
                    var missing = owed.FindAll(row => ScoreKeeper.Lacks(user, row.Score));
                    var resend = _ledger.Settle(owed.FindAll(row => !missing.Contains(row)), missing);
                    AmeLog.Info($"[ScoreLedger] player={player}: server shows {owed.Count - missing.Count}/{owed.Count} recorded best(s), resending {resend.Count}" +
                                (missing.Count == resend.Count ? "" : $", {missing.Count - resend.Count} refused before"));
                    foreach (var row in resend)
                    {
                        ScoreKeeper.Raise(user, row.Score, out var before);
                        AmeLog.Info($"[ScoreLedger] music={row.Score.Music} level={row.Score.Level} {Describe(before)} -> {Describe(row.Score)} (recorded {row.Score.At}, sent before {row.Sends})");
                    }
                    if (resend.Count == 0) continue;
                    int slot = player;
                    Uploads.EnqueueProfile($"[ScoreLedger] player={slot} carried={resend.Count} kind=profile",
                        $"补传 {resend.Count} 首新高中…", $"已补传 {resend.Count} 首新高", complete =>
                    {
                        var token = Singleton<OperationManager>.Instance.GetAccessToken(slot);
                        RefreshSnapshot(user);
                        var packet = new PacketUpsertUserAll(slot, user, token, code =>
                        {
                            if (code == 1) _ledger.Sent(resend);
                            complete(code == 1);
                        }, status => complete(false));
                        return () => PacketHelper.StartPacket(packet);
                    });
                }
            }
            catch (Exception ex) { AmeLog.Warn("[ScoreLedger] carry-over failed", ex); }
            finally { Uploads.Pump(); }
        }

        private static string Describe(ChartScore s) =>
            s == null ? "no record" : $"{s.Achievement / 10000.0:0.0000}% dx={s.Dx} combo={s.Combo} sync={s.Sync}";

        private static bool BeforeFinalLogs(StateULUserAime __instance, int ____index, ref int ____trackNo)
        {
            if (Uploads.WaitForPending(() => _resumeUpload.Invoke(__instance, Array.Empty<object>()))) return false;
            ____trackNo = Uploads.NextUnsent(____index, ____trackNo);
            return true;
        }

        // Same profile fields as the game's settlement, without incrementing the
        // credit count, granting rewards, changing cards or ending the session.
        private static void RefreshSnapshot(UserData profile)
        {
            profile.CalcTotalValue();
            var current = profile.RatingList;
            var existing = new[] { current.RatingList, current.NewRatingList };
            var recommendations = new[] { new List<UserRate>(), new List<UserRate>() };
            double[] minimum = existing.Select(list => Math.Ceiling(
                ((list.Count == 0 ? 0 : list[list.Count-1].SingleRate) + 1f) / GameManager.TheoryRateBorderNum * 10d)).ToArray();
            for (int difficulty=0;difficulty<profile.ScoreDic.Length;difficulty++)
            {
                var scores = profile.ScoreDic[difficulty];
                if (scores == null) continue;
                foreach (var played in scores.Values)
                {
                    if (played.achivement >= RatingTableID.Rate_22.GetAchive()) continue;
                    var song = Singleton<DataManager>.Instance.GetMusic(played.id);
                    if (song == null) continue;
                    var candidate = new UserRate(played.id, difficulty, played.achivement, (uint)song.version, played.combo);
                    int group = candidate.OldFlag ? 0 : 1;
                    if (candidate.Level >= minimum[group] && !existing[group].Contains(candidate))
                        recommendations[group].Add(candidate);
                }
            }
            foreach (var candidates in recommendations)
            {
                candidates.Sort();
                candidates.Reverse();
                if (candidates.Count > 20) candidates.RemoveRange(20, candidates.Count - 20);
            }
            current.NextRatingList = recommendations[0];
            current.NextNewRatingList = recommendations[1];
            var detail = profile.Detail;
            var version = Singleton<SystemConfig>.Instance.config;
            detail.LastRomVersion = version.romVersionInfo.versionNo.versionString;
            detail.LastDataVersion = version.dataVersionInfo.versionNo.versionString;
            detail.LastGameId = ConstParameter.GameIDStr;
            detail.LastPlayMode = GameManager.IsCourseMode ? 2 : GameManager.IsFreedomMode ? 1 : 0;
            detail.EventWatchedDate = TimeManager.GetDateString(TimeManager.PlayBaseTime);
        }
    }
}
