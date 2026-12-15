"""Read timing data from a running AME using its local, read-only MCP server.
A snapshot uses only the bounded ring. No screen capture or account access.
"""
import argparse
import contextlib
import json
import queue
import re
import runpy
import subprocess
import sys
import threading
import time
from pathlib import Path

HERE=Path(__file__).resolve().parent
REPORT=runpy.run_path(str(HERE/'TraceReport.py'))
MAX_ROWS=1200000
CAPACITY=65536
LIMIT=48
KINDS=set("update visit song cleanup unity motion work present gpu refresh rotate cpu deadline portal_parts audio audio_unavailable audio_empty report button touch report_gap memory hid_counter".split())
FIELDS=set(("id tUs index intervalUs handlerUs foreground visit page ready setupUs stage elapsedUs frame unityFrame "
    "chartUs drawUs mode job collections count startUs producerUs submitted portal immediate periodUs rotationUs "
    "syncUs presents refreshes status recordUs waitUs callUs valid mainThreadUs previousUs ageUs scanLine queryUs "
    "sampleUs stream positionUs frames emptyPolls lastWriteUs buttonDown buttonUp touchDown touchUp reportUs sampleWaitUs "
    "reports availableMiB commitMiB workingMiB privateMiB faults vblankStartUs flushUs vblankUs previousPostUs previousTailUs").split())

class SessionEnded(ValueError):
    pass


def receive(pipe,mail):
    try:
        while True:
            line=pipe.readline(65537)
            mail.put(line,timeout=2)
            if not line or len(line)>65536:return
    except (ValueError,OSError,queue.Full):
        return


@contextlib.contextmanager
def mcp(dist):
    # A separate, short-lived stdio client. No game or launcher UI is started.
    with subprocess.Popen([str(dist/'AmeLauncher.exe'),'--mcp'],cwd=dist,
            stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.DEVNULL) as proc:
        mail=queue.Queue(maxsize=2)
        thread=threading.Thread(target=receive,args=(proc.stdout,mail),daemon=True)
        thread.start()
        serial=0
        def rpc(method,args,notify=False):
            nonlocal serial
            request=dict(jsonrpc="2.0",method=method,params=args)
            if not notify:
                serial+=1
                request["id"]=serial
            proc.stdin.write(json.dumps(request).encode("ascii")+b"\n")
            proc.stdin.flush()
            if notify:return
            try:line=mail.get(timeout=10)
            except queue.Empty:raise SessionEnded("本机 MCP 响应超时") from None
            if not line or len(line)>65536:raise SessionEnded("本机 MCP 已断开或消息过长")
            reply=json.loads(line)
            if reply.get("id")!=serial or "result" not in reply:raise SessionEnded("本机 MCP 未返回有效结果")
            return reply["result"]
        try:
            status=rpc("initialize",dict(protocolVersion="2025-06-18",capabilities={},
                          clientInfo=dict(name="ame-trace",version="1")))
            if status.get("serverInfo",{}).get("name")!="AmeLauncher":raise ValueError("未连到当前 AME")
            rpc("notifications/initialized",{},True)
            def read(**options):
                response=rpc("tools/call",dict(name="frame_trace",arguments=options))
                if response.get("isError"):raise ValueError("这个版本不能读取时间轴")
                return json.loads(response["content"][0]["text"])
            yield Reader(read)
        finally:
            try:proc.stdin.close()
            except OSError:pass
            try:proc.wait(timeout=2)
            except subprocess.TimeoutExpired:
                proc.kill()
                proc.wait(timeout=4)
            thread.join(timeout=1)


def numeric(row):
    if row.get("kind") not in KINDS or not {"id","tUs"}<=row.keys():return False
    if type(row["id"]) is not int or type(row["tUs"]) is not int or row["tUs"]<0:return False
    return all(k in FIELDS and (v is None or type(v) in (int,bool)) for k,v in row.items() if k!="kind")


class Reader:
    """One cursor belongs to one live ring. Never join two process lifetimes."""
    def __init__(self,call):
        self.call=call
        self.key=None
        self.latest=0
        self.lost=0

    def page(self,**kwargs):
        page=self.call(**kwargs)
        if not page.get("available"):
            reason=page.get("reason")
            if reason not in ("no_live_game","no_trace","access","layout","header"):reason="unknown"
            raise SessionEnded("无可用的实时数据 · "+reason)
        key=page.get("streamKey","")
        if not re.fullmatch("[0-9a-f]{32}",key):raise ValueError("当前版本缺少时间轴会话标识")
        if (self.key and self.key!=key) or page["latest"]<self.latest:
            raise SessionEnded("游戏已重启，已停止读取上一局")
        self.latest=page["latest"]
        self.lost=page["lost"]
        self.key=key
        if (page["first"]!=max(1,self.latest-CAPACITY+1) or len(page["events"])>LIMIT or
            not all(numeric(r) for r in page["events"])):
            raise ValueError("数据格式与当前版本不匹配")
        return page

    def window(self,first,last):
        # Read in ID order. Measurements from different threads can have
        # slightly different completion order. Retry a busy slot once.
        cursor=first-1
        while cursor<last:
            take=min(LIMIT,last-cursor)
            page=self.page(after=cursor,limit=take)
            if page["gaps"]:
                time.sleep(.003)
                page=self.page(after=cursor,limit=take)
            if page["to"]<=cursor:
                raise SessionEnded("时间轴不可继续")
            stop=min(last,page["to"])
            for row in page["events"]:
                if row["id"]>last:break
                if row["id"]<=cursor or row["id"]>stop:raise ValueError("时间轴序号不连续")
                cursor=row["id"]
                yield row
            cursor=stop


