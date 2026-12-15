from pathlib import Path
import copy
import runpy

lib=runpy.run_path(str(Path(__file__).resolve().parents[1]/'tools'/'TraceReport.py'))
analyze=lib['analyze']
compare=lib['compare']
s=lib['series']
assert s([])['over25ms'] is None
assert s([25100,25200,24999,25000,91000])['longestLate']==2
assert s(list(range(1,101)))['p99']==99
rows=[]
def add(t,k,**kw):rows.append(dict(kind=k,id=len(rows)+1,tUs=t,**kw))
add(1,'song',stage=2)
t=1
for index in range(3600):
    interval=16667
    t+=interval
    add(t,'update',foreground=True,intervalUs=interval,index=index,handlerUs=100)
    add(t,'present',frame=index,intervalUs=interval,producerUs=3000,submitted=True)
    if index%30==0:
        add(t,'audio',stream=1,sampleUs=t,positionUs=t+round(t*.0001))
    if index%8==0:
        add(t,'refresh',frame=index,intervalUs=8*interval,status=3,presents=8,refreshes=8,syncUs=t)
add(t+2,'song',stage=3)
def report(records):
    r=analyze(records,60)
    r.update(setup='fixture',chart='fixture-hard',automation='guest')
    return r
a=report(rows)
assert a["songs"][0]["opening"]["submit"]["n"]==1199
m=a["songs"][0]["all"]
assert m["dxgi"]["adjacent"]==0 and m["dxgi"]["interval"]["p99"] is None
assert abs(m["audioClockVsQpc"][0]["slopePpm"]-100)<1
assert not m["halfRate"]["risk"] and not compare(a,a)["review"]
for k in ("chart","setup","targetHz","automation"):
    b=copy.deepcopy(a)
    b[k]="other"
    assert not compare(a,b)["comparable"]
assert not compare(a,report(rows[:235]+rows[237:]))["comparable"]
assert not compare(a,report(rows[:-1]))["comparable"]
for r in rows:
    if r["kind"]=="present" and 300<=r["frame"]<340:
        r["intervalUs"]=33333
b=report(rows)
assert b["songs"][0]["all"]["halfRate"]["risk"] and compare(a,b)["review"]
assert b["songs"][0]["all"]["slowSubmissions"][0]["gpuRotation"] is None
for r in rows:
    if r["kind"]=="update":r["foreground"]=False
    if r["kind"]=="audio" and r["tUs"]>30000000:r["stream"]=2
c=report(rows)
assert not compare(a,c)["comparable"]
assert len(c["songs"][0]["all"]["audioClockVsQpc"])==2
for hz in (50,59.94,60,75,90,100,120,144,165,240):
    items=[dict(id=i,tUs=i,kind="present",frame=i,intervalUs=round(2e6/hz),submitted=True,producerUs=1) for i in range(500)]
    assert lib['summarize'](items,hz)["halfRate"]["risk"]
print("PASS quantiles, streaks, foreground, gaps, restart, audio drift, unknown samples, regression, 10 target rates")

assert lib['pacing']([33333]*6+[None]+[33333]*5,60)['halfRate']['risk'] is False
assert lib['pacing']([16667]*6+[264690]+[16667]*6,60)['halfRate']['risk'] is False
# A failed Present splits the streak. No DXGI observation means no evidence
# for a half-rate display, even when submitted frames show a sustained risk.
def scenario(foreground,rejected):
    items=[]
    for i in range(16):
        items.append(dict(kind="update",id=2*i+1,tUs=(i+1)*33333,intervalUs=33333,foreground=foreground,handlerUs=25))
        items.append(dict(kind="present",id=2*i+2,tUs=(i+1)*33333+500,frame=i,intervalUs=0 if i in rejected else 33333,
                          submitted=i not in rejected,producerUs=250))
    return lib["summarize"](items,60)
visible=scenario(True,set())
hidden=scenario(False,{5,11})
assert visible['foreground']==16 and visible['halfRate']['risk'] and visible['failed']==0
assert hidden['foreground']==0 and hidden['failed']==2 and not hidden['halfRate']['risk']
assert all(case['pacing']['display']['halfRate']['risk'] is None for case in (visible,hidden))
print('PASS foreground sustained half cadence, background rejected submissions, isolated delay and unknown display')
assert lib['pacing']([8333]*20,120)['over125Percent']==0
assert lib['pacing']([16667]*20,120)['halfRate']['risk'] is True
assert lib['pacing']([12000,21000]*50,60)['adjacentChange']['p99']==9000
assert lib['pacing']([None,None],60)['targetError']['p99'] is None
assert a['songs'][0]['all']['dxgi']['coverage']==0
simulated=[dict(kind='visit',id=1,tUs=1000),dict(kind='cleanup',id=2,tUs=5000),
           dict(kind='unity',id=3,tUs=71000,intervalUs=71000,page=3)]
