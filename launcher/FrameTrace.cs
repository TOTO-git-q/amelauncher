using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Threading;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace AmeLauncher
{
    // Read one bounded window of the kernel's numeric event stream. No source
    // path or pid can be supplied by the caller. Read twice across a barrier:
    // a wrapped or in-progress slot is an explicit gap, never a mixed event.
    internal static class FrameTrace
    {
        private const int Header=64, Width=48, Capacity=65536;
        private const long MaxId=9007199254740991L;
        // An opaque continuity token scoped to this stdio reader. A new
        // process or ring origin invalidates cursors even when IDs overlap.
        private static long _origin;
        private static int _pid;
        private static string _stream;

        private static string Continuity(int pid,long start)
        {
            if (_origin!=start || _pid!=pid)
            {
                _origin=start;
                _pid=pid;
                _stream=Guid.NewGuid().ToString("N");
            }
            return _stream;
        }

        internal static object Tool() => new {
            name="frame_trace",
            description="Read the latest AME timing events, or a window after/before an exclusive sequence number around an event, or the most recent update/submission at least slowUs long. Times in microseconds since kernel trace start. Missing samples are unknown. No input contents.",
            inputSchema=new {type="object",properties=new {
                after=new {type="integer",minimum=0,maximum=MaxId},
                before=new {type="integer",minimum=1,maximum=MaxId},
                around=new {type="integer",minimum=1,maximum=MaxId},
                slowUs=new {type="integer",minimum=1000,maximum=10000000},
                limit=new {type="integer",minimum=1,maximum=48}
            },additionalProperties=false},
            annotations=new {readOnlyHint=true,destructiveHint=false,openWorldHint=false}
        };

        private static long Number(Map args, string key,long fallback)
        {
            if (!args.TryGetValue(key,out var x)) return fallback;
            if (!(x is int || x is long)) throw new ArgumentException();
            long n=Convert.ToInt64(x);
            if (n<(key=="after"?0:1) || n>MaxId) throw new ArgumentException();
            return n;
        }

        internal static object Read(int pid,Map args)
        {
            long after=Number(args,"after",-1), before=Number(args,"before",-1),
                around=Number(args,"around",-1), limit=Number(args,"limit",24);
            long slow=Number(args,"slowUs",-1);
            if (slow!=-1 && (slow<1000 || slow>10000000)) throw new ArgumentException();
            int modes=(after>=0?1:0)+(before>=0?1:0)+(around>=0?1:0)+(slow>=0?1:0);
            if (limit>48 || modes>1 || args.Count!=modes+(args.ContainsKey("limit")?1:0))
                throw new ArgumentException();
            if (pid<=0) return new {available=false,reason="no_live_game"};
            try
            {
                using var map=MemoryMappedFile.OpenExisting(@"Local\AmeFrames."+pid,MemoryMappedFileRights.Read);
                using var view=map.CreateViewAccessor(0, Header+Capacity*Width, MemoryMappedFileAccess.Read);
                if (view.ReadUInt32(0)!=0x31454D41 || view.ReadInt32(4)!=1 ||
                    view.ReadInt32(8)!=Width || view.ReadInt32(12)!=Capacity || view.ReadInt32(40)!=pid)
                    return new {available=false,reason="layout"};
                long hz=view.ReadInt64(16), end=view.ReadInt64(24), lost=view.ReadInt64(32), start=view.ReadInt64(48);
                if (hz<1000 || hz>10000000000L || end<0 || end>MaxId || start<=0 || lost<0)
                    return new {available=false,reason="header"};
                string streamKey=Continuity(pid,start);
                long first=Math.Max(1,end-Capacity+1);
                if (slow>0)
                {
                    for (long id=end;id>=first;--id)
                    {
                        long pos=Header+((id-1)&(Capacity-1))*Width;
                        if (view.ReadInt64(pos)!=id) continue;
                        Thread.MemoryBarrier();
                        int kind=view.ReadInt32(pos+24);
                        uint interval=view.ReadUInt32(pos+32);
                        Thread.MemoryBarrier();
                        if ((kind==1 || kind==5 || kind==10) && interval>=slow && view.ReadInt64(pos)==id)
                        { around=id;break; }
                    }
                    if (around<0) return new {available=true,streamKey,first,latest=end,lost,match=(long?)null,events=new object[0]};
                }
                long from=after>=0 ? after+1 : around>=0 ? Math.Max(1,around-limit/2) :
                    Math.Max(1,Math.Min(end+1,before>=0 ? before : end+1)-limit);
                long to=Math.Min(end,Math.Min(before>=0 ? before-1 : end,Math.Max(first,from)+limit-1));
                long overwritten=Math.Max(0,first-from);
                from=Math.Max(first,from);
                int gaps=0;
                var events=new List<object>((int)limit);
                for (long id=from;id<=to;++id)
                {
                    long pos=Header+((id-1)&(Capacity-1))*Width;
                    if (view.ReadInt64(pos)!=id) { ++gaps; continue; }
                    Thread.MemoryBarrier();
                    long stamp=view.ReadInt64(pos+8), related=view.ReadInt64(pos+16);
                    uint kind=view.ReadUInt32(pos+24), a=view.ReadUInt32(pos+28), b=view.ReadUInt32(pos+32),
                        c=view.ReadUInt32(pos+36),d=view.ReadUInt32(pos+40),e=view.ReadUInt32(pos+44);
                    Thread.MemoryBarrier();
                    if (view.ReadInt64(pos)!=id || stamp<start || (stamp-start)/hz>366L*86400)
                    { ++gaps; continue; }
                    long? linked=related>=start && (related-start)/hz<=366L*86400 ?
                        (long?)Micros(related-start,hz) : null;
                    var row=Decode(id,Micros(stamp-start,hz),linked,kind,a,b,c,d,e);
                    if (row!=null) events.Add(row); else ++gaps;
                }
                return new {available=true,streamKey,first,latest=end,lost,from,to,overwritten,gaps,match=around<0?(long?)null:around,events};
            }
            catch (IOException) { return new {available=false,reason="no_trace"}; }
            catch (UnauthorizedAccessException) { return new {available=false,reason="access"}; }
            catch (ArgumentException) { return new {available=false,reason="layout"}; }
        }

        private static long Micros(long ticks,long hz) => ticks/hz*1000000+(ticks%hz)*1000000/hz;
        private static uint? Known(uint value) => value == uint.MaxValue ? (uint?)null : value;
        private static object Decode(long id,long tUs,long? link,uint kind,uint a,uint b,uint c,uint d,uint e)
        {
            switch (kind)
            {
                case 1: return new {id,tUs,kind="update",index=a,intervalUs=b,handlerUs=c,foreground=d==1};
                case 2: return new {id,tUs,kind="visit",visit=a,page=b,ready=c==1,setupUs=d};
                case 3: return new {id,tUs,kind="song",stage=a};
                case 4: return new {id,tUs,kind="cleanup",stage=a,elapsedUs=b};
                case 5: return new {id,tUs,kind="unity",frame=a,intervalUs=b,page=c};
                case 6 when d==4: return new {id,tUs,kind="music",unityFrame=a,playedUs=unchecked((int)b),syncedUs=c==uint.MaxValue ? (int?)null : unchecked((int)c)};
                case 6: return new {id,tUs,kind="motion",unityFrame=a,chartUs=unchecked((int)b),drawUs=unchecked((int)c),mode=d};
                case 7: return new {id,tUs,kind="work",job=a,elapsedUs=b,collections=c,count=d};
                case 8: return new {id,tUs,kind="memory",availableMiB=Known(a),commitMiB=Known(b),
                    workingMiB=Known(c),privateMiB=Known(d),faults=Known(e)};
                case 10:return new {id,tUs,kind="present",frame=a,startUs=link,intervalUs=b,producerUs=c,
                    submitted=(d&1)!=0,portal=(d&2)!=0,immediate=(d&4)!=0,periodUs=e};
                case 11:return new {id,tUs,kind="gpu",frame=a,rotationUs=b};
                case 12:return new {id,tUs,kind="refresh",frame=a,syncUs=link,presents=b,refreshes=c,intervalUs=d,status=e};
                case 13:return new {id,tUs,kind="rotate",frame=a,startUs=link,recordUs=b,waitUs=c,callUs=d,valid=e==1};
                case 14:return new {id,tUs,kind="cpu",intervalUs=a,mainThreadUs=b};
                case 15:return new {id,tUs,kind="deadline",frame=a,previousUs=link,ageUs=b,scanLine=c,status=d,queryUs=e};
                case 16:return new {id,tUs,kind="portal_parts",frame=a,vblankStartUs=link,
                    flushUs=b,vblankUs=Known(c),previousPostUs=d,previousTailUs=e};
                case 20:return new {id,tUs,kind="audio",sampleUs=link,stream=a,positionUs=((long)c<<32)|b,frames=d};
                case 21:return new {id,tUs,kind="audio_unavailable",stream=a,status=b};
                case 22:return new {id,tUs,kind="audio_empty",stream=a,lastWriteUs=link,emptyPolls=b};
                case 30:return new {id,tUs,kind="report",buttonDown=(a&1)!=0,buttonUp=(a&2)!=0,touchDown=(a&4)!=0,touchUp=(a&8)!=0};
                case 31:case 32:return new {id,tUs,kind=kind==31?"button":"touch",reportUs=link,sampleWaitUs=a};
                case 34:return new {id,tUs,kind="hid_counter",reports=a};
                case 33:return new {id,tUs,kind="report_gap",previousUs=link,intervalUs=a};
                default:return null;
            }
        }
    }
}
