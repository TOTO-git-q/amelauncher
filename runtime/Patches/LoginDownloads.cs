using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Reflection;
using HarmonyLib;
using Manager;
using Net;
using Net.Packet;
using Net.Packet.Helper;
using Process;
using UnityEngine;

namespace AmeRuntime.Patches
{
    // After a card login the game fetches the player's data one request after another: 43 requests, about 14 s on
    // mumur, most of it spent on the player-information screen. Most of them do not depend on each other, so they
    // run a few at a time (ported from SinMod's NetworkAcceleration, which ran on this build). Every request,
    // callback and retry is still the game's own, on its main thread; only the order changes. An unknown or extended
    // download plan keeps the game's serial queue.
    internal static class LoginDownloads
    {
        private sealed class Session
        {
            internal object State, Owner;
            internal Batch Lanes;
            internal readonly List<KeyValuePair<Packet, GameObject>> Packets = new List<KeyValuePair<Packet, GameObject>>();
        }

        private static readonly List<Session> Sessions = new List<Session>();
        [ThreadStatic] private static Session _starting;
        private static FieldInfo _actions, _owner, _request;
        private static MethodInfo _clearPacket;
        private static int _lanes;

        internal static void Install(Harmony h)
        {
            _lanes = AmeRuntimeConfig.Current.Network.LoginLanes;
            if (_lanes <= 1) { AmeLog.Info("[Net] login downloads one by one (loginLanes <= 1)"); return; }
            var state = typeof(UserData).Assembly.GetType("Process.UserDataNet.State.UserDataDLState.Exist.StateUserDownload");
            var init = state == null ? null : AccessTools.DeclaredMethod(state, "Init", System.Type.EmptyTypes);
            _actions = state == null ? null : AccessTools.Field(state, "_actions");
            _owner = state == null ? null : AccessTools.Field(state, "Process");
            _request = AccessTools.Field(typeof(NetHttpClient), "_request");
            _clearPacket = AccessTools.Method(typeof(Packet), "Clear");
            if (init == null || _actions?.FieldType != typeof(Queue<Action>) || _owner == null || _request == null || _clearPacket == null)
            {
                AmeLog.Info("[Net] login download state not recognised; downloads stay one by one");
                return;
            }
            h.Patch(AccessTools.Method(typeof(NetHttpClient), "Create"), postfix: new HarmonyMethod(typeof(LoginDownloads), nameof(ClientCreated)));
            h.Patch(init, postfix: new HarmonyMethod(typeof(LoginDownloads), nameof(Prepare)));
            h.Patch(AccessTools.Method(typeof(UserDataDLProcess), "OnError"), prefix: new HarmonyMethod(typeof(LoginDownloads), nameof(Cancel)));
            h.Patch(AccessTools.Method(typeof(UserDataDLProcess), "TerminateProcess"), prefix: new HarmonyMethod(typeof(LoginDownloads), nameof(Cancel)));
            h.Patch(AccessTools.Method(typeof(UserDataDLProcess), "HandleMessage"), prefix: new HarmonyMethod(typeof(LoginDownloads), nameof(OnMessage)));
            h.Patch(AccessTools.Method(typeof(PacketHelper), "StartPacket"), postfix: new HarmonyMethod(typeof(LoginDownloads), nameof(PacketStarted)));
            AmeLog.Info($"[Net] login downloads {_lanes} at a time");
        }

        // StateUserDownload.Init postfix: its queue is the download plan.
        private static void Prepare(object __instance)
        {
            CancelWhere(s => ReferenceEquals(s.State, __instance));
            var session = new Session { State = __instance, Owner = _owner.GetValue(__instance) };
            try
            {
                session.Lanes = Batch.Prepare(__instance, _actions, _lanes, action =>
                {
                    var previous = _starting;
                    _starting = session;
                    try { action(); }
                    finally { _starting = previous; }
                }, done =>
                {
                    Sessions.Remove(session);
                    AmeLog.Info($"[Net] login downloads: {done.JobCount} jobs, {_lanes} at a time, {done.ElapsedMilliseconds} ms");
                });
            }
            catch (Exception ex) { AmeLog.Warn("[Net] login download lanes not prepared; one by one", ex); }
            if (session.Lanes != null) Sessions.Add(session);
            else AmeLog.Info("[Net] login download plan not recognised; one by one");
        }

        private static void PacketStarted(Packet packet, GameObject __result) =>
            _starting?.Packets.Add(new KeyValuePair<Packet, GameObject>(packet, __result));

        // .NET allows two connections to a host unless told otherwise; the lanes need theirs. Only this existing
        // service point's limit changes: no transport, timeout, retry or certificate policy is added.
        private static void ClientCreated(NetHttpClient __result)
        {
            if (_starting == null || __result == null) return;
            var request = (HttpWebRequest)_request.GetValue(__result);
            if (request != null)
                request.ServicePoint.ConnectionLimit = Math.Max(request.ServicePoint.ConnectionLimit, Math.Min(_lanes, _starting.Lanes.JobCount));
        }

        private static void Cancel(UserDataDLProcess __instance) => CancelWhere(s => ReferenceEquals(s.Owner, __instance));

        private static void OnMessage(UserDataDLProcess __instance, Message message)
        {
            if (message.Id == (int)UserDataDLProcess.MessageID.Kill) Cancel(__instance);
        }

        private static void CancelWhere(Predicate<Session> match)
        {
            foreach (var session in Sessions.FindAll(match))
            {
                session.Lanes.Cancel();
                Sessions.Remove(session);
                foreach (var packet in session.Packets)
                {
                    try { _clearPacket.Invoke(packet.Key, null); }
                    catch (Exception ex) { AmeLog.Warn("[Net] login download cleanup", ex); }
                    finally { if (packet.Value != null) UnityEngine.Object.Destroy(packet.Value); }
                }
            }
        }

