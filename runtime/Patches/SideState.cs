using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DB;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Util;
using NotesManager = Manager.NotesManager;
using Type = System.Type;

namespace AmeRuntime.Patches
{
    /// <summary>A static of AME's own that belongs to one player's flow. DualSide keeps a second value for side B.</summary>
    [AttributeUsage(AttributeTargets.Field)]
    internal sealed class PerSideAttribute : Attribute
    {
        /// <summary>It describes the credit, so it goes along when two players part in the middle of one.</summary>
        public bool Credit;
    }

    /// <summary>
    /// Everything the stock game keeps once although it describes one credit: which song, which track, the score
    /// clock, the scores, the logged-in users. Side A's values rest in the game; side B's wait here and trade
    /// places with them for as long as side B runs.
    ///
    /// Singletons keep their identity (Mono compiles a readonly static into its callers as a constant), so for
    /// them the contents trade places, field by field, with a second instance that only this class knows.
    ///
    /// Two players may part in the middle of a credit, and join again. What describes the credit then has to follow
    /// player 2: a plain value is copied, and of a table with a seat per player (all of the game's are [player]) the
    /// second seat changes hands.
    /// </summary>
    internal sealed class SideState
    {
        // Facts about the machine or the process, not about a credit. The master clock counts for both sides.
        private static readonly HashSet<string> Machine = new HashSet<string>
        {
            "StreamingAssetsPath", "IsGotoSystemTest", "IsGotoReboot", "IsException", "IsGotoSystemError", "IsErrorMode",
            "IsGameProcMode", "IsInitializeEnd", "_gameMasterPreTime", "_gameMasterTime", "_gameMasterFrame",
            "_gameMasterAddFrame", "_gameMasterPreRealTime", "_gameMasterTimeD", "_gameMasterPreTimeD",
        };

        private static readonly Type[] WholeManagers =
        {
            typeof(CourseManager), typeof(GamePlayManager), typeof(GhostManager), typeof(MissionManager), typeof(NetDataManager),
            typeof(TicketManager), typeof(UserDataManager), typeof(SpecialEffectManager), typeof(MagicalPassManager),
        };

        // MapMaster also holds the map catalogue, which is the same for everybody and slow to build.
        private static readonly string[] MapFields =
        {
            "RefUserMapList", "RefExistMapIDList", "IsCallAwake", "IsNeedAwake", "RefConvertUserMapList",
            "IsConvertMapDistance", "TicketID", "<IsCreateMapData>k__BackingField",
        };

        private abstract class Slot
        {
            internal bool Credit;
            internal abstract void Trade();
            internal abstract void HandOver();
            internal abstract void HandBack();
        }

        private sealed class StaticSlot<T> : Slot
        {
            private readonly AccessTools.FieldRef<T> _at;
            private T _other;
            public StaticSlot(FieldInfo field, object other) { _at = AccessTools.StaticFieldRefAccess<T>(field); _other = (T)other; }
            internal override void Trade() { ref T here = ref _at(); T kept = here; here = _other; _other = kept; }
            internal override void HandOver() => _other = (T)Seats.Over(_at(), _other);
            internal override void HandBack() => Seats.Back(_at(), _other);
        }

        private sealed class MemberSlot<TOwner, T> : Slot where TOwner : class
        {
            private readonly TOwner _owner;
            private readonly AccessTools.FieldRef<TOwner, T> _at;
            private T _other;
            public MemberSlot(object owner, FieldInfo field, object other)
            {
                _owner = (TOwner)owner;
                _at = AccessTools.FieldRefAccess<TOwner, T>(field);
                _other = (T)other;
            }
            internal override void Trade() { ref T here = ref _at(_owner); T kept = here; here = _other; _other = kept; }
            internal override void HandOver() => _other = (T)Seats.Over(_at(_owner), _other);
            internal override void HandBack() => Seats.Back(_at(_owner), _other);
        }

        private static class Seats
        {
            private static bool Plain(Type type) => type.IsValueType || type == typeof(string);

