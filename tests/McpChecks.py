"""Read-only stdio MCP tests. No game, web view, account or controller is needed."""
from pathlib import Path
import json
import mmap
import struct
import subprocess
import tempfile
import shutil
import runpy

def rpc(order, method, **params):
    msg=dict(jsonrpc="2.0",method=method,params=params)
    if order is not None:
        msg["id"]=order
    return json.dumps(msg)

def send(exe, *lines):
    proc=subprocess.run([str(exe),"--mcp"],input=("\n".join(lines)+"\n").encode(),
                        stdout=subprocess.PIPE,stderr=subprocess.PIPE,timeout=10,check=True)
    assert not proc.stderr,proc.stderr[:160]
    assert b'private-' not in proc.stdout
    return [json.loads(line) for line in proc.stdout.splitlines()]

def main():
    binary=Path(__file__).resolve().parents[1]/"dist"/"AmeLauncher.exe"
    with tempfile.TemporaryDirectory(prefix="ame-mcp-") as directory:
        root=Path(directory)
        (root/"runtime").mkdir()
        (root/"logs").mkdir()
        exe=root/binary.name
        shutil.copyfile(binary,exe)
        data=root/"logs"/"ame_runtime.log"
        header="[2026-12-12 17:08:11.125] [INFO] AmeRuntime initialized (PID=128)\n"
        def record(s):
            return "[17:08:11.125] [INFO] "+s+"\n"
        source=header+''.join(map(record,[
            "[Flow] ModeSelectProcess","[Probe] modes offered=15 enabled=1 selected=0",
            "[Startup] first title accepted Start, returning control at entry",
            "[Startup] slide samples computed=43 reused=301",
            "[Net] private-card-value","[Mod] [Flow] WrongProcess",
            "[ModHost] state active=5 native=1 legacy=4 blocked=2 invalid=99 private=1234567",
            "[Mod:private-account] [ModHost] state active=111 native=2 legacy=109 blocked=0",
            "[Theme] source=1 roles=6 surfaces=0 inspect=1 name=private-hidden",
            "[Theme] attached=15 source=1 mounted=12",
            "[Theme] node=4294967000 visit=15 side=0 role=3 parent=12 active=1 alpha=915 owner=1 private=123",
            "[Theme] node=11 visit=14 side=0 role=3 parent=12 active=1 alpha=10",
            "[Theme] node=11 visit=15 side=9 role=9 parent=12 active=1 alpha=10",
            "[Theme] detached=14",
            "[Library] selection local=118 mounted=118 charts=131",
            "[Flow] MusicSelectProcess",
            "[Probe] selection song=5001 difficulty=3 category=8 index=0 step=4 private=54321",
            "[Flow] TrackStartProcess","[Probe] intro song=5001 matched=1 size=640",
            "[Flow] GameProcess","[Artwork] song=5001 movie=5001 background=jacket size=640x640 surfaces=2",
            "[Probe] play song=5001 matched=2 size=640","[Flow] ResultProcess",
            "[Probe] result song=5001 matched=1 size=200",
            "[Probe] motion samples=80 resets=3 rawMeanUs=1000 drawMeanUs=120 rawP95Us=2200 drawP95Us=300 maxAdjustUs=2000 heads=380 touchDraws=10 stars=42 adjusted=395 unmatched=0",
            "[Timing] game complete=1 p50Us=16000 private=1234567 ticks=120",
            "[Timing] focus frontTicks=40 frontLate=1 backTicks=60 backLate=0 longestLate=1",
            "[Timing] active present=100 over25=1 reports=9999 writes=23 secret=private-ignored",
            "[Timing] entry present=1 over25=1 over50=1",
            "[Timing] pipeline buttonBatches=2 buttonMeanUs=7201 touchBatches=0 audioLost=1 audioRecovered=1 audioLostTotal=2 audioRecoveredTotal=2 dxValid=0 dxBreaks=7 audioAgeUs=1204 hidAgeUs=82 submitAgeUs=11111 refreshAgeUs=130082 private=1234567",
            "[Mod:private-account] [Flow] UnexpectedProcess"
        ]))
        data.write_text(source,encoding="utf8")
        cfg=root/"ame.json"
        cfg.write_text('{"aime":{"cards":[{"name":"private-name"}]}}',encoding="utf8")
        expected=cfg.read_bytes(),data.read_bytes()
        queries=[rpc(1,"initialize",protocolVersion="2025-06-18"),rpc(None,"notifications/initialized"),
            rpc(2,"tools/list"),rpc(3,"tools/call",name="launcher_status",arguments={}),
            rpc(4,"resources/read",uri="ame://status"),rpc(5,"tools/call",name="game_status"),
            rpc(6,"tools/call",name="press_buttons"),rpc(7,"tools/call",name="game_status",arguments={"path":"private-file"}),
            rpc(8,"resources/read",uri="file:///private-config"),rpc(9,"ping"),'{', "!"*20000,rpc(10,"ping")]
        replies=send(exe,*queries)
        assert len(replies)==12 and replies[-1]["id"]==10
        assert replies[0]["result"]["serverInfo"]["name"]=="AmeLauncher"
        assert all(t["annotations"]["readOnlyHint"] for t in replies[1]["result"]["tools"])
        status=json.loads(replies[2]["result"]["content"][0]["text"])
        assert status==json.loads(replies[3]["result"]["contents"][0]["text"])
        assert status==json.loads(replies[4]["result"]["content"][0]["text"])
        assert status["session"]=="previous" and not status["running"]
        assert status["phase"]=="ResultProcess" and status["directEntry"]
        assert status["mods"]==dict(active=5,native=1,legacy=4,blocked=2)
        assert status["modes"]["offered"]==15 and status["library"]["charts"]==131
        assert status["selection"]==dict(song=5001,difficulty=3,category=8,index=0,step=4)
        assert status["motion"]["drawP95Us"]==300 and status["motion"]["stars"]==42
        assert status["motion"]["adjusted"]==395 and status["motion"]["unmatched"]==0
        assert status["track"]["background"]=="jacket" and status["play"]["matched"]==2
        assert status["intro"]["matched"]==status["result"]["matched"]==1
        assert status["timing"]==dict(complete=1,p50Us=16000,ticks=120)
        assert status["focus"]==dict(frontTicks=40,frontLate=1,backTicks=60,backLate=0,longestLate=1)
        assert status["theme"]==dict(source=1,roles=6,surfaces=0,inspect=1)
        assert status["anchors"]=={"0.3":dict(node=4294967000,visit=15,side=0,role=3,parent=12,active=1,alpha=915,owner=1)}
        assert status["slides"]["reused"]==301 and status["active"]["over25"]==1
        assert status["entry"]==dict(present=1,over25=1,over50=1)
        assert status["pipeline"]==dict(buttonBatches=2,buttonMeanUs=7201,touchBatches=0,audioLost=1,audioRecovered=1,audioLostTotal=2,audioRecoveredTotal=2,dxValid=0,dxBreaks=7,audioAgeUs=1204,hidAgeUs=82,submitAgeUs=11111,refreshAgeUs=130082)
        assert [replies[i]["error"]["code"] for i in (5,6,7,9,10)]==[-32602,-32602,-32002,-32700,-32600]
        assert expected==(cfg.read_bytes(),data.read_bytes())
        def trace(**kwargs):
            result=send(exe,rpc(3,"tools/call",name="frame_trace",arguments=kwargs))[0]
            return json.loads(result["result"]["content"][0]["text"])
        assert trace()==dict(available=False,reason="no_live_game")
        attempts=[{"after":-1},{"limit":49},{"before":"1"},{"after":1,"around":2},{"pid":128},{"limit":True},{"event":"private-path"}]
        rejected=send(exe,*(rpc(i,"tools/call",name="frame_trace",arguments=x) for i,x in enumerate(attempts)))
        assert len(rejected)==len(attempts) and all(x["error"]["code"]==-32602 for x in rejected)
        def check():
            return json.loads(send(exe,rpc(1,"tools/call",name="game_status"))[0]["result"]["content"][0]["text"])
        native=root/"logs"/"ame_kernel.log"
        sample="[0300.140][T:30] [Cadence] pid=128 sequence=3501 samples=300 over25=1 pairs=250 gaps=2 multi=13 stale=37 lag=4 lead=3 extra=8765\n"
        native.write_text("private ignored\n"*4000+sample,encoding="utf8")
        assert check()["cadence"]==dict(sequence=3501,samples=300,over25=1,pairs=250,gaps=2,multi=13,stale=37,lag=4,lead=3)
        native.write_text(sample.replace("pid=128","pid=1280")+"[unrelated] "+sample+sample.rstrip(),encoding="utf8")
        assert "cadence" not in check()
        layered=source+''.join(map(record,[
            "[Visit] ready=21 page=6 active=6 live=2 screen=ResultProcess",
            "[Flow] PhotoEditProcess",
            "[Visit] ready=22 page=99 active=99 live=2 screen=PhotoEditProcess",
            "[Flow] UserNewItemListDLProcess",
            "[Visit] retired=21 page=6 active=99 live=1 current=22"]))
        data.write_text(layered,encoding="utf8")
        display=check()
        assert display["phase"]=="PhotoEditProcess" and display["screenId"]==22
        assert display["lastProcess"]=="UserNewItemListDLProcess" and display["page"]["ready"]==22
        data.write_text(layered+record("[Visit] retired=22 page=99 active=99 live=0 current=0"),encoding="utf8")
        assert "phase" not in check()
        data.write_text(source+record("[Flow] TrackStartProcess"),encoding="utf8")
        new=check()
        assert new["phase"]=="TrackStartProcess" and not set(new)&{"timing","entry","active","pipeline","track","intro","play","result","focus","motion"}
        data.write_text(source+record("[Flow] MusicSelectProcess"),encoding="utf8")
        assert "selection" not in check()
        data.write_text(header+"private-ignored\n"*25000+record("[Flow] EntryProcess"),encoding="utf8")
        assert check()["phase"]=="EntryProcess"
        data.write_text(record("[Flow] GameProcess"),encoding="utf8")
        assert "phase" not in check()
        data.unlink()
        assert check()["session"]=="none"
        # Use a second read-only MCP instance as an inert, pipe-bound process.
        # Exercise ownership checks during creation, log rotation and exit.
        (root/"slot").mkdir()
        child=root/"slot"/"Sinmai.exe"
        shutil.copyfile(exe,child)
        with subprocess.Popen([str(child),"--mcp"],stdin=subprocess.PIPE,stdout=subprocess.PIPE,
                              stderr=subprocess.PIPE,creationflags=subprocess.CREATE_NO_WINDOW) as other:
            try:
                data.write_text(source,encoding="utf8")
                pending=check()
                assert pending["running"] and pending["session"]=="starting" and "phase" not in pending
                data.write_text(source.replace("PID=128","PID="+str(other.pid)),encoding="utf8")
                live=check()
                assert live["session"]=="live" and live["mods"]["active"]==5
                assert trace()["available"] is False
                with mmap.mmap(-1,64+48*65536,tagname=r"Local\AmeFrames."+str(other.pid)) as mem:
                    assert trace()["reason"]=="layout"
                    struct.pack_into("<4I3Q2I2Q",mem,0,0x31454D41,1,48,65536,10**7,65539,1,other.pid,0,50000,0)
                    def write(i,k,*v):
                        struct.pack_into("<Qqq6I",mem,64+((i-1)%65536)*48,i,80000,61000,k,*v)
                    for i in range(65480,65537):
                        write(i,10,71,16667,14500,7,16666)
                    write(65524,14,20000,1200,0,0,0)
                    write(65525,33,14000,0,0,0,0)
                    write(65526,13,71,20,16100,21,1)
                    write(65527,16,71,200,15900,0,0)
                    write(65528,22,9,38,0,0,0)
                    struct.pack_into("<Qqq6I",mem,64+65528*48,65529,80001,0,22,10,39,0,0,0)
                    empty,missingWrite=trace(after=65527,limit=2)["events"]
                    assert empty==dict(kind="audio_empty",stream=9,emptyPolls=38,lastWriteUs=1100,tUs=3000,id=65528)
                    assert missingWrite["stream"]==10 and missingWrite["lastWriteUs"] is None
                    write(65532,8,3120,2**32-1,2521,3581,39011)
                    write(65530,16,17,12,11838,1,8)
                    write(65531,16,18,21,2**32-1,2,31)
                    parts,missing=trace(after=65529,limit=2)["events"]
                    assert parts["kind"]=="portal_parts" and parts["frame"]==17 and parts["flushUs"]==12
                    assert parts["previousTailUs"]==8 and parts["vblankStartUs"]==1100 and parts["vblankUs"]==11838
                    assert missing["vblankUs"] is None
                    write(65533,34,2011,0,0,0,0)
                    health,counter=trace(after=65531,limit=2)["events"]
                    assert health["kind"]=="memory" and health["availableMiB"]==3120 and health["commitMiB"] is None
                    assert health["workingMiB"]==2521 and health["privateMiB"]==3581 and health["faults"]==39011
                    assert counter["kind"]=="hid_counter" and counter["reports"]==2011
                    write(65534,6,71,2**32-513000,2**32-510000,1,0)
                    note=trace(after=65533,limit=1)["events"][0]
                    assert note["kind"]=="motion" and note["chartUs"]==-513000 and note["drawUs"]==-510000
                    write(65537,20,9,19,2,100,0)
                    write(65538,30,6,0,0,0,0)
                    write(65539,1,1020,16661,80,1,0)
                    a=trace(after=65536)
                    assert a["first"]==4 and a["gaps"]==0 and a["lost"]==1
                    assert a["events"][0]["positionUs"]==2**33+19 and a["events"][0]["sampleUs"]==1100
                    assert a["events"][1]["touchDown"] and a["events"][1]["buttonUp"]
                    assert a["events"][-1]["tUs"]==3000 and a["events"][-1]["handlerUs"]==80
                    assert len(trace(limit=48,before=65537)["events"])==48
                    assert trace(around=65537,limit=3)["events"][1]["kind"]=="audio"
                    assert trace(after=0,limit=2)["overwritten"]==3
                    assert trace(slowUs=25000)["match"] is None
                    assert trace(slowUs=16000)["match"]==65539
                    assert trace(slowUs=16665)["match"]==65536
                    trace_tool=runpy.run_path(str(binary.parents[1]/"tools"/"AmeTrace.py"))
                    with trace_tool["mcp"](root) as reader:
                        reason=trace_tool["recent"](reader,None,16665)
                        assert reason["available"] and reason["event"]==65536
                        assert reason["emptyPadding"]["inInterval"]==2 and reason["emptyPadding"]["observed"]==2
                        assert reason["emptyPadding"]["samples"][0]["lastWriteUs"]==1100
                        assert reason["emptyPadding"]["samples"][1]["lastWriteUs"] is None
                        assert reason["audioClock"][0]["stream"]==9 and reason["audioClock"][0]["positionUs"]==2**33+19
                        assert reason["mainThreadWindows"][0]["mainThreadUs"]==1200 and reason["reportGap"]["us"]==14000
                        assert reason["submission"]["parts"]["vblankUs"]==15900
                        assert reason["memory"]["after"]["workingMiB"]==2521
                        main=trace_tool["recent"](reader,65539,0)
                        assert main["adjacentSubmissions"][-1]["vblankUs"]==15900
                        assert main["emptyPadding"]["inInterval"]==2
                        assert reason["window"]["gaps"]>0
                        assert not trace_tool["recent"](reader,1,0)["available"]
                        assert reader.page(limit=1)["streamKey"]==reader.key
                        struct.pack_into("<Q",mem,48,50004)
                        try:reader.page(limit=1)
                        except trace_tool["SessionEnded"]:pass
                        else:raise AssertionError("accepted a different ring")
                        struct.pack_into("<Q",mem,48,50000)
                    struct.pack_into("<Q",mem,64,2**63+65537)
                    assert trace(after=65536)["gaps"]==1
                    write(65538,5000,10,0,0,0,0)
                    assert trace(after=65536)["gaps"]==2
                    assert not trace(after=65539)["events"]
            finally:
                other.communicate(timeout=12)
        assert check()["session"]=="previous"
        print("PASS MCP start, ownership, rotation, privacy, controls rejected, phases, mods and jackets")
if __name__=="__main__":
    main()
