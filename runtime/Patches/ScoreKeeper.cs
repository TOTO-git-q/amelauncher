using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Ame.Packages;
using DB;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Manager.MaiStudio;
using Manager.UserDatas;
using Net;
using Process;
using Process.Entry;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// Fills the score book (saves\scores\) from the running game and shows it to offline players. Every finished
    /// play is noted on the result screen, whatever the channel; each login's scoreboard is kept as the server sent
    /// it; an offline player sees their merged bests and the rating the game works out from them.
    /// Nothing here talks to a server. ScoreAndNetwork sends what the ledger holds.
    /// </summary>
    internal static class ScoreKeeper
    {
        private static ScoreBook _book;
        private static volatile ScoreBook.Pages _pages;
        [PerSide(Credit = true)] private static string[] Cards = { "", "" };      // the card each side logged in with, "" for a guest
        [PerSide(Credit = true)] private static Guest[] Guests = new Guest[2];    // whom each guest of this credit plays for, once asked
        [PerSide(Credit = true)] private static bool[] Shown = new bool[2];       // this guest is playing on their merged bests
        [PerSide(Credit = true)] private static bool[] Fresh = new bool[2];       // the first music select after this login is still to come
        [PerSide(Credit = true)] private static bool _cardLogin;

        internal static void Install(Harmony h)
        {
            _book = new ScoreBook(Path.Combine(Boot.RootDir ?? "", "saves"));
            Hook(h, typeof(EntryProcess), "OnStart", nameof(OnEntry), Priority.First);
            Hook(h, typeof(TryEntry), "DecideEntry", nameof(OnDecided), Priority.Normal);
            Hook(h, typeof(ResultProcess), "OnStart", nameof(OnResult), Priority.First);
            // ScoreAndNetwork merges and sends in between: first keep the download, last note what the merge made of it.
            Hook(h, typeof(MusicSelectProcess), "OnStart", nameof(KeepDownloads), Priority.First);
            Hook(h, typeof(MusicSelectProcess), "OnStart", nameof(KeepProfiles), Priority.Last);
            bool offline = ScoreAndNetwork.GuestOnly && AmeRuntimeConfig.Current.Gameplay.OfflineScores;
            if (offline) Hook(h, typeof(UserDataManager), "SetGuestContentBit", nameof(ShowOffline), Priority.Normal);

            string server = ScoreAndNetwork.ServerKey;
            var people = AmeRuntimeConfig.Wallet().Select(c => ScoreBook.PersonOf(c.Value)).Where(p => p.Length != 0).Distinct().ToList();
            Later("start", () =>
            {
                string taken = _book.Start(server, people);
                if (taken != null) AmeLog.Info("[Scores] book started from earlier saves: " + taken);
            });
            AmeLog.Info($"ScoreKeeper installed. offlineView={offline} carryOver={AmeRuntimeConfig.Current.Gameplay.ScoreCarryOver}");
        }

        private static void Hook(Harmony h, System.Type type, string method, string postfix, int priority) =>
            h.Patch(AccessTools.Method(type, method) ?? throw new MissingMethodException(type.Name, method),
                postfix: new HarmonyMethod(typeof(ScoreKeeper), postfix) { priority = priority });

        // ---- the file, one job after another off the main thread

        private static readonly object Queue = new object();
        private static Task _work = Task.CompletedTask;

        private static void Later(string what, Action job)
        {
            lock (Queue)
                _work = _work.ContinueWith(_ =>
                {
                    try { job(); }
                    catch (Exception ex) { AmeLog.Warn("[Scores] " + what + " failed", ex); }
                }, TaskScheduler.Default);
        }

        private static ScoreBook.Pages Book()
        {
            Task work;
            lock (Queue) work = _work;
            if (!work.Wait(3000)) AmeLog.Warn("[Scores] book still busy after 3 s");
            return _pages;
        }

        private static void Reread() => Later("read", () =>
        {
            var pages = _book.Read();
            if (pages.Unreadable != 0) AmeLog.Warn($"[Scores] {pages.Unreadable} unreadable line(s) skipped, first: {pages.FirstProblem}");
            _pages = pages;
        });

        // ---- who is playing

        /// <summary>
        /// A guest is the launcher's active card when there was no way to log in: offline mode, or a server that did
        /// not answer. With card login available a guest chose to be nobody, and so did a second guest beside the
        /// first. Null for those. Another card chosen while the guest plays is for the next credit.
        /// </summary>
        private static string GuestCard(int player)
        {
            if (Guests[player] == null)
            {
                bool nobody = !ScoreAndNetwork.GuestOnly && _cardLogin || player != 0 && (DualSide.Seeded || Singleton<UserDataManager>.Instance.GetUserData(0).IsEntry);
                Guests[player] = new Guest { Person = nobody ? null : ScoreBook.PersonOf(AmeRuntimeConfig.ActiveCode) };
            }
            return Guests[player].Person;
        }

        private sealed class Guest { internal string Person; }

        private static string PersonAt(int player, UserData user) =>
            Cards[player].Length != 0 || !user.IsGuest() ? Cards[player] : GuestCard(player) ?? "";

        private static IEnumerable<KeyValuePair<int, UserData>> Playing()
        {
            for (int player = 0; player < 2; player++)
            {
                UserData user = Singleton<UserDataManager>.Instance.GetUserData(player);
                if (user != null && user.IsEntry && !user.IsTrial()) yield return new KeyValuePair<int, UserData>(player, user);
            }
        }

        private static void OnEntry()
        {
            for (int player = 0; player < 2; player++)
            {
                Cards[player] = "";
                Guests[player] = null;
                Shown[player] = false;
                Fresh[player] = true;
            }
            try
            {
                var op = Singleton<OperationManager>.Instance;
                _cardLogin = op.IsAuthGood && op.IsAliveAimeServer && op.IsAliveServer && op.WasDownloadSuccessOnce;
            }
            catch (Exception ex) { AmeLog.Warn("[Scores] online check failed", ex); }
            Reread();
        }

        // TryEntry.DecideEntry(bool isFreedom, UserData.UserIDType type, int index, ulong userId, string userName, string accessCode, ...)
        private static void OnDecided(int index, ulong userId, string accessCode)
        {
            if ((uint)index < 2) Cards[index] = UserID.IsGuest(userId) ? "" : ScoreBook.PersonOf(accessCode);
        }

        // ---- plays

        private static void OnResult()
        {
            try
            {
                if (GameManager.IsTutorial || GameManager.IsAutoPlay()) return;
                var play = Singleton<GamePlayManager>.Instance;
                DateTime now = DateTime.UtcNow;
                foreach (var side in Playing())
                {
                    int player = side.Key;
                    UserData user = side.Value;
                    bool guest = user.IsGuest();
                    var entry = new ScoreBook.Play
                    {
                        Id = now.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture) + "-" + player,
                        Person = PersonAt(player, user),
                        Server = ScoreAndNetwork.GuestOnly ? ScoreBook.Offline : ScoreAndNetwork.ServerKey,
                        User = guest ? 0 : user.Detail.UserID,
                        Score = new ChartScore
                        {
                            Music = GameManager.SelectMusicID[0], Level = GameManager.SelectDifficultyID[player],
                            Achievement = play.GetAchivement(player), Dx = play.GetDeluxeScore(player),
                            Combo = (int)play.GetComboType(player), Sync = (int)play.GetSyncType(player), At = ScoreBook.Stamp(now),
                        },
                    };
                    Later("play", () =>
                    {
                        try { _book.AddPlay(entry); }
                        catch (Exception) { if (guest) ScoreSaveTip.Notice("这首没能记进本机账本，原因在日志里"); throw; }
                        AmeLog.Info($"[Scores] play noted: music={entry.Score.Music} level={entry.Score.Level} achievement={entry.Score.Achievement / 10000.0:0.0000} channel={(guest ? "guest" : "online")} player={(entry.Person.Length == 0 ? "unnamed" : "card")}");
                        if (guest && entry.Person.Length != 0)
                            ScoreSaveTip.Notice(AmeRuntimeConfig.Current.Gameplay.ScoreCarryOver ? "已记进本机账本，下次刷卡登录补到云端" : "已记进本机账本");
                    });
                    KeepProfile(player, user);
                }
            }
            catch (Exception ex) { AmeLog.Warn("[Scores] result not noted", ex); }
        }

        // ---- the account, as its server sent it

        private static void KeepDownloads()
        {
            foreach (var side in Playing())
            {
                int player = side.Key;
                UserData user = side.Value;
                if (!Fresh[player] || user.IsGuest()) continue;
                try
                {
                    var rows = Singleton<NetDataManager>.Instance.GetNetUserData(player)?.MusicDetailList;
                    if (rows == null) { AmeLog.Warn($"[Scores] player={player}: no scoreboard in this login"); continue; }
                    var account = new ScoreBook.Account
                    {
                        Server = ScoreAndNetwork.ServerKey, User = user.Detail.UserID, Name = user.Detail.UserName ?? "", At = ScoreBook.Now(),
                        Rating = user.Detail.Rating, HighestRating = user.Detail.HighestRating, PlayCount = user.Detail.PlayCount,
                    };
                    if (Cards[player].Length != 0) account.People.Add(Cards[player]);
                    foreach (var row in rows)
                    {
                        if (row.musicId <= 0 || (uint)row.level > 5) continue;
                        var score = new ChartScore
                        {
                            Music = row.musicId, Level = (int)row.level, Achievement = row.achievement, Dx = row.deluxscoreMax,
                            Combo = (int)row.comboStatus, Sync = (int)row.syncStatus, Plays = row.playCount,
                        };
                        account.Rows[score.Key] = score;
                    }
                    Book()?.Learn(account);
                    Later("account", () =>
                    {
                        int left = _book.SaveAccount(account);
                        AmeLog.Info($"[Scores] cloud copy kept: {account.Rows.Count} chart(s)" + (left == 0 ? "" : $"; {left} the server had before stay on this computer"));
                    });
                }
                catch (Exception ex) { AmeLog.Warn("[Scores] cloud copy failed", ex); }
            }
        }

        /// <summary>
        /// Bests made here on any channel that this login's download does not show, put into the resend ledger.
        /// </summary>
        internal static void Owe(int player, UserData user, ScoreLedger ledger)
        {
            if (!AmeRuntimeConfig.Current.Gameplay.ScoreCarryOver || Cards[player].Length == 0) return;
            var pages = Book();
            if (pages == null) return;
            int added = 0;
            foreach (var best in pages.Made(Cards[player]).Values)
                if (Lacks(user, best) && ledger.Record(ScoreAndNetwork.ServerKey, user.Detail.UserID, best)) added++;
            if (added != 0) AmeLog.Info($"[Scores] player={player}: {added} best(s) made on this computer are missing from this server, queued");
        }

        // ---- merging into the running game

        /// <summary>
        /// True when the player's table lacks part of a best. A chart this data release does not know cannot be
        /// shown or sent, so it counts as present.
        /// </summary>
        internal static bool Lacks(UserData user, ChartScore best) =>
            Known(user, best) != null && best.Beats(user.ScoreDic[best.Level].TryGetValue(best.Music, out UserScore has) ? Of(has, best.Level) : null);

        private static MusicData Known(UserData user, ChartScore row) =>
            (uint)row.Level < (uint)user.ScoreDic.Length && user.ScoreDic[row.Level] != null
                ? Singleton<DataManager>.Instance.GetMusic(row.Music) : null;

        internal static ChartScore Of(UserScore s, int level) => new ChartScore
        {
            Music = s.id, Level = level, Achievement = s.achivement, Dx = s.deluxscore, Combo = (int)s.combo, Sync = (int)s.sync, Plays = s.playcount,
        };

        /// <summary>
        /// ResultProcess.OnStart's merge: each field keeps its best and the rank follows the achievement. The
        /// rating lists take it by the rules the game applies at login (PlInformationProcess.RestoreRating).
        /// </summary>
        internal static bool Raise(UserData user, ChartScore row, out ChartScore before)
        {
            before = null;
            var song = Known(user, row);
            if (song == null) return false;
            var scores = user.ScoreDic[row.Level];
            if (scores.TryGetValue(row.Music, out UserScore score)) before = Of(score, row.Level);
            else scores.Add(row.Music, score = new UserScore(row.Music) { playcount = Math.Max(1u, row.Plays) });
            if (row.Achievement > score.achivement || before == null)
            {
                score.achivement = row.Achievement;
                score.scoreRank = GameManager.GetClearRank((int)row.Achievement, song.utagePlayStyle == UtagePlayStyle.DoublePlayerScore);
            }
            score.deluxscore = Math.Max(score.deluxscore, row.Dx);
            if (row.Combo > (int)score.combo) score.combo = (PlayComboflagID)row.Combo;
            if (ChartScore.SyncRank(row.Sync) > ChartScore.SyncRank((int)score.sync)) score.sync = (PlaySyncflagID)row.Sync;
            if (row.Music < 100000 && song.eventName.id != 0 && !Singleton<OperationManager>.Instance.IsGameNgMusicId(row.Music))
                user.UpdateScore(row.Music, row.Level, score.achivement, (uint)song.version, score.combo);
            return true;
        }

        // UserDataManager.SetGuestContentBit(long index) is the last step of a guest's set-up in
        // PlInformationProcess, before the name plate is drawn. It runs again when the guest continues.
        private static void ShowOffline(long index)
        {
            if (index < 0 || index > 1) return;
            int player = (int)index;
            try
            {
                UserData user = Singleton<UserDataManager>.Instance.GetUserData(index);
                if (user == null || !user.IsEntry || !user.IsGuest()) return;
                string person = GuestCard(player);
                var pages = person == null ? null : Book();
                if (pages == null) return;
                int shown = 0;
                foreach (var row in pages.Best(person).Values) if (Raise(user, row, out _)) shown++;
                var profile = pages.ProfileOf(person);
                if (profile != null && profile.Name.Length != 0) user.Detail.UserName = profile.Name;
                if (profile != null && profile.HighestRating > user.Detail.HighestRating) user.Detail.HighestRating = profile.HighestRating;
                Shown[player] = true;
                AmeLog.Info($"[Scores] offline player={player}: {shown} chart best(s) shown, rating {user.Detail.Rating}");
            }
            catch (Exception ex) { AmeLog.Warn("[Scores] offline view failed", ex); }
        }

        // ---- name, rating and best 50 for the launcher

        private static void KeepProfiles()
        {
            foreach (var side in Playing())
            {
                if (!Fresh[side.Key]) continue;
                Fresh[side.Key] = false;
                KeepProfile(side.Key, side.Value);
            }
        }

        private static void KeepProfile(int player, UserData user)
        {
            // A guest on an empty table has no rating worth keeping.
            if (user.IsGuest() && !Shown[player]) return;
            string person = PersonAt(player, user);
            if (person.Length == 0 && !user.IsGuest()) return;
            // Offline nobody can say the player's name or credit count; both stay as the last login had them.
            var known = user.IsGuest() ? _pages?.ProfileOf(person) ?? new ScoreBook.Profile() : null;
            var profile = new ScoreBook.Profile
            {
                Name = known?.Name ?? user.Detail.UserName ?? "", PlayCount = known?.PlayCount ?? user.Detail.PlayCount,
                Source = user.IsGuest() ? ScoreBook.Offline : ScoreAndNetwork.ServerKey, At = ScoreBook.Now(),
                Rating = user.Detail.Rating, HighestRating = user.Detail.HighestRating,
            };
            foreach (var list in new[] { user.RatingList.RatingList, user.RatingList.NewRatingList })
                foreach (var row in list.OrderByDescending(r => r.SingleRate).ThenByDescending(r => r.Achievement))
                    profile.Best.Add(new ScoreBook.BestEntry
                    {
                        Music = row.MusicId, Level = row.Level, Achievement = row.Achievement, Single = row.SingleRate,
                        New = ReferenceEquals(list, user.RatingList.NewRatingList),
                    });
            Later("profile", () => _book.SaveProfile(person, profile));
        }
    }
}
