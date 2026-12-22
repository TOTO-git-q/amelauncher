using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace AmeLauncher
{
    // Explicit --mcp mode only. The caller owns the two pipes. No HTTP service,
    // desktop, controller, saved credentials, arbitrary log or input operations.
    internal static class McpDiagnostics
    {
        private const string Uri="ame://status";
        private static readonly JavaScriptSerializer Json=new JavaScriptSerializer { MaxJsonLength=16384, RecursionLimit=16 };
        private static readonly string[] Fields={
            "local","mounted","charts","jackets","looseFiles","song","movie","surfaces","matched","size",
            "offered","enabled","selected","computed","reused","complete","ticks","p50Us","p95Us","p99Us",
            "maxUs","gc","present","over25","over50","failed","portal","hidTicks","buttonTicks","touchTicks",
            "focusChecks","background","writes","writeFailures","emptyPolls","reports","gaps8","gaps16","slowScans",
            "frontTicks","frontLate","backTicks","backLate","longestLate","difficulty","category","index","step","section","state","player","entered",
            "sequence","samples","pairs","gaps","multi","stale","lag","lead",
            "resets","rawMeanUs","drawMeanUs","rawP95Us","drawP95Us","maxAdjustUs","heads","touchDraws","stars","adjusted","unmatched",
            "separated","handoff","audioFrames","buttonBatches","touchBatches","buttonMeanUs","touchMeanUs",
            "hidAgeUs","audioAgeUs","submitAgeUs","refreshAgeUs",
            "inputOver16","inputOver33","hidAdded","hidRemoved","audioLost","audioRecovered","audioActive","audioErrors",
            "audioLostTotal","audioRecoveredTotal",
            "dxValid","dxStale","dxBreaks","dxFrames","dxRefreshes","dxLag","dxLead","fallbacks","recoveries",
            "active","native","legacy","blocked"
        };
        private static readonly string[] CollectionFields={"activeGc","releaseGc","totalGc"};
        private static readonly string[] PageFields={"ready","retired","active","page","live","current","sessionNo","round","setupUs"};
        private static readonly string[] MemoryFields={"unloadUs","completed","merged","monoReserved","unityReserved","commitAvailable","afterSong",
            "managed","unity","driver","private","working","available","vram","videoBudget","coverBytes","coverBudget",
            "coverPins","coverItems","coverHits","coverEvicted","coverDecoded","bundleWarm","readAheadHits"
        };
        private static readonly Regex Numbers=new Regex(@"(?:^| )([a-zA-Z]\w{0,24})=(\d{1,12})\b");
        private static readonly Regex Stage=new Regex(@"^\[Flow\] ([A-Za-z]{1,48}Proces[s]?)$");

        private static readonly Regex ScreenName=new Regex(@" screen=([A-Za-z]{1,48}Proces[s]?)$");

        // AddProcess schedules both screens and background work. Only the
        // instance that published a ready screen can withdraw it. Older
        // runtimes with no visit names still expose their last scheduled task.
        private static void ConsumeVisit(Map state,string line)
        {
            var visit=Values(line,PageFields);
            state["visit"]=visit;
            if (visit.TryGetValue("ready",out var id))
            {
                var name=ScreenName.Match(line);
                if (name.Success && (!state.TryGetValue("screenId",out var active) || (long)id>(long)active))
                {
                    state["screenId"]=id;
                    state["phase"]=name.Groups[1].Value;
                    state["page"]=visit;
                }
            }
            else if (visit.TryGetValue("retired",out var retired) &&
                     state.TryGetValue("screenId",out var current) && current.Equals(retired))
            {
                state.Remove("page");
                state.Remove("phase");
            }
        }

        private static Map Values(string line,string[] fields=null)
        {
            var values=new Map();
            foreach(Match m in Numbers.Matches(line))
                if (Array.IndexOf(fields??Fields,m.Groups[1].Value)>=0 && long.TryParse(m.Groups[2].Value,out long n))
                    values[m.Groups[1].Value]=n;
            return values;
        }

        private static readonly string[] NodeFields={"node","visit","side","role","parent","active","alpha","width","height","layer","owner"};
        private static void Theme(Map state,string line)
        {
            // Accept numeric, bounded selectors only. Names or arbitrary
            // hierarchy paths could refer to a player or chart.
            if (line.StartsWith("[Theme] source=",StringComparison.Ordinal))
                state["theme"]=Values(line,new[]{"source","roles","surfaces","inspect"});
            else if (line.StartsWith("[Theme] visit=",StringComparison.Ordinal))
                state["palette"]=Values(line,new[]{"visit","painted"});
            else if (line.StartsWith("[Theme] attached=",StringComparison.Ordinal))
            {
                state["layout"]=Values(line,new[]{"attached","source","mounted","images","fonts"});
                state["anchors"]=new Map();
            }
            else if (state.TryGetValue("layout",out var layout) && layout is Map info &&
                     info.TryGetValue("attached",out var visit))
            {
                if (line.StartsWith("[Theme] detached=",StringComparison.Ordinal))
                {
                    if (Values(line,new[]{"detached"}).TryGetValue("detached",out var end) && visit.Equals(end))
                    { state.Remove("layout"); state.Remove("anchors"); }
                }
                else if (line.StartsWith("[Theme] node=",StringComparison.Ordinal))
                {
                    var data=Values(line,NodeFields);
                    if (data.TryGetValue("visit",out var id) && visit.Equals(id) &&
                        data.TryGetValue("side",out var side) && (long)side<2 &&
                        data.TryGetValue("role",out var role) && (long)role>0 && (long)role<=6)
                        ((Map)state["anchors"])[side+"."+role]=data;
                }
            }
        }

        private static void Consume(Map state,string line)
        {
            // Accept only records issued by the runtime logger, never arbitrary
            // text from the chart, a server, an exception or a plugin.
            if (line.Length<23 || line.Length>1024 || line[0]!='[' ||
                (line.IndexOf("] [INFO] ",StringComparison.Ordinal)!=13 &&
                 line.IndexOf("] [WARN] ",StringComparison.Ordinal)!=13)) return;
            string s=line.Substring(22);
            var stage=Stage.Match(s);
            if (stage.Success)
            {
                state["lastProcess"]=stage.Groups[1].Value;
                if (!state.ContainsKey("screenId")) state["phase"]=stage.Groups[1].Value;
                if (stage.Groups[1].Value=="MusicSelectProcess") state.Remove("selection");
                if (stage.Groups[1].Value=="TrackStartProcess")
                    foreach(string key in new[]{"intro","play","result","track","timing","entry","active","pipeline","focus","motion","opening","remainder","collections"}) state.Remove(key);
            }
            else if (s.StartsWith("[Theme] ",StringComparison.Ordinal)) Theme(state,s);
            else if (s.StartsWith("[Effects] checked=",StringComparison.Ordinal)) state["effects"]=Values(s,new[]{"checked","fallback","skipped"});
            else if (s.StartsWith("[ModHost] state active=",StringComparison.Ordinal)) state["mods"]=Values(s);
            else if (s.StartsWith("[Startup] first title accepted Start",StringComparison.Ordinal)) state["directEntry"]=true;
            else if (s.StartsWith("[Startup] slide samples ",StringComparison.Ordinal)) state["slides"]=Values(s);
            else if (s.StartsWith("[Library] selection local=",StringComparison.Ordinal)) state["library"]=Values(s);
            else if (s.StartsWith("[Artwork] mounted jackets=",StringComparison.Ordinal)) state["jackets"]=Values(s);
            else if (s.StartsWith("[Artwork] song=",StringComparison.Ordinal))
            {
                var track=Values(s);
                track["background"]=s.Contains(" background=jacket ")?"jacket":s.Contains(" background=video")?"video":"unavailable";
                state["track"]=track;
            }
            else if (s.StartsWith("[Visit] ready=",StringComparison.Ordinal) ||
                     s.StartsWith("[Visit] retired=",StringComparison.Ordinal)) ConsumeVisit(state,s);
            else if (s.StartsWith("[Memory] sample ",StringComparison.Ordinal) ||
                     s.StartsWith("[Memory] unloadUs=",StringComparison.Ordinal))
            {
                var memory=Values(s,MemoryFields);
                if (memory.TryGetValue("private",out var bytes)) { memory["privateBytes"]=bytes; memory.Remove("private"); }
                foreach(string domain in new[]{"managed","unity","driver","privateBytes","working","available","vram","videoBudget"})
                    if (!memory.ContainsKey(domain)) memory[domain]=null;
                state["memory"]=memory;
            }
            else if (s.StartsWith("[Timing] opening ",StringComparison.Ordinal)) state["opening"]=Values(s);
            else if (s.StartsWith("[Timing] remainder ",StringComparison.Ordinal)) state["remainder"]=Values(s);
            else if (s.StartsWith("[Timing] collections ",StringComparison.Ordinal)) state["collections"]=Values(s,CollectionFields);
            else if (s.StartsWith("[Timing] game ",StringComparison.Ordinal)) state["timing"]=Values(s);
            else if (s.StartsWith("[Timing] active ",StringComparison.Ordinal)) state["active"]=Values(s);
            else if (s.StartsWith("[Timing] entry ",StringComparison.Ordinal)) state["entry"]=Values(s);
            else if (s.StartsWith("[Timing] pipeline ",StringComparison.Ordinal)) state["pipeline"]=Values(s);
            else if (s.StartsWith("[Timing] focus ",StringComparison.Ordinal)) state["focus"]=Values(s);
            else if (s.StartsWith("[Probe] ",StringComparison.Ordinal))
                foreach(string key in new[]{"modes","selection","intro","play","result","motion"})
                    if (s.StartsWith("[Probe] "+key+" ",StringComparison.Ordinal))
                    {
                        var record=Values(s);
                        if (key=="modes" && record.TryGetValue("player", out var player))
                        {
                            state["modes"+player]=record;
                            if (record.TryGetValue("entered",out var entered) && (long)entered==0) continue;
                        }
                        state[key]=record;
                    }
        }

        // MCP reads are sequential. Revalidate the image path on *every*
        // query, but only enumerate processes when ownership may have changed.
        private static int _observed;
        private static int OwnedPid()
        {
            if (_observed>0 && DirectPlay.IsOurGame(_observed)) return _observed;
            int pid=0;
            foreach(var p in Process.GetProcessesByName("Sinmai"))
                using (p)
                {
                    try { if (DirectPlay.IsOurGame(p.Id)) pid=p.Id; }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
            _observed=pid;
            return pid;
        }

        // Optional native counters are produced once per 300 frames. A
        // different session's file must never be paired with the current song.
        private static void ReadCadence(Map state,int logged)
        {
            using var file=new FileStream(Path.Combine(LauncherPaths.LogsDir,"ame_kernel.log"),
                FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            int size=(int)Math.Min(32768L,file.Length);
            file.Seek(-size,SeekOrigin.End);
            var buffer=new byte[size];
            int read=0,count;
            while (read<size && (count=file.Read(buffer,read,size-read))>0) read+=count;
            var lines=Encoding.ASCII.GetString(buffer,0,read).Split('\n');
            var prefix="[Cadence] pid="+logged+" ";
            for (int i=lines.Length-2;i>=0;i--)
            {
                var row=lines[i];
                if (row.Length>320 || row.IndexOf(prefix,StringComparison.Ordinal)<0) continue;
                var start=Regex.Match(row,@"^\[\d+\.\d+\]\[T:\d+\] ");
                if (!start.Success || !row.Substring(start.Length).StartsWith(prefix,StringComparison.Ordinal)) continue;
                var values=Values(row);
                if (values.ContainsKey("sequence") && values.ContainsKey("samples")) state["cadence"]=values;
                return;
            }
        }

        private static Map Status()
        {
            int pid=OwnedPid();
            var status=new Map {
                ["running"]=pid!=0, ["session"]=pid==0?"none":"starting",
                ["configured"]=File.Exists(LauncherPaths.ConfigPath),
                ["runtimePresent"]=File.Exists(Path.Combine(LauncherPaths.RuntimeDir,"AmeRuntime.dll")) &&
                    File.Exists(Path.Combine(LauncherPaths.RuntimeDir,"Ame.Api.dll")) &&
                    File.Exists(Path.Combine(LauncherPaths.RuntimeDir,"ame_kernel.dll"))
            };
            try
            {
                using var file=new FileStream(Path.Combine(LauncherPaths.LogsDir,"ame_runtime.log"),
                    FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                var header=new byte[128];
                var first=Encoding.UTF8.GetString(header,0,file.Read(header,0,header.Length));
                var match=Regex.Match(first,@"^\[[\d:. -]+\] \[INFO\] AmeRuntime initialized \(PID=(\d+)\)\r?\n");
                if (!match.Success || !int.TryParse(match.Groups[1].Value,out int logged) || (pid!=0 && logged!=pid))
                    return status;
                status["session"]=pid==0?"previous":"live";
                int length=(int)Math.Min(256*1024L,file.Length);
                file.Seek(-length,SeekOrigin.End);
                var buffer=new byte[length];
                int read=0,count;
                while (read<length && (count=file.Read(buffer,read,length-read))>0) read+=count;
                var records=Encoding.UTF8.GetString(buffer,0,read).Split('\n');
                for (int i=0;i+1<records.Length;i++) Consume(status,records[i].TrimEnd('\r'));
                ReadCadence(status,logged);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return status;
        }

        private static object Tool(string name,string description) => new {
            name,description,inputSchema=new {type="object", properties=new {},additionalProperties=false},
            annotations=new {readOnlyHint=true,destructiveHint=false,openWorldHint=false}
        };

        private static object Reply(object id,object result) => new {jsonrpc="2.0",id,result};
        private static object Error(object id,int code,string message) => new {jsonrpc="2.0",id,error=new {code,message}};
        private static object Dispatch(string line)
        {
            Map req;
            try { req=Json.DeserializeObject(line) as Map; }
            catch(Exception) { return Error(null,-32700,"Parse error"); }
            if (req==null || !req.TryGetValue("jsonrpc",out var v) || v as string!="2.0" ||
                !req.TryGetValue("method",out var method) || !(method is string)) return Error(null,-32600,"Invalid request");
            if (!req.TryGetValue("id",out var id)) return null;
            if (!(id is string || id is int || id is long)) return Error(null,-32600,"Invalid id");
            var p=new Map();
            if (req.TryGetValue("params",out var raw) && (p=raw as Map)==null) return Error(id,-32602,"Invalid params");
            switch((string)method)
            {
                case "initialize":
                    string version=p.TryGetValue("protocolVersion",out var versionValue)?versionValue as string:null;
                    if (version!="2025-03-26" && version!="2024-11-05" && version!="2025-11-25") version="2025-06-18";
                    return Reply(id,new {protocolVersion=version,capabilities=new {tools=new {},resources=new {}},
                        serverInfo=new {name="AmeLauncher",version=AppInfo.Release+" "+AppInfo.Built}});
                case "ping": return Reply(id,new {});
                case "tools/list": return Reply(id,new {tools=new[] {
                    Tool("launcher_status","Read local readiness and current or previous play session."),
                    Tool("game_status","Read game phase, mod counts, jacket bindings, theme anchors, chart counts and timing counters."),
                    FrameTrace.Tool() }});
                case "tools/call":
                    if (!p.TryGetValue("name",out var name) || !(name is string n)) return Error(id,-32602,"Invalid name");
                    Map input=new Map();
                    if (p.TryGetValue("arguments",out var args) && (input=args as Map)==null) return Error(id,-32602,"Invalid arguments");
                    try
                    {
                        object status;
                        if (n=="frame_trace") status=FrameTrace.Read(OwnedPid(),input);
                        else if ((n=="game_status" || n=="launcher_status") && input.Count==0) status=Status();
                        else return Error(id,-32602,"Unknown status query");
                        return Reply(id,new {content=new[] {new {type="text",text=Json.Serialize(status)}},isError=false});
                    }
                    catch (ArgumentException) { return Error(id,-32602,"Invalid window"); }
                    catch (Exception) { return Error(id,-32603,"Status unavailable"); }
                case "resources/list": return Reply(id,new {resources=new[] {new {uri=Uri,name="status",mimeType="application/json"}}});
                case "resources/templates/list": return Reply(id,new {resourceTemplates=new object[0]});
                case "resources/read":
                    if (!p.TryGetValue("uri",out var uri) || uri as string!=Uri) return Error(id,-32002,"Unknown resource");
                    return Reply(id,new {contents=new[] {new {uri=Uri,mimeType="application/json",text=Json.Serialize(Status())}}});
                default: return Error(id,-32601,"Method not found");
            }
        }

        internal static void Run()
        {
            try
            {
                using var input=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8);
                using var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)) {AutoFlush=true,NewLine="\n"};
                var line=new StringBuilder();
                for (int c;(c=input.Read())>=0;)
                {
                    if (c!='\n') { if(line.Length<=Json.MaxJsonLength) line.Append((char)c); continue; }
                    object response;
                    try { response=line.Length>Json.MaxJsonLength ? Error(null,-32600,"Request too large") : Dispatch(line.ToString()); }
                    catch (Exception) { response=Error(null,-32603,"Status unavailable"); }
                    line.Clear();
                    if (response!=null) output.WriteLine(Json.Serialize(response));
                }
            }
            catch (IOException) { /* The MCP client closed its pipe. */ }
        }
    }
}