        // Each lane is a shallow copy of the download state with its own continuation queue, sharing the game's
        // user-data destination. The game's first request (GetUserData) runs alone, then the lanes, then the rest
        // of the original queue (Init appends GotoNextState after this hook), so nothing moves on early.
        private sealed class Batch
        {
            private static readonly HashSet<string> Independent = new HashSet<string>(StringComparer.Ordinal)
            {
                "GetUserCard", "GetUserCharacter", "GetUserItemPlate", "GetUserItemTitle",
                "GetUserItemPartner", "GetUserItemIcon", "GetUserPresent", "GetUserItemFrame",
                "GetUserItemTicket", "GetUserMusicUnlock", "GetUserMusicUnlockMaster",
                "GetUserMusicUnlockReMaster", "GetUserMusicUnlockStrong", "GetUserCourse",
                "GetUserCharge", "GetUserFavoriteIcon", "GetUserFavoritePlate", "GetUserFavoriteTitle",
                "GetUserFavoriteChara", "GetUserFavoriteFrame", "GetUserGhost", "GetUserMap",
                "GetUserLoginBonus", "GetUserRegion", "GetUserRecommendRateMusic", "GetUserOption",
                "GetUserExtend", "GetUserRating", "GetUserMusic", "GetUserPortrait", "GetUserActivity",
                "GetUserFriendSeasonRanking", "GetUserFavoriteMusic", "GetUserMission", "GetUserFriendBonus",
                "GetUserPartnerCloseness", "GetUserIntimateItem", "GetUserShopStock", "GetUserFesta",
                "GetUserPass", "GetUserTicketLimitDate", "GetUserScoreRanking"
            };
            // Requests that read what the one before them stored stay in order, in one lane.
            private static readonly string[][] Chains =
            {
                new[] { "GetUserRival", "GetUserRivalData", "GetUserRivalMusic" },
                new[] { "GetUserCircleData", "GetUserCirclePointRanking", "GetUserCirclePointData", "GetUserCircleChallenge" }
            };
            private static readonly MethodInfo Clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.NonPublic | BindingFlags.Instance);

            private readonly Queue<Action> _pending = new Queue<Action>();
            private readonly Queue<Action> _original;
            private readonly Action<Action> _invoke;
            private readonly Action<Batch> _finished;
            private readonly Stopwatch _watch = new Stopwatch();
            private readonly int _limit;
            private int _running;
            private bool _pumping, _completed, _cancelled;
            internal int JobCount { get; private set; }
            internal long ElapsedMilliseconds => _watch.ElapsedMilliseconds;

            private Batch(Queue<Action> original, int limit, Action<Action> invoke, Action<Batch> finished)
            {
                _original = original;
                _limit = limit;
                _invoke = invoke;
                _finished = finished;
            }

            internal static Batch Prepare(object state, FieldInfo queueField, int limit, Action<Action> invoke, Action<Batch> finished)
            {
                var queue = (Queue<Action>)queueField.GetValue(state);
                var actions = queue.ToArray();
                if (actions.Length < 2 || actions[0].Method.Name != "GetUserData" ||
                    actions.Any(a => !ReferenceEquals(a.Target, state)) ||
                    actions.Select(a => a.Method.Name).Distinct().Count() != actions.Length)
                    return null;
                var chained = new HashSet<string>(Chains.SelectMany(c => c), StringComparer.Ordinal);
                if (actions.Skip(1).Any(a => !Independent.Contains(a.Method.Name) && !chained.Contains(a.Method.Name)))
                    return null;
                var byName = actions.ToDictionary(a => a.Method.Name);
                foreach (var chain in Chains)
                    if (chain.Any(byName.ContainsKey) && !chain.All(byName.ContainsKey))
                        return null;

                var batch = new Batch(queue, Math.Max(1, limit), invoke, finished);
                foreach (var action in actions.Skip(1))
                {
                    var chain = Chains.FirstOrDefault(c => c.Contains(action.Method.Name));
                    if (chain != null && chain[0] != action.Method.Name) continue;
                    var lane = Clone.Invoke(state, null);
                    var laneQueue = new Queue<Action>();
                    queueField.SetValue(lane, laneQueue);
                    foreach (var step in chain == null ? new[] { action } : chain.Select(name => byName[name]))
                    {
                        var bound = (Action)Delegate.CreateDelegate(typeof(Action), lane, step.Method);
                        laneQueue.Enqueue(() => { if (!batch._cancelled) batch._invoke(bound); });
                    }
                    laneQueue.Enqueue(batch.JobDone);
                    batch._pending.Enqueue(() => laneQueue.Dequeue()());
                }
                batch.JobCount = batch._pending.Count;
                queue.Clear();
                queue.Enqueue(actions[0]);
                queue.Enqueue(batch.Start);
                return batch;
            }

            private void Start() { _watch.Start(); Pump(); }
            internal void Cancel() { _cancelled = true; _pending.Clear(); _watch.Stop(); }
            private void JobDone() { if (!_cancelled) { _running--; Pump(); } }

            private void Pump()
            {
                if (_pumping || _cancelled || _completed) return;
                _pumping = true;
                try
                {
                    while (!_cancelled && _running < _limit && _pending.Count != 0)
                    {
                        _running++;
                        _pending.Dequeue()();
                    }
                }
                finally { _pumping = false; }
                if (!_cancelled && _running == 0 && _pending.Count == 0)
                {
                    _completed = true;
                    _watch.Stop();
                    _finished(this);
                    _original.Dequeue()();
                }
            }
        }
    }
}
