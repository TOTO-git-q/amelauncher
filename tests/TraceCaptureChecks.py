"""End-to-end ring boundaries, safe numeric capture, and regression eligibility."""
import json
from pathlib import Path
import runpy
import tempfile
tool=runpy.run_path(str(Path(__file__).resolve().parents[1]/'tools'/'AmeTrace.py'))
report=tool['REPORT']
assert not tool['numeric'](dict(id=1,tUs=2,kind='button',user=0))
assert not tool['numeric'](dict(id=1,tUs=2,kind='update',index="private"))
assert not tool['numeric'](dict(id=1,tUs=2,kind='private'))
assert tool['numeric'](dict(id=1,tUs=2,kind='button',reportUs=None,sampleWaitUs=123))
assert tool['numeric'](dict(id=1,tUs=2,kind='audio_empty',stream=1,emptyPolls=33,lastWriteUs=None))
assert not tool['numeric'](dict(id=1,tUs=2,kind='audio_empty',stream=1,emptyPolls=33,deviceId=3))
samples=[dict(id=1,tUs=100,kind="song",stage=2)]
for i in range(160):
    t=100+16667*(i+1)
    samples.append(dict(id=len(samples)+1,kind="update",tUs=t,foreground=True,handlerUs=55,intervalUs=16667))
    samples.append(dict(id=len(samples)+1,kind="present",tUs=t,frame=i,intervalUs=16667,producerUs=800,submitted=True))
samples.append(dict(id=len(samples)+1,kind="song",tUs=t+8,stage=3))

def ring(after=None,limit=24,**args):
    if after is None:after=len(samples)-limit
    to=min(len(samples),after+limit)
    rows=[row for row in samples[after:to] if row["id"] not in missing]
    return dict(available=True,first=1,latest=len(samples),streamKey="1"*32,lost=0,events=rows,
                gaps=to-after-len(rows),to=to,overwritten=0)

with tempfile.TemporaryDirectory(prefix="ame-trace-") as path:
    captures=[]
    for missing in (set(),{48,49,320},{1},{len(samples)}):
        reader=tool["Reader"](ring)
        dest=Path(path)/str(len(captures))
        meta=tool['capture'](reader,dest,0)
        assert meta["missing"]==len(missing) and meta["rows"]==len(samples)-len(missing)
        try:tool["capture"](reader,dest,0)
        except FileExistsError:pass
        else:raise AssertionError("overwrote a capture")
        file=dest/"events.jsonl"
        rows=[json.loads(l) for l in file.read_text("ascii").splitlines()]
        assert rows==[s for s in samples if s["id"] not in missing]
        result=report["analyze"](rows)
        result.update(automation="guest",chart="demo",setup="fixture",capture=report["capture_quality"](file,rows))
        assert result["capture"]["incomplete"]==bool(missing)
        captures.append(result)
        try:report["capture_quality"](file,rows[1:])
        except ValueError:pass
        else:raise AssertionError("accepted truncated capture")
    assert report["compare"](captures[0],captures[0])["comparable"]
    for c in captures[1:]:
        assert not report["compare"](captures[0],c)["comparable"]

missing=set()
reader=tool["Reader"](ring)
reader.page()
samples.pop()
try:reader.page()
except tool["SessionEnded"]:pass
else:raise AssertionError("stale cursor")
print("PASS local MCP timing export, unknown fields, window loss, no overwrite and session bounds")