assert lib['outside'](simulated,[])['worst'][0]['markers']==[1,2]
assert lib['outside'](simulated,[dict(startUs=70000,durationUs=4000)])['all']['n']==0
print("PASS varying-rate pacing, mixed refresh observations, transition attribution")
sync=lib["motion_clock"]
assert sync(rows,60) is None
notes=[dict(tUs=i*16667,kind="motion",chartUs=i*16667+(-1)**i*1000,drawUs=i*16667,mode=1)
       for i in range(1,1801)]
stream=[dict(kind="audio",tUs=i*16667,stream=1,positionUs=i*16667+i,sampleUs=i*16667) for i in range(30,1800,30)]
a=sync(notes+stream,60)
assert a["chartSteps"]["targetError"]["p95"]>1900
assert a["visualSteps"]["targetError"]["p99"]==0
assert a["absoluteCorrection"]["maximum"]==1000
assert len(a["deviceVsChart"])==1 and 1400<a["deviceVsChart"][0]["deviceMinusChartDeltaUs"]<1800
stream[29]["stream"]=2
assert len(sync(notes+stream,60)["deviceVsChart"])==2
assert sync(notes[:300]+stream,60)["deviceVsChart"] is None
print("PASS independent draw and chart steps, device rate comparison and reset")

selection=[
 dict(id=1,kind='update',tUs=70000,intervalUs=46941,handlerUs=488),
 dict(id=2,kind='rotate',tUs=74000,frame=49,recordUs=13,waitUs=15814,callUs=120,valid=True),
 dict(id=3,kind='present',tUs=90000,intervalUs=50061,frame=49,producerUs=34069),
 dict(id=4,kind='gpu',tUs=170000,frame=48,rotationUs=118),
 dict(id=5,kind='refresh',tUs=171000,syncUs=89900,presents=1,status=3,intervalUs=50020)]
reason=lib['explain'](selection,3)
assert reason['submission']['gpuRotationUs'] is None and reason['submission']['flushAndWaitUs']==15814
assert reason['emptyPadding'] is None
polls=[dict(kind='audio_empty',id=50+i,tUs=t,stream=3,emptyPolls=55+i,lastWriteUs=None)
       for i,t in enumerate((38000,39939,39940,62000,90000,90100,92000))]
sample=selection+list(reversed(polls))+[dict(kind="audio_unavailable",tUs=78000,id=70,stream=3,status=1)]
report_poll=lib['explain'](sample,3)
padding=report_poll['emptyPadding']
assert padding['observed']==5 and padding['inInterval']==3
assert [r['event'] for r in padding['samples'] if r['inInterval']]==[52,53,54]
assert report_poll['audioInterruptions']==[70] and report_poll['evidenceOnly']
assert lib['explain'](sample,53)['emptyPadding']['inInterval']==1
assert lib['explain'](selection+sample[-1:],3)['emptyPadding'] is None
many=[dict(kind='audio_empty',id=i+101,tUs=81000+i,stream=7,lastWriteUs=80000,emptyPolls=2**32-100+i)
      for i in range(100)]
bounded=lib['explain'](selection+many,3)['emptyPadding']
assert bounded['observed']==bounded['inInterval']==100 and len(bounded['samples'])==8
assert [r['event'] for r in bounded['samples']][::7]==[101,200]
print('PASS no historical polling data, absent clock, empty padding, frame edges, adjacent evidence and bounded output')
assert reason['updateWork']==dict(event=1,us=488) and len(reason['neighborRefreshes'])==1
assert not lib['explain'](selection,6)['available']
selection.append(dict(kind="deadline",id=6,frame=49,ageUs=34085,tUs=74013,status=1,scanLine=120,queryUs=4))
assert lib['explain'](selection,3)['submission']['deadline']['scanLine']==120
isolated=lib["summarize"]([dict(kind="refresh",frame=8,presents=15,refreshes=16,status=3,syncUs=10,intervalUs=266889),
                           dict(kind="refresh",frame=9,presents=1,refreshes=1,status=3,syncUs=16676,intervalUs=16666)] +
                           [dict(kind="present",submitted=True,frame=i,intervalUs=16666,producerUs=5000) for i in range(16)],60)
assert isolated['dxgi']['submitCoverage']==1/16 and isolated['dxgi']['coverage']==1/2
b=copy.deepcopy(c)
b['songs'][0]['all']['submit']['maximum']=50000
assert compare(c,b)['review']
print("PASS event correlations, absent GPU measurements, isolated 50 ms regression")

def check_counter(t,packets):
    return dict(kind="hid_counter",tUs=t,reports=packets)