            /// <summary>Side B's value from now on, given side A's and the one that waited here.</summary>
            internal static object Over(object here, object other)
            {
                if (here is ResultUploads uploads) return uploads.Branch();
                if (here is Array table)
                {
                    var item = table.GetType().GetElementType();
                    if (Plain(item)) return table.Clone();
                    if (table.Rank != 1 || table.Length < 2) return here;
                    var seats = other as Array;
                    if (seats == null || seats.Length != table.Length) seats = Array.CreateInstance(item, table.Length);
                    for (int i = 0; i < table.Length; i++)
                        if (seats.GetValue(i) == null && table.GetValue(i) != null) seats.SetValue(Blank(item), i);
                    Swap(table, seats);
                    return seats;
                }
                if (here != null && here.GetType().IsGenericType)
                {
                    var kind = here.GetType().GetGenericTypeDefinition();
                    if (kind == typeof(List<>) || kind == typeof(Dictionary<,>)) return Activator.CreateInstance(here.GetType(), here);
                }
                return here;
            }

            /// <summary>Player 2's seat returns to side A; everything both have only one of stays side A's.</summary>
            internal static void Back(object here, object other)
            {
                if (!(here is Array table) || !(other is Array seats) || table.Rank != 1 || table.Length < 2 || seats.Length != table.Length) return;
                if (Plain(table.GetType().GetElementType())) Array.Copy(seats, 1, table, 1, 1);
                else Swap(table, seats);
            }

            private static void Swap(Array a, Array b) { object kept = a.GetValue(1); a.SetValue(b.GetValue(1), 1); b.SetValue(kept, 1); }

            private static object Blank(Type item)
            {
                if (item.IsArray) return Array.CreateInstance(item.GetElementType(), 0);
                return typeof(UnityEngine.Object).IsAssignableFrom(item) || item.GetConstructor(Type.EmptyTypes) == null ? null : Activator.CreateInstance(item);
            }
        }

        private readonly Slot[] _slots;
        internal int Count => _slots.Length;
        internal Credit CreditB { get; }
        internal AimeReaderManager ReaderB { get; }

