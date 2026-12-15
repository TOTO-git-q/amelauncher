using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Xml;
using System.Xml.Serialization;
using HarmonyLib;
using Manager;
using Manager.MaiStudio.Serialize;

namespace AmeRuntime.Patches
{
    // The four large cosmetic catalogues are read on independent workers.
    // Stream each record into the game's own type. Do not change XmlDocument,
    // the shared generic LoadData implementation, or any gameplay XML reader.
    internal static class CatalogueXml
    {
        private static readonly MethodInfo Load = AccessTools.DeclaredMethod(typeof(DataManager), "LoadData");
        private static readonly MethodInfo Parse = AccessTools.DeclaredMethod(typeof(DataManager), "Deserialize");

        internal static void Install(Harmony harmony)
        {
            if (Load == null || Parse == null || !Load.IsGenericMethodDefinition || !Parse.IsGenericMethodDefinition) return;
            Bind<TitleData>(harmony,nameof(LoadTitle));
            Bind<IconData>(harmony,nameof(LoadIcon));
            Bind<PlateData>(harmony,nameof(LoadPlate));
            Bind<FrameData>(harmony,nameof(LoadFrame));
        }

        private static void Bind<T>(Harmony harmony, string name)
        {
            // Use the original game loop for enumeration, priority, paths,
            // disabled entries and error accounting. Copy it only for this
            // concrete type. Mono shares generic code between other records.
            try
            {
                var caller=AccessTools.DeclaredMethod(typeof(DataManager),name);
                var stub=AccessTools.DeclaredMethod(typeof(CatalogueXml),name);
                if (caller==null || stub==null) return;
                var load=Load.MakeGenericMethod(typeof(T));
                if (Harmony.GetPatchInfo(load)?.Owners.Count>0) return;
                var stream=AccessTools.DeclaredMethod(typeof(CatalogueXml),nameof(StreamRecord));
                if (Harmony.ReversePatch(load,new HarmonyMethod(stub),stream,null)==null) return;
                harmony.Patch(caller,transpiler:new HarmonyMethod(typeof(CatalogueXml),nameof(UseReader)));
            }
            catch (Exception ex) { AmeLog.Warn("[Startup] original XML reader for " + name,ex); }
        }

        private static IEnumerable<CodeInstruction> UseReader(IEnumerable<CodeInstruction> source, MethodBase __originalMethod)
        {
            var stub = AccessTools.DeclaredMethod(typeof(CatalogueXml), __originalMethod.Name);
            var output=stub.GetParameters()[4].ParameterType;
            foreach (var op in source)
            {
                if (op.operand is MethodInfo method && method.IsGenericMethod && method.GetGenericMethodDefinition()==Load &&
                    method.GetParameters()[3].ParameterType==output)
                {
                    op.opcode=OpCodes.Call;
                    op.operand=stub;
                }
                yield return op;
            }
        }

        private static IEnumerable<CodeInstruction> StreamRecord(IEnumerable<CodeInstruction> source)
        {
            int matched=0;
            foreach (var op in source)
            {
                if (op.operand is MethodInfo m && m.IsGenericMethod && m.GetGenericMethodDefinition()==Parse)
                {
                    var row=m.GetGenericArguments()[0];
                    if (row.ContainsGenericParameters) throw new NotSupportedException(row.Name);
                    op.operand=AccessTools.DeclaredMethod(typeof(Record<>).MakeGenericType(row), "Read");
                    matched++;
                }
                yield return op;
            }
            if (matched!=1) throw new NotSupportedException("unexpected catalogue reader");
        }

        private static class Record<T>
        {
            private delegate bool Original(string path, out T record);
            private static readonly Original Fallback = (Original)Parse.MakeGenericMethod(typeof(T)).CreateDelegate(typeof(Original));
            [ThreadStatic] private static XmlSerializer _serializer;
            [ThreadStatic] private static XmlReaderSettings _settings;
            [ThreadStatic] private static bool _warned;

            internal static bool Read(string path, out T record)
            {
                try
                {
                    if (_settings==null)
                    {
                        _serializer=new XmlSerializer(typeof(T));
                        _settings=new XmlReaderSettings { NameTable=new NameTable(), XmlResolver=null };
                        AmeLog.Info("[Startup] streaming "+typeof(T).Name);
                    }
                    using (var input=File.OpenRead(path))
                    using (var xml=XmlReader.Create(input,_settings))
                    {
                        xml.MoveToContent();
                        record=(T)_serializer.Deserialize(xml);
                        // An invalid tail must never turn a broken file into a successful load.
                        while (xml.Read()) { }
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    if (!_warned) AmeLog.Warn("[Startup] original reader for " + typeof(T).Name + " (" + ex.GetType().Name + ")");
                    _warned=true;
                    return Fallback(path, out record);
                }
            }
        }

        // Reverse patch targets. Their signatures must match the closed game
        // methods. No caller is redirected until the copy succeeds.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool LoadTitle(DataManager owner, ReadOnlyCollection<string> dirs, string subDir, string file, ref SortedDictionary<int,TitleData> rows)
            => throw new NotSupportedException();
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool LoadIcon(DataManager owner, ReadOnlyCollection<string> dirs, string subDir, string file, ref SortedDictionary<int,IconData> rows)
            => throw new NotSupportedException();
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool LoadFrame(DataManager owner, ReadOnlyCollection<string> dirs, string subDir, string file, ref SortedDictionary<int,FrameData> rows)
            => throw new NotSupportedException();
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool LoadPlate(DataManager owner, ReadOnlyCollection<string> dirs, string subDir, string file, ref SortedDictionary<int,PlateData> rows)
            => throw new NotSupportedException();
    }
}