rate=lib['hid_rates']
assert rate([]) is None and rate([check_counter(0,50)]) is None
window=rate([check_counter(0,2**32-100),check_counter(1000000,900),check_counter(2000000,1900),
             check_counter(9000000,1901),check_counter(10000000,2401)])
assert window["discontinuities"]==1 and window["aggregateHz"]==833.33
assert window["minimumHz"]==500 and window["maximumHz"]==1000
assert rate([check_counter(0,999),check_counter(1000000,4)]) is None
print("PASS aggregate HID report cadence, counter wrap, startup, absence and reset")

before=dict(kind="memory",tUs=1_000_000,id=9,availableMiB=2420,commitMiB=6300,
            workingMiB=2900,privateMiB=3200,faults=2**32-20)
after=dict(kind="memory",tUs=3_000_000,id=10,availableMiB=715,commitMiB=4190,
           workingMiB=1700,privateMiB=3201,faults=400)
samples=[after,before]
assert lib["headroom"](samples)["availableMinMiB"]==715
near=lib["memory_near"](samples,2_000_000,2_010_000)
assert near["workingDeltaMiB"]==-1200 and near["processPageFaults"]==420
assert lib["memory_near"](samples,10_000_000,10_010_000) is None
assert lib["headroom"]([]) is None
assert lib["headroom"]([dict(kind="memory",tUs=1)])["workingMaxMiB"] is None
print("PASS measured headroom, missing samples, working set and page fault bounds")

cpu=dict(id=103,tUs=7100000,kind="cpu",intervalUs=7052548,mainThreadUs=62500)
assert lib["main_samples"]([cpu],100_000,7_060_000)==[
    dict(event=103,intervalUs=7052548,mainThreadUs=62500,overlapUs=6960000,endUs=7100000)]
assert not lib["main_samples"]([cpu],0,47_000) and not lib["main_samples"]([cpu],7100000,7200000)
print("PASS CPU observation closing after the target frame is retained with overlap")

# No implied zero for absent counters or an unobserved synchronization path.
assert reason['submission']['parts'] is None
selection+=[dict(id=7,tUs=90000,kind='portal_parts',frame=49,flushUs=350,vblankUs=15400,
                 previousPostUs=0,previousTailUs=7,vblankStartUs=74400),
            dict(id=8,tUs=92300,kind='update',intervalUs=50000,handlerUs=125)]
reason=lib['explain'](selection,3)
assert reason['submission']['parts']['otherWaitUs']==64
assert any(x['event']==8 and x['overlapUs']==47700 for x in reason['overlapUpdates'])
assert lib['split_wait'](dict(flushUs=1,vblankUs=None),dict(waitUs=123))['otherWaitUs'] is None
assert lib['split_wait'](dict(flushUs=10,vblankUs=88),dict(waitUs=23))['otherWaitUs'] is None
assert not lib['crossing_updates'](selection,96000,97000)
print("PASS late CPU update window and nested submit breakdown without double counting")

# The call can return alternately late and early even when its starts are
# regular. Never fill an unobserved start or bridge a lost route.
frames=[]
for i in range(200):
    start=16667*(i+1)
    spent=3000 if i%2 else 150
    frames.extend([dict(kind="rotate",id=2*i+1,frame=i,tUs=start-12000,startUs=start-12010,
                        valid=True,callUs=spent,recordUs=10,waitUs=12000),
                   dict(kind="present",id=2*i+2,frame=i,tUs=start+spent,startUs=start-12010,
                        producerUs=2500,submitted=True,immediate=True,portal=True,intervalUs=16667+(2850 if i%2 else -2850))])
metrics=lib["summarize"](frames,60)
assert metrics["presentStarts"]["p99"]==16667 and metrics["presentStarts"]["n"]==199
assert metrics["submit"]["p99"]==19517 and metrics["pacing"]["presentStarts"]["adjacentChange"]["p99"]==0
assert lib["explain"](frames,4)["submission"]["presentStartIntervalUs"]==16667
assert s([25100,None,27000])["longestLate"]==1
frames[2]["valid"]=False
assert lib["explain"](frames,4)["submission"]["presentStartIntervalUs"] is None
assert lib["summarize"](frames,60)["presentStarts"]["n"]==197
frames[13]["immediate"]=False
assert lib["summarize"](frames,60)["presentStarts"]["n"]==195
assert isolated["presentStarts"]["n"]==0
old=copy.deepcopy(c)
old["songs"][0]["all"]["noteMotion"]=dict(visualSteps=lib["pacing"]([16666]*80,60))
new=copy.deepcopy(old)
new["songs"][0]["all"]["noteMotion"]=dict(visualSteps=lib["pacing"]([12900,20433]*40,60))
assert compare(old,new)["review"]
print("PASS Present call vs return cadence, gaps, route changes and note motion comparison")
