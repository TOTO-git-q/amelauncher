using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;
using System.Globalization;
using System.Threading;
using Ame.Packages;

namespace AmeLauncher
{
    internal sealed class DeviceProfile
    {
        [JsonKey("selector")] public string selector {get;set;}
        [JsonKey("panel")] public string panel {get;set;}
        [JsonKey("combination")] public string combination {get;set;}
        [JsonKey("baseValues")] public string baseValues {get;set;}
        [JsonKey("offsets")] public Calibration offsets {get;set;}
        internal bool Valid => Digest(selector) && Digest(panel) && Digest(combination) && Digest(baseValues)
            && offsets?.Valid==true;
        private static bool Digest(string s) => s!=null && s.Length==64 && s.All(Uri.IsHexDigit);
    }

    internal sealed class DeviceFile
    {
        [JsonKey("schema")] public int schema {get;set;}
        [JsonKey("items")] public List<DeviceProfile> items {get;set;}

        internal static DeviceFile Load(string path)
        {
            if (!File.Exists(path)) return new DeviceFile{schema=1,items=new List<DeviceProfile>()};
            var data=AmeJson.Bind<DeviceFile>(AmeJson.Parse(LocalStore.ReadText(path,65536)));
            if (data?.schema!=1 || data.items==null || data.items.Count>64 || data.items.Any(x=>x?.Valid!=true))
                throw new InvalidDataException("设备校准档案无效，原文件已保留");
            return data;
        }
    }

    internal sealed class DeviceMatch
    {
        internal string Status="unavailable",Panel,Selector,Combination,Base;
        internal int ControllerCount;
        internal bool HasEndpoint,DisableRotation;
        internal MonitorInfoDto Screen;
        internal Calibration Offsets;
        internal void Apply(AmeDisplay display)
        {
            if (DisableRotation)
            {
                display.Singularity=false;
                if (string.Equals(display.Pacer,"singularity",StringComparison.OrdinalIgnoreCase)) display.Pacer="waitable";
            }
            if (Screen!=null && Panel!=null)
            {
                display.TargetDisplay=Screen.DeviceName;
                display.MonitorIndex=Screen.Index;
            }
        }
    }

    // The display pin survives changes to DISPLAYn. Offsets require the
    // exact display mode, controller collection, input mapping, endpoint,
    // format and timing preferences. A setting edited later wins.
    internal static class DeviceProfiles
    {
        private static string FileName => PackagePaths.Under(LauncherPaths.DistRoot,"personal/devices.json");
        private static string Key(params object[] parts) => LocalStore.Hash(
            string.Join("|",parts.Select(x=>Convert.ToString(x,CultureInfo.InvariantCulture))));

        internal static DeviceMatch Match(AmeConfig cfg,TopologySnapshotDto host,DeviceFile profiles,
            Func<string,string> panelKey,string inputs,int count)
        {
            var d=cfg.Display;
            var m=new DeviceMatch {ControllerCount=count,HasEndpoint=host.Output?.Identity!=null};
            if (string.IsNullOrWhiteSpace(d.TargetDisplay) && d.MonitorIndex<=0) return m;
            m.Selector=Key("selector",d.TargetDisplay?.ToUpperInvariant(),d.MonitorIndex);
            var pinned=profiles.items.LastOrDefault(x=>x.selector==m.Selector)?.panel;
            if (pinned!=null)
            {
                var matches=host.Monitors.Where(x=>panelKey(x.DeviceName)==pinned).ToList();
                if (matches.Count!=1)
                {
                    m.Status="display-changed";
                    m.DisableRotation=true;
                    return m;
                }
                m.Screen=matches[0];
                m.Panel=pinned;
            }
            else
            {
                m.Screen=host.Monitors.FirstOrDefault(x=>!string.IsNullOrWhiteSpace(d.TargetDisplay)
                    ? string.Equals(x.DeviceName,d.TargetDisplay,StringComparison.OrdinalIgnoreCase)
                    : x.Index==d.MonitorIndex);
                if (m.Screen==null || (m.Panel=panelKey(m.Screen.DeviceName))==null)
                { m.Status="display-unknown"; return m; }
            }
            if (!m.HasEndpoint) { m.Status="audio-unknown"; return m; }
            if (inputs==null) { m.Status="controller-unknown"; return m; }

            var screen=m.Screen;
            var output=host.Output;
            m.Combination=Key("device-1",m.Panel,screen.Width,screen.Height,screen.Orientation,screen.Hz,
                output.Identity,output.sampleRate,output.channels,output.MinimumPeriodUs,cfg.Audio.SessionFormat(host),
                cfg.Audio.BufferMs,inputs,cfg.Pulse.PolarTouch,LocalStore.Hash(ConfigStore.ToJson(cfg.Pulse.CustomRules)),
                d.Pacer,d.Singularity,d.SingularityTearing,d.ExoskeletonV6);
            var defaults=cfg.Timing;
            m.Base=Key("base",defaults.AdjustOffsetFrames,defaults.JudgeOffsetFrames,defaults.TouchOffsetMs);
            var saved=profiles.items.LastOrDefault(x=>x.combination==m.Combination);
            if (saved==null) m.Status="new";
            else if (saved.baseValues!=m.Base) m.Status="settings-changed";
            else { m.Offsets=saved.offsets; m.Status="matched"; }
            return m;
        }

