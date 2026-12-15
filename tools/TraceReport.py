"""AME performance analysis of local, numeric frame_trace records.
No screen captures, user input values, account data, connections or game APIs.
"""
import argparse
import json
import statistics
import sys
from collections import Counter
from pathlib import Path


def series(data):
    streak=longest=late=0
    for x in data:
        if x is None:
            streak=0
            continue
        streak=streak+1 if x>25000 else 0
        late+=int(streak>0)
        longest=max(longest,streak)
    a=sorted(x for x in data if x is not None)
    def q(v):
        return a[(len(a)*v+99)//100-1] if a else None
    return dict(n=len(a),p50=q(50),p95=q(95),p99=q(99),maximum=q(100),
                over25ms=late if a else None,longestLate=longest if a else None)


def audio_bands(rows):
    # Clock reset, restart and timestamp holes always start separate estimates.
    bands=[]
    last=None
    for r in rows:
        if r["kind"]=="audio_unavailable":
            last=None
        if r["kind"]!="audio" or r.get("sampleUs") is None:continue
        t,p,s=r["sampleUs"],r["positionUs"],r["stream"]
        if last is None or s!=last[2] or not 0<t-last[0]<1500000 or p<last[1]:
            bands.append([])
        bands[-1].append((t,p))
        last=(t,p,s)
    out=[]
    for points in bands:
        n=len(points)
        dt=points[-1][0]-points[0][0]
        if dt<=0 or n<3:continue
        residual=[p-t for t,p in points]
        mid=statistics.mean(t for t,p in points)
        ppm=1000000*sum((t-mid)*(p-t) for t,p in points)/sum((t-mid)**2 for t,p in points)
        out.append(dict(samples=n,durationUs=dt,clockDeltaUs=residual[-1]-residual[0],
                        rangeUs=max(residual)-min(residual),slopePpm=round(ppm,2) if dt>=10**7 else None))
    return out


def pacing(samples,hz):
    # The game rates and the 25 ms historical reporting threshold need not
    # match. Keep a rate-relative series as well, including early updates.
    target=10**6/hz
    error=[]
    pairs=[]
    late=0
    run=longest=0
    half=half_count=longest_half=0
    prior=None
    for interval in samples:
        if interval is None or interval<=0:
            prior=None
            run=half=0
            continue
        error.append(round(abs(interval-target)))
        if prior is not None:pairs.append(abs(interval-prior))
        prior=interval
        run=run+1 if interval>target*1.25 else 0
        longest=max(run,longest)
        late+=int(run>0)
        half=half+1 if target*1.8<=interval<=target*2.2 else 0
        half_count+=int(half>0)
        longest_half=max(half,longest_half)
    return dict(n=len(error),over125Percent=late if error else None,longestRun=longest if error else None,
                targetError=series(error),adjacentChange=series(pairs),
                halfRate=dict(targetHz=hz,within10pctOfDouble=half_count,longestConsecutive=longest_half,
                              risk=longest_half>=8 if len(error)>=8 else None))


def outside(rows,songs):
    # A process ending late does not imply the next screen is closed.
    # Only report the phase sampled on the Unity tick itself. Do not double
    # count overlapping activation, async unload or Present as update time.
    epochs={}
    intervals=[]
    periods=[]
    for r in rows:
        if r['kind']=='unity' and r['intervalUs']>0:
            t=r["tUs"]
            if any(s["startUs"]<=t<s["startUs"]+s["durationUs"] for s in songs):
                continue
            key=str(r.get('page','unknown'))
            epochs.setdefault(key,[]).append(r['intervalUs'])
            intervals.append(r['intervalUs'])
            periods.append((r['intervalUs'],r['id'],r))
    notes=[r for r in rows if r['kind'] in ('cleanup','visit','song','work')]
    def detail(tick):
        start=tick['tUs']-tick['intervalUs']
        relevant=[n for n in notes if start<=n['tUs']<=tick['tUs']]
        return dict(event=tick['id'],tUs=tick['tUs'],intervalUs=tick['intervalUs'],page=tick.get('page'),
                    markers=[n['id'] for n in relevant[:24]],more=max(0,len(relevant)-24))
    return dict(all=series(intervals),byObservedPhase={k:series(v) for k,v in epochs.items()},
                worst=[detail(r) for ms,_,r in sorted(periods,reverse=True)[:18] if ms>25000])


def motion_clock(rows,hz):
    """Compare rates, never the absolute phase of a chart and a sound card."""
    from bisect import bisect_left
    notes=[x for x in rows if x["kind"]=="motion"]
    if not notes:return None
    raw=[]
    visual=[]
    anchors=[]
    prior=None
    epoch=0
    holds=0
    jumps=0
    for x in notes:
        c=x["chartUs"]
        if c<=0:
            prior=None
            continue
        if prior:
            delta=c-prior["chartUs"]
            if not delta:
                holds+=1
                epoch+=1
            elif delta<0 or abs(delta-(x["tUs"]-prior["tUs"]))>100000:
                jumps+=1
                epoch+=1
            else:
                raw.append(delta)
                visual.append(x["drawUs"]-prior["drawUs"])
        prior=x
        anchors.append((x["tUs"],c,epoch))
    ts=[a[0] for a in anchors]
    segments=[]
    last=None
    for x in rows:
        if x["kind"]=="audio_unavailable":last=None
        if x["kind"]!="audio" or x.get("sampleUs") is None:continue
        t=x["sampleUs"]
        idx=bisect_left(ts,t)
        if idx<1 or idx>=len(anchors):continue
        a,b=anchors[idx-1],anchors[idx]
        if a[2]!=b[2] or not 0<b[0]-a[0]<=60000:continue
        chart=a[1]+(b[1]-a[1])*(t-a[0])/(b[0]-a[0])
        if (last is None or x["stream"]!=last[0] or a[2]!=last[1] or
                not 0<t-last[2]<1500000 or x["positionUs"]<last[3]):
            segments.append([])
        segments[-1].append((t,x["positionUs"]-chart))
        last=(x["stream"],a[2],t,x["positionUs"])
    estimates=[]
    for seg in segments:
        duration=seg[-1][0]-seg[0][0]
        if duration<10**7 or len(seg)<8:continue
        opening=[d for t,d in seg if t-seg[0][0]<=2*10**6]
        ending=[d for t,d in seg if seg[-1][0]-t<=2*10**6]
        change=round(statistics.median(ending)-statistics.median(opening))
        estimates.append(dict(samples=len(seg),durationUs=duration,deviceMinusChartDeltaUs=change))
    return dict(n=len(notes),advancing=len(raw),held=holds,discontinuities=jumps,
                modeCounts=dict(Counter(str(x["mode"]) for x in notes)),
                chartSteps=pacing(raw,hz),visualSteps=pacing(visual,hz),
                absoluteCorrection=series([abs(x["chartUs"]-x["drawUs"]) for x in notes]),
                deviceVsChart=estimates or None)


def headroom(rows):
    samples=[r for r in rows if r["kind"]=="memory"]
    if not samples:return None
    def metric(key,measure):
        values=[r[key] for r in samples if r.get(key) is not None]
        return measure(values) if values else None
    # These are samples on the device service worker. No profiler, OS
    # counter or memory walk occurs in the input or presentation loop.
    return dict(n=len(samples),availableMinMiB=metric("availableMiB",min),
                commitMinMiB=metric("commitMiB",min),workingMinMiB=metric("workingMiB",min),
                workingMaxMiB=metric("workingMiB",max),privateMaxMiB=metric("privateMiB",max))


def memory_near(rows,start,end):
    """Surround the interval with real observations. Never interpolate RAM or infer disk reads."""
    before,after=None,None
    for r in rows:
        if r["kind"]!="memory":continue
        t=r["tUs"]
        if t<=start and start-t<=4_500_000 and (before is None or t>before["tUs"]):before=r
        if t>=end and t-end<=4_500_000 and (after is None or t<after["tUs"]):after=r
    if before is None and after is None:return None
    out=dict(before=before,after=after)
    if before and after:
        if before.get("faults") is not None and after.get("faults") is not None:
            out["processPageFaults"]=(after["faults"]-before["faults"])&0xffffffff
        if before.get("workingMiB") is not None and after.get("workingMiB") is not None:
            out["workingDeltaMiB"]=after["workingMiB"]-before["workingMiB"]
    return out


def hid_rates(rows):
    """Aggregate host receipt cadence. Keep silent intervals unknown,
    and separate them from both game-sample waits and motion-to-photon."""
    bands=[]
    previous=None
    rates=[]
    gaps=0
    for r in rows:
        if r["kind"]!="hid_counter":continue
        if previous is not None:
            dt=r["tUs"]-previous["tUs"]
            count=(r["reports"]-previous["reports"])&0xffffffff
            # Monotonic cumulative reports wrap at 2**32. A counter reset
            # or a long absence is not a measured low input rate.
            if 0<dt<=2000000 and 0<count<=100000:
                hz=round(count*1e6/dt,2)
                bands.append((dt,count))
                rates.append(hz)
            else:gaps+=1
        previous=r
    if not bands:return None
    elapsed=sum(d for d,n in bands)
    n=sum(n for d,n in bands)
    return dict(windows=len(bands),durationUs=elapsed,reports=n,aggregateHz=round(n*1e6/elapsed,2),
                minimumHz=min(rates),maximumHz=max(rates),discontinuities=gaps)


def main_samples(rows,start,end):
    """Counters describe entire windows, even if delivered just after a stall."""
    out=[]
    for r in rows:
        if r["kind"]!="cpu":continue
        delta=r["intervalUs"]
        t=r["tUs"]
        overlap=min(t,end)-max(t-delta,start)
        if overlap>0:
            out.append(dict(event=r["id"],intervalUs=delta,mainThreadUs=r["mainThreadUs"],
                            overlapUs=overlap,endUs=t))
    return sorted(out,key=lambda s:s["endUs"])[-12:]


def crossing_updates(rows,start,end):
    """Join a stall to the actual update spanning it, even when that
    update was observed after the next Present. Intervals can overlap."""
    if end<=start:return []
    found=[]
    for r in rows:
        if r["kind"] not in ("update","unity"):continue
        t=r["tUs"]
        dt=r.get("intervalUs",0)
        overlap=min(t,end)-max(t-dt,start)
        if overlap>0 and dt>0:
            found.append(dict(kind=r["kind"],event=r["id"],endUs=t,intervalUs=dt,
                              overlapUs=overlap,handlerUs=r.get("handlerUs")))
    return sorted(found,key=lambda r:-r["overlapUs"])[:6]


def split_wait(portal,rotate):
    """CPU wall intervals only. The previous tail is a subset of
    producerUs. flushUs and vblankUs are children of flushAndWaitUs."""
    if not portal:return None
    segment=dict((k,portal.get(k)) for k in
                 ("flushUs","vblankUs","previousPostUs","previousTailUs","vblankStartUs"))
    wait=rotate.get("waitUs")
    flush=portal.get("flushUs")
    sync=portal.get("vblankUs")
    extra=None
    if None not in (wait,flush,sync) and flush+sync<=wait:extra=wait-flush-sync
    segment["otherWaitUs"]=extra
    return segment



def call_spacing(presents,rotate):
    """Intervals at the start of Present, before variable driver return time.
    Only reconstruct pairs on a continuous portal path with both timestamps.
    This gives no information about when the display actually showed a frame.
    """
    previous=None
    for frame in presents:
        index=frame['frame']
        call=rotate.get(index,{})
        duration=call.get("callUs")
        valid=(frame.get("submitted") and frame.get("portal") and call.get("valid")
               and duration is not None and duration>=0 and frame.get("startUs") is not None
               and frame["startUs"]==call.get("startUs") and frame.get("tUs") is not None
               and frame["tUs"]-duration>=frame["startUs"])
        stamp=frame["tUs"]-duration if valid else None
        interval=None
        if (valid and previous is not None and previous[0]+1==index and stamp>previous[1]
                and frame["intervalUs"]>0 and frame.get("immediate")==previous[2]):
            interval=stamp-previous[1]
        previous=(index,stamp,frame.get("immediate")) if valid else None
        yield interval


def summarize(rows,hz):
    by={}
    for r in rows:by.setdefault(r['kind'],[]).append(r)
    def values(kind,key,condition=lambda x:True):
        return [r[key] for r in by.get(kind,[]) if condition(r)]
    updates=by.get("update",[])
    present=[r for r in by.get("present",[]) if r["submitted"] and r["intervalUs"]>0]
    refresh=by.get("refresh",[])
    valid=[r for r in refresh if r["status"]==3 and r["syncUs"] is not None]
    pairs=[r for r in valid if r['presents']==1]
    actual=[r["intervalUs"] for r in pairs if r['intervalUs']>0]
    samples=[r["intervalUs"] for r in present]
    cadence=pacing([r["intervalUs"] if r["submitted"] else None for r in by.get("present",[])],hz)
    dx_cadence=pacing([r["intervalUs"] if r["status"]==3 and r.get("syncUs") is not None and r["presents"]==1 else None for r in refresh],hz)
    gpu={r["frame"]:r["rotationUs"] for r in by.get("gpu",[])}
    rotate={r["frame"]:r for r in by.get("rotate",[]) if r['valid']}
    calls=list(call_spacing(by.get("present",[]),rotate))
    deadlines={r["frame"]:r for r in by.get("deadline",[])}
    parts={r["frame"]:r for r in by.get("portal_parts",[])}
    late=[]
    for r in sorted(present,key=lambda x:-x['intervalUs']):
        if r['intervalUs']<=min(25000,1_250_000/hz) or len(late)>=8:break
        rot=rotate.get(r["frame"],{})
        late.append(dict(event=r["id"],timeUs=r["tUs"],frame=r["frame"],interval=r["intervalUs"],
                         parts=split_wait(parts.get(r["frame"]),rot),
                         beforePresent=r["producerUs"],cpuRotation=rot.get("recordUs"),gpuRotation=gpu.get(r["frame"]),
                         flushAndWait=rot.get("waitUs"),presentCall=rot.get("callUs"),deadline=deadlines.get(r["frame"])))
    def measure(key,field):
        return series(values(key,field))
    return dict(update=series(values("update","intervalUs",lambda r:r["intervalUs"]>0)),
                updateWork=measure("update","handlerUs"),unity=measure("unity","intervalUs"),
                mainThreadCpuUsPerSample=measure("cpu","mainThreadUs"),
                foreground=sum(x["foreground"] for x in updates),background=sum(not x["foreground"] for x in updates),
                presentStarts=series(calls),submit=series(samples),failed=sum(not r["submitted"] for r in by.get("present",[])),
                gpuRotation=series(list(gpu.values())),cpuRotation=measure("rotate","recordUs"),
                wait=measure("rotate","waitUs"),presentCall=measure("rotate","callUs"),producer=measure("present","producerUs"),
                halfRate=cadence["halfRate"],pacing=dict(submit=cadence,presentStarts=pacing(calls,hz),display=dx_cadence,
                    update=pacing(values("update","intervalUs"),hz)),
                dxgi=dict(status=dict(Counter(str(x["status"]) for x in refresh)),interval=series(actual),
                          presents=sum(x['presents'] for x in valid),refreshes=sum(x['refreshes'] for x in valid),
                          coverage=round(len(actual)/len(refresh),5) if refresh else None,
                          submitCoverage=round(len(actual)/len(present),5) if present else None,
                          adjacent=len(pairs),adjacentOverOneRefresh=sum(x["refreshes"]>1 for x in pairs),
                          syncUnknown=len(refresh)-len(valid)),
                noteMotion=motion_clock(rows,hz),audioClockVsQpc=audio_bands(rows),audioUnavailable=len(by.get("audio_unavailable",[])),
                buttonSampleWait=measure("button","sampleWaitUs"),touchSampleWait=measure("touch","sampleWaitUs"),
                headroom=headroom(rows),hidReportRate=hid_rates(rows),
                reportEdges=len(by.get("report",[])),reportGaps=measure("report_gap","intervalUs"),
                arrival=dict(status=dict(Counter(str(r["status"]) for r in deadlines.values())),
                             observed=series(values("deadline","ageUs")),query=measure("deadline","queryUs")),
                slowSubmissions=late)


def analyze(rows,hz=60):
    if not 20<=hz<=1000:raise ValueError("Specify the target game rate, in Hz")
    holes=0
    for a,b in zip(rows,rows[1:]):
        if b["id"]<=a["id"]:raise ValueError("Do not mix sessions or reorder pages")
        holes+=b["id"]-a["id"]-1
    # Timestamps can arrive out of order on different producer threads.
    bytime=sorted(rows,key=lambda x:x["tUs"])
    complete=[]
    start=None
    incomplete=0
    for r in bytime:
        if r["kind"]!="song":continue
        if r["stage"]==2:
            incomplete+=int(start is not None)
            start=r["tUs"]
        elif r["stage"]==3 and start is not None:
            end=r["tUs"]
            segment=[x for x in bytime if start<=x["tUs"]<end]
            # Retain the interval straddling the entry boundary separately.
            cross=[x for x in segment if x["kind"] in ("update","present","unity","refresh") and
                   x["intervalUs"]>(x.get("syncUs") or x["tUs"])-start+50]
            skip={x["id"] for x in cross}
            segment=[x for x in segment if x["id"] not in skip]
            complete.append(dict(startUs=start,durationUs=end-start,entryIntervals=cross,all=summarize(segment,hz),
                opening=summarize([x for x in segment if x["tUs"]-start<20000000],hz),
                secondHalf=summarize([x for x in segment if 2*(x["tUs"]-start)>=end-start],hz)))
            start=None
        elif r["stage"] in (0,1) and start is not None:
            incomplete+=1
            start=None
    transitions=outside(bytime,complete)
    return dict(schema=1,units="us",targetHz=hz,
        interpretation="Present starts, submit end and sampled DXGI intervals, not panel photons. Audio device position vs QPC, not note sync. No physical input latency.",
        rows=len(rows),missingBetween=holes,incomplete=incomplete+int(start is not None),
        observed=dict(Counter(r["kind"] for r in rows)),songs=complete,
        preparation=[r for r in bytime if r["kind"]=="work"],
        maintenance=[r for r in bytime if r["kind"]=="cleanup"],
        pages=[r for r in bytime if r["kind"]=="visit"],
        outsidePlay=transitions["all"],transitions=transitions)


def compare(before,after):
    # Never compare a foreground run against a background run, or a chart
    # replay against one using a different selection, setup or refresh target.
    reasons=[]
    for k in ("chart","setup","targetHz","automation"):
        if not before.get(k) or before[k]!=after.get(k):reasons.append(k)
    def focus(r):
        if not r["songs"]:return "unknown"
        n=sum(s["all"]["foreground"] for s in r["songs"])
        m=sum(s["all"]["background"] for s in r["songs"])
        if not n and not m:return "unknown"
        return "mixed" if n and m else "foreground" if n else "background"
    if focus(before)!=focus(after) or focus(before) in ("unknown","mixed"):reasons.append("focus")
    if len(before["songs"])!=len(after["songs"]):reasons.append("count")
    if any(s["missingBetween"] or s["incomplete"] or (s.get("capture") or {}).get("incomplete") for s in (before,after)):reasons.append("incomplete")
    if reasons:return dict(comparable=False,reasons=reasons)
    changes=[]
    for i,(old,new) in enumerate(zip(before["songs"],after["songs"])):
        if abs(old["durationUs"]-new["durationUs"])>1000000:return dict(comparable=False,reasons=["duration"])
        for segment in ("all","opening","secondHalf"):
            for channel in ("submit","update","presentStarts"):
                l=old[segment].get(channel)
                r=new[segment].get(channel)
                if channel=="presentStarts" and (not l or not r or min(l["n"],r["n"])<60):continue
                if min(l["n"],r["n"])<60:return dict(comparable=False,reasons=["short"])
                delta=r["p99"]-l["p99"]
                # A flag asks for inspection or repeat runs, not a causal verdict.
                changed=(delta>max(1000,l["p99"]*.1) or r["longestLate"]>=l["longestLate"]+2 or
                         r["over25ms"]-l["over25ms"]>=max(3,min(8,r["n"]*.0004)) or
                         (r["maximum"]>=50000 and l["maximum"]<50000))
                pa=old[segment].get("pacing",{}).get(channel)
                pb=new[segment].get("pacing",{}).get(channel)
                variationDelta=None
                if pa and pb and pa["adjacentChange"]["n"] and pb["adjacentChange"]["n"]:
                    variationDelta=pb["adjacentChange"]["p99"]-pa["adjacentChange"]["p99"]
                    changed|=(variationDelta>max(1200,.2*pa["adjacentChange"]["p99"]) or
                              pb["longestRun"]>=pa["longestRun"]+2 or
                              (pb["halfRate"]["risk"] and not pa["halfRate"]["risk"]))
                changes.append(dict(track=i+1,segment=segment,metric=channel,p99DeltaUs=delta,variationDeltaUs=variationDelta,
                                    lateDelta=r["over25ms"]-l["over25ms"],review=changed))
            earlier=(old[segment].get("noteMotion") or {}).get("visualSteps")
            later=(new[segment].get("noteMotion") or {}).get("visualSteps")
            if earlier and later and min(earlier["n"],later["n"])>=60:
                first=earlier["targetError"]["p99"]
                delta=later["targetError"]["p99"]-first
                changes.append(dict(track=i+1,segment=segment,metric="visualStepError",p99DeltaUs=delta,
                                    review=delta>max(1000,first*.25)))
    return dict(comparable=True,focus=focus(after),review=any(r["review"] for r in changes),changes=changes)


def empty_padding(near,start,end):
    # An audio thread may resume just after Present. Keep the same +/-1 ms
    # context as other channels, but never count its edges in both frames.
    # No observation (including P7 captures) is not a measured zero.
    seen=[r for r in near if r["kind"]=="audio_empty"]
    if not seen:return None
    def inside(t):return start<t<=end if start<end else t==end
    sample=seen if len(seen)<=8 else seen[:4]+seen[-4:]
    return dict(observed=len(seen),inInterval=sum(inside(r["tUs"]) for r in seen),
                samples=[dict(event=r["id"],tUs=r["tUs"],stream=r["stream"],
                              lastWriteUs=r.get("lastWriteUs"),inInterval=inside(r["tUs"])) for r in sample])


def explain(rows,event):
    """One chronological window. Co-occurrence alone cannot assign a root cause."""
    target=next((r for r in rows if r["id"]==event),None)
    if not target:return dict(event=event,available=False,reason="missing")
    start=target["tUs"]-max(0,target.get("intervalUs",0))
    end=target["tUs"]
    near=sorted((r for r in rows if start-1000<=r["tUs"]<=end+1000),key=lambda r:r["tUs"])
    result=dict(event=event,available=True,fromUs=start,toUs=end,elapsedUs=end-start)
    def peak(kind,field):
        data=[(r[field],r["id"]) for r in near if r["kind"]==kind and r.get(field) is not None]
        if not data:return None
        value,seq=max(data)
        return dict(us=value,event=seq)
    result.update(updateInterval=peak("update","intervalUs"),updateWork=peak("update","handlerUs"),
        unityInterval=peak("unity","intervalUs"),reportGap=peak("report_gap","intervalUs"),
        observedGcOrUnload=[r["id"] for r in near if r["kind"]=="cleanup"][:16],
        work=[r for r in near if r["kind"]=="work"][:12],
        phaseEvents=[r["id"] for r in near if r["kind"] in ("visit","song")][:24],
        audioInterruptions=[r["id"] for r in near if r["kind"]=="audio_unavailable"][:8],
        emptyPadding=empty_padding(near,start,end))
    if target["kind"]=="present":
        frame=target["frame"]
        def matching(kind):
            return next((r for r in rows if r["kind"]==kind and r.get("frame")==frame and
                       abs(r["tUs"]-end)<5000000),{})
        rot=matching("rotate")
        if not rot.get("valid"):rot={}
        previous=next((r for r in rows if r["kind"]=="present" and r.get("frame")==frame-1
                       and 0<end-r["tUs"]<5000000),None)
        prior=next((r for r in rows if r["kind"]=="rotate" and r.get("frame")==frame-1
                    and 0<end-r["tUs"]<5000000),{})
        spacing=list(call_spacing([previous,target],{frame:rot,frame-1:prior}))[-1] if previous else None
        result["submission"]=dict(frame=frame,producerUs=target.get("producerUs"),presentStartIntervalUs=spacing,
            parts=split_wait(matching("portal_parts"),rot),
            rotationRecordedUs=rot.get("recordUs"),flushAndWaitUs=rot.get("waitUs"),
            deadline=matching("deadline") or None,callUs=rot.get("callUs"),gpuRotationUs=matching("gpu").get("rotationUs"))
    if target["kind"] in ("update","unity","present"):
        # Numeric evidence only, including missing channels. A long total
        # frame is not necessarily occupied by our own update callback.
        result.update(memory=memory_near(rows,start,end),mainThreadWindows=main_samples(rows,start,end),
            overlapUpdates=crossing_updates(rows,start,end),
            inputSampleWait=dict(button=peak("button","sampleWaitUs"),touch=peak("touch","sampleWaitUs")),
            reportEdges=sum(r["kind"]=="report" for r in near),
            audioSamples=sum(r["kind"]=="audio" for r in near),
            audioClock=[dict(event=r["id"],stream=r["stream"],sampleUs=r.get("sampleUs"),positionUs=r.get("positionUs"))
                        for r in near if r["kind"]=="audio"][:8] or None,
            mainThreadCpuSample=peak("cpu","mainThreadUs"))
        # A slow Unity update can be returned by the query instead of Present.
        # Match the actual display wait by frame ID, never by event adjacency.
        waits={r["frame"]:r.get("vblankUs") for r in near if r["kind"]=="portal_parts"}
        correlated=[]
        for r in near:
            if r["kind"]=="present" and r.get("submitted") and r["intervalUs"]>0:
                correlated.append(dict(event=r["id"],intervalUs=r["intervalUs"],producerUs=r.get("producerUs"),
                                       vblankUs=waits.get(r["frame"])))
        result["adjacentSubmissions"]=correlated[-8:]
        result["evidenceOnly"]=True
    # DXGI reports completions asynchronously. Do not assign a photon time
    # to an individual Present using retrieval order.
    result["neighborRefreshes"]=[dict(event=r["id"],syncUs=r["syncUs"],intervalUs=r["intervalUs"])
        for r in rows if r["kind"]=="refresh" and r.get("status")==3 and
        r.get("presents")==1 and r.get("syncUs") is not None and start<=r["syncUs"]<=end+20000][:12]
    return result


def capture_quality(path,rows):
    # A cold ring can start mid-session. A dropped event inside the requested
    # interval, including either endpoint, must not become a "clean" baseline.
    side=path.with_name("capture.json")
    if path.name!="events.jsonl" or not side.is_file():return None
    if side.stat().st_size>4096:raise ValueError("Invalid AME capture manifest")
    data=json.loads(side.read_text(encoding="ascii"))
    keys=("rows","first","last","omittedBefore","missing","producerLossBefore","producerLossDuring")
    if (data.get("schema")!=1 or not all(type(data.get(k)) is int and data[k]>=0 for k in keys)
        or data.get("stopped") not in (None,"ended","interrupted","limit")):
        raise ValueError("Unsupported AME capture manifest")
    if (len(rows)!=data["rows"] or data["last"]-data["first"]+1!=data["rows"]+data["missing"]
        or (rows and (rows[0]["id"]<data["first"] or rows[-1]["id"]>data["last"]))):
        raise ValueError("Trace does not match its capture manifest")
    return dict(omittedBefore=data["omittedBefore"],missing=data["missing"],lostBefore=data["producerLossBefore"],
                lostDuring=data["producerLossDuring"],stopped=data["stopped"],
                incomplete=bool(data["missing"] or data["producerLossDuring"] or data["stopped"]))


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("events",type=Path)
    parser.add_argument("--target-hz",type=float,default=60)
    parser.add_argument("--chart",help="local chart identity including difficulty")
    parser.add_argument("--setup",help="opaque equipment / display / mode profile key")
    parser.add_argument("--automation",choices=["guest","human"])
    parser.add_argument("--build",help="candidate build digest")
    parser.add_argument("--baseline",type=Path)
    parser.add_argument("--result",type=Path)
    parser.add_argument("--event",type=int,help="inspect a recorded event and concurrent measurements")
    args=parser.parse_args()
    with args.events.open(encoding="utf8") as f:
        rows=[json.loads(line) for line in f if line.strip()]
    if args.event is not None:
        result=explain(rows,args.event)
        print(json.dumps(result,indent=2,allow_nan=False))
        return 0 if result["available"] else 3
    report=analyze(rows,args.target_hz)
    quality=capture_quality(args.events,rows)
    if quality:report["capture"]=quality
    report.update(chart=args.chart,setup=args.setup,automation=args.automation,build=args.build)
    if args.baseline:
        report["comparison"]=compare(json.loads(args.baseline.read_text("utf8")),report)
    s=json.dumps(report,ensure_ascii=False,indent=2,allow_nan=False)
    if args.result:args.result.write_text(s,encoding="utf8")
    else:print(s)
    if not report["songs"] or report["missingBetween"] or report["incomplete"] or (quality and quality["incomplete"]):return 3
    if args.baseline and not report["comparison"]["comparable"]:return 4
    if args.baseline and report["comparison"]["review"]:return 2
    return 0


if __name__=="__main__":
    sys.exit(main())