        internal SideState()
        {
            var slots = new List<Slot>();
            void Add(Slot slot, bool credit) { slot.Credit = credit; slots.Add(slot); }
            foreach (var field in Statics(typeof(GameManager)))
            {
                string name = field.Name[0] == '<' ? field.Name.Substring(1, field.Name.IndexOf('>') - 1) : field.Name;
                if (!Machine.Contains(name)) Add(OfStatic(field), true);
            }
            foreach (var field in Statics(typeof(NotesManager))) Add(OfStatic(field), false);
            Add(OfStatic(Need(typeof(TimeManager), "<PlayBaseTime>k__BackingField")), true);
            Add(OfStatic(Need(typeof(Manager.Party.Party.Party), "_manager"), null), false);

            foreach (var type in WholeManagers)
            {
                object live = Instance(typeof(Singleton<>), type), spare = Activator.CreateInstance(type);
                for (var level = type; level != null && level != typeof(object); level = level.BaseType)
                    foreach (var field in level.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        Add(OfMember(live, field, field.GetValue(spare)), type != typeof(SpecialEffectManager));
            }

            var maps = Singleton<MapMaster>.Instance;
            foreach (string name in MapFields)
            {
                var field = Need(typeof(MapMaster), name);
                Add(OfMember(maps, field, field.FieldType.IsValueType ? Activator.CreateInstance(field.FieldType) : null), true);
            }

            // The credit counter is the machine's; who has paid and who waits for a coin is the side's.
            var am = SingletonStateMachine<AmManager, AmManager.EState>.Instance;
            CreditB = new Credit();
            AccessTools.Field(typeof(Credit), "_prevCredit").SetValue(CreditB, CreditB.NowCredit);
            CreditB.ClearPaydCost();
            ReaderB = new AimeReaderManager();
            Add(OfMember(am, Need(typeof(AmManager), "<Credit>k__BackingField"), CreditB), false);
            Add(OfMember(am, Need(typeof(AmManager), "<AimeReader>k__BackingField"), ReaderB), false);

            foreach (var type in typeof(SideState).Assembly.GetTypes())
                foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (field.GetCustomAttribute<PerSideAttribute>(false) is PerSideAttribute mark)
                    {
                        if (field.IsInitOnly) throw new NotSupportedException($"[PerSide] {type.Name}.{field.Name} is readonly");
                        Add(OfStatic(field), mark.Credit);
                    }
            _slots = slots.ToArray();
        }

        internal void Trade()
        {
            var slots = _slots;
            for (int i = 0; i < slots.Length; i++) slots[i].Trade();
        }

        /// <summary>The credit both players share becomes two: player 2's share moves to side B. Side B must not be running.</summary>
        internal void HandOver() { foreach (var slot in _slots) if (slot.Credit) slot.HandOver(); }

        /// <summary>And back: side A's credit has both players again. Both must have played the same number of tracks.</summary>
        internal void HandBack()
        {
            var logs = AccessTools.Field(typeof(GamePlayManager), "_scoreLists");
            var ours = (System.Collections.IList)logs.GetValue(Singleton<GamePlayManager>.Instance);
            Trade();
            var theirs = (System.Collections.IList)logs.GetValue(Singleton<GamePlayManager>.Instance);
            long time = GameManager.GetFreedomModeMSec();
            Trade();
            foreach (var slot in _slots) if (slot.Credit) slot.HandBack();
            for (int track = 0; track < ours.Count && track < theirs.Count; track++)
            {
                if (ReferenceEquals(ours[track], theirs[track])) continue;      // played before they parted
                var scores = AccessTools.Field(ours[track].GetType(), "_score");
                ((GameScoreList[])scores.GetValue(ours[track]))[1] = ((GameScoreList[])scores.GetValue(theirs[track]))[1];
            }
            if (GameManager.IsFreedomMode && time > GameManager.GetFreedomModeMSec())
                AccessTools.StaticFieldRefAccess<long>(AccessTools.Field(typeof(GameManager), "_freedomTime"))() = time;
        }

        private static IEnumerable<FieldInfo> Statics(Type type) =>
            type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(f => !f.IsLiteral && !f.IsInitOnly);

        private static FieldInfo Need(Type type, string name) =>
            AccessTools.DeclaredField(type, name) ?? throw new MissingFieldException(type.FullName, name);

        private static object Instance(Type holder, Type type) =>
            AccessTools.PropertyGetter(holder.MakeGenericType(type), "Instance").Invoke(null, null);

        private static Slot OfStatic(FieldInfo field) => OfStatic(field, Fresh(field.GetValue(null)));
        private static Slot OfStatic(FieldInfo field, object other) =>
            (Slot)Activator.CreateInstance(typeof(StaticSlot<>).MakeGenericType(field.FieldType), field, other);
        private static Slot OfMember(object owner, FieldInfo field, object other) =>
            (Slot)Activator.CreateInstance(typeof(MemberSlot<,>).MakeGenericType(field.DeclaringType, field.FieldType), owner, field, other);

        // What side B starts from: plain values as they are now (side A is on the title screen), containers of the
        // same shape with none of side A's objects in them.
        private static object Fresh(object now)
        {
            if (now == null || now is string || now.GetType().IsValueType) return now;
            if (now is Array a)
            {
                var item = a.GetType().GetElementType();
                var lengths = Enumerable.Range(0, a.Rank).Select(a.GetLength).ToArray();
                var copy = Array.CreateInstance(item, lengths);
                if (item.IsValueType || item == typeof(string)) Array.Copy(a, copy, a.Length);
                return copy;
            }
            return now.GetType().GetConstructor(Type.EmptyTypes) != null ? Activator.CreateInstance(now.GetType()) : null;
        }
    }
}