        private static DeviceMatch Probe(AmeConfig cfg,TopologySnapshotDto host,DeviceFile profiles)
        {
            string inputs=DeviceInventory.Controllers(cfg.Pulse,out int count);
            return Match(cfg,host,profiles,DeviceInventory.Panel,inputs,count);
        }

        internal static string Session(AmeConfig cfg,TopologySnapshotDto host)
        {
            try
            {
                var profiles=DeviceFile.Load(FileName);
                if (profiles.items.Count==0) return "";
                var result=Probe(cfg,host,profiles);
                string data=result.Offsets==null ? "" : new JavaScriptSerializer().Serialize(result.Offsets);
                result.Apply(cfg.Display);
                return data;
            }
            catch (Exception) { return ""; } // Damaged optional file never blocks play.
        }

        private static float Offset(string text) => float.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,
            out float n) ? n : throw new ArgumentException("偏移量需要数字");

        internal static object Run(string[] args)
        {
            if (args.Length<2 || !(args[1]=="status" && args.Length==2 ||
                args[1]=="capture" && (args.Length==2 || args.Length==5) || args[1]=="forget" && args.Length==2))
                throw new ArgumentException("--devices status | capture [adjustFrames judgeFrames touchMs] | forget");
            using var locker=new Mutex(false,@"Local\AmeCalibration."+LocalStore.Hash(LauncherPaths.DistRoot.ToUpperInvariant()));
            bool locked;
            try { locked=locker.WaitOne(3000); } catch (AbandonedMutexException) { locked=true; }
            if (!locked) throw new IOException("设备档案正在写入");
            try
            {
                var cfg=ConfigStore.LoadChecked(LauncherPaths.ConfigPath);
                var host=TopologyProbe.ProbeForPlay();
                var profiles=DeviceFile.Load(FileName);
                var match=Probe(cfg,host,profiles);
                if (args[1]!="status")
                {
                    if (match.Status=="display-changed" && args[1]=="capture")
                        match=Probe(cfg,host,new DeviceFile{schema=1,items=new List<DeviceProfile>()});
                    if (match.Combination==null) throw new InvalidDataException("设备身份不完整，已保留原有校准");
                    profiles.items.RemoveAll(x=>x.combination==match.Combination);
                    if (args[1]=="capture")
                    {
                        var offset=args.Length==5 ? new Calibration{adjust=Offset(args[2]),judge=Offset(args[3]),touch=Offset(args[4])}
                            : new Calibration{adjust=cfg.Timing.AdjustOffsetFrames,judge=cfg.Timing.JudgeOffsetFrames,
                                touch=cfg.Timing.TouchOffsetMs};
                        if (!offset.Valid) throw new InvalidDataException("校准范围为 ±12 帧和 ±200 毫秒");
                        if (profiles.items.Count>=64) throw new InvalidDataException("校准档案已满");
                        profiles.items.Add(new DeviceProfile{selector=match.Selector,panel=match.Panel,
                            combination=match.Combination,baseValues=match.Base,offsets=offset});
                    }
                    LocalStore.DirectoryFor("personal");
                    LocalStore.Text(FileName,new JavaScriptSerializer().Serialize(profiles),true);
                    match=Probe(cfg,host,DeviceFile.Load(FileName));
                }
                return new {status=match.Status,profiles=profiles.items.Count,screen=match.Screen?.Index,
                    hz=match.Screen?.Hz,mode=cfg.Audio.SessionFormat(host),audio=match.HasEndpoint,
                    inputCollections=match.ControllerCount,offsets=match.Offsets,rotateBlocked=match.DisableRotation};
            }
            finally { locker.ReleaseMutex(); }
        }
    }
}