def recent(reader,event,slow_us):
    opt={"around":event} if event else {"slowUs":slow_us}
    page=reader.page(limit=1,**opt)
    match=page.get("match")
    if not match or not page["first"]<=match<=page["latest"]:
        reason="overwritten" if match and match<page["first"] else "missing" if match else "no_slow_event"
        return dict(available=False,reason=reason,first=page["first"],latest=page["latest"],lost=reader.lost)
    # Include low-frequency CPU and headroom samples on either side. Always
    # bound the read, and report missing context when the ring has moved.
    first=max(page["first"],match-1536)
    last=min(page["latest"],match+1536)
    rows=list(reader.window(first,last))
    result=REPORT["explain"](rows,match)
    result["window"]=dict(first=first,last=last,gaps=last-first+1-len(rows),ringLost=reader.lost,
        prefixEvicted=page["first"]-1,liveTail=last==page["latest"])
    return result


def capture(reader,folder,seconds,new_only=False):
    page=reader.page(limit=1)
    start=page["latest"]+1 if new_only else page["first"]
    cursor=start-1
    end=time.monotonic()+seconds
    count=0
    stopped=None
    lost_at_start=reader.lost
    folder.mkdir(parents=True,exist_ok=False)
    with (folder/"events.jsonl").open("x",encoding="ascii",newline="\n") as output:
        try:
            while True:
                # Freeze one endpoint before paging. For longer observations
                # allow writers a few slots before the last drain.
                final=time.monotonic()>=end
                target=min(page["latest"]-(0 if final else 8),start-1+MAX_ROWS)
                for row in reader.window(cursor+1,target):
                    output.write(json.dumps(row,separators=(",",":"))+"\n")
                    count+=1
                cursor=max(cursor,target)
                output.flush()
                if cursor-start+1>=MAX_ROWS:
                    stopped="limit"
                    break
                if final:break
                time.sleep(max(0,min(45,end-time.monotonic())))
                page=reader.page(limit=1)
        except (SessionEnded,KeyboardInterrupt) as error:
            stopped="interrupted" if isinstance(error,KeyboardInterrupt) else "ended"
            # No further queries across a lost or restarted game.
            cursor=max(cursor,min(page["latest"],start-1+MAX_ROWS))
    meta=dict(schema=1,rows=count,first=start,last=cursor,omittedBefore=start-1,
              missing=cursor-start+1-count,producerLossBefore=lost_at_start,
              producerLossDuring=reader.lost-lost_at_start,stopped=stopped)
    with (folder/"capture.json").open("x",encoding="ascii") as f:json.dump(meta,f,indent=2)
    return meta


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("--dist",type=Path,default=HERE.parent/"dist")
    actions=p.add_subparsers(dest="command",required=True)
    near=actions.add_parser("recent",help="查找近期长帧或指定事件")
    what=near.add_mutually_exclusive_group()
    what.add_argument("--event",type=int)
    what.add_argument("--slow-us",type=int,default=25000)
    cap=actions.add_parser("capture",help="导出环内事件或从现在开始限时采集")
    cap.add_argument("folder",type=Path,help="新建目录，不会覆盖既有记录")
    cap.add_argument("--seconds",type=int,default=0)
    cap.add_argument("--new-only",action="store_true")
    args=p.parse_args()
    with mcp(args.dist.resolve()) as reader:
        if args.command=="recent":
            if args.event is not None and not 0<args.event<2**53:p.error("事件序号不正确")
            if not 1000<=args.slow_us<=10000000:p.error("阈值应为 1 毫秒到 10 秒")
            result=recent(reader,args.event,args.slow_us)
            complete=result["available"]
        else:
            if not int(args.new_only)<=args.seconds<=1800:p.error("最长 1800 秒，只读后续需要指定时长")
            result=capture(reader,args.folder,args.seconds,args.new_only)
            complete=result["rows"]>0 and not (result["missing"] or result["producerLossDuring"] or result["stopped"])
    print(json.dumps(result,ensure_ascii=False,indent=2))
    return 0 if complete else 3


if __name__=="__main__":
    try:
        sys.exit(main())
    except (OSError,KeyError,ValueError,TypeError,IndexError,subprocess.SubprocessError) as error:
        message=str(error) if type(error) in (SessionEnded,ValueError) else "本机服务或输出目录不可用"
        print("未完成 · "+message,file=sys.stderr)
        sys.exit(3)
