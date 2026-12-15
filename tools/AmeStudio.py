"""Offline workshop for local chart drafts and declarative AME themes. Python 3.10+."""
import argparse, base64, datetime, hashlib, html, json, math, re, shutil, stat, subprocess, sys, wave
from pathlib import Path

HOME=Path(__file__).resolve().parents[1]
EXE="AmeLauncher.exe"
# Nothing from profiles, saves, charts, mods, slot, logs or current player identity.
CODE=[EXE,"Microsoft.Web.WebView2.Core.dll","Microsoft.Web.WebView2.WinForms.dll","WebView2Loader.dll","SinChart.dll","SinMod.Core.dll"]+[
    "runtime/"+item for item in ("ame_kernel.dll","ame_watchdog.exe","AmeRuntime.dll","Ame.Api.dll","SinMod.Api.dll",
    "0Harmony.dll","Mono.Cecil.dll","MonoMod.Utils.dll","MonoMod.RuntimeDetour.dll")]
def read(path,limit):
    if path.stat().st_size>limit:raise ValueError("文件超过读取上限")
    return path.read_bytes()
def safe(path):
    if path.is_symlink() or getattr(path.lstat(),"st_file_attributes",0)&stat.FILE_ATTRIBUTE_REPARSE_POINT:
        raise ValueError("请使用普通文件和目录")
    return path
def data(file):
    return json.loads(read(safe(file),4*1024*1024).decode('utf-8-sig'))
def digest(file):
    h=hashlib.sha256()
    with safe(file).open("rb") as f:
        for block in iter(lambda:f.read(262144),b""):h.update(block)
    return h.hexdigest()
def write(file,payload):
    with file.open("x",encoding="utf-8") as f:
        f.write(payload if isinstance(payload,str) else json.dumps(payload,ensure_ascii=False,indent=2))
    return str(file)
def cli(dist,*args):
    run=subprocess.run([safe(dist/EXE),*args],cwd=dist,capture_output=True,timeout=300)
    obj=json.loads(run.stdout.decode("utf-8-sig"))
    if run.returncode or not obj["ok"]:raise ValueError(obj.get("error","启动器拒绝了操作"))
    return obj["data"]

def audio_length(file):
    if file.suffix.lower()!='.wav':
        return None
    try:
        with wave.open(str(safe(file)),'rb') as media:
            rate=media.getframerate()
            return round(media.getnframes()/rate,4) if rate else None
    except (OSError,EOFError,wave.Error):
        return None


def cue_marks(chart, offset, initial):
    """Index explicit simai subdivisions for listening. No judgement or re-encoding."""
    try:
        now=float(offset or 0)
        bpm=float(initial) if re.fullmatch(r'\d+(?:\.\d+)?',initial) else None
        step=seconds=last=None
        if not math.isfinite(now) or abs(now)>86400:return None
        points=[]
        last_mark=-1e9
        notes=re.sub(r'\|\|[^\n]*','',chart)
        # Timing constructs with unrecognized syntax must not fabricate note times.
        count=notes.count(',')
        if count>300000:return None
        for index,cell in enumerate(notes.split(',')):
            text=re.sub(r'\s+','',cell)
            while text.startswith(('(','{')):
                if text.startswith('('):
                    mark,stop,rest=text[1:].partition(')')
                    if not stop:return None
                    bpm=float(mark)
                    if not .1<=bpm<=9999:return None
                else:
                    mark,stop,rest=text[1:].partition('}')
                    if not stop:return None
                    seconds=step=None
                    if mark.startswith('#'):seconds=float(mark[1:])
                    else:step=float(mark)
                text=rest
            if text=='E':break
            if not text and index==count:break
            if any(ch in text for ch in '{}()'):return None
            span=seconds if seconds is not None else 240/(bpm*step) if bpm and step else None
            if not span or not 0<span<=120 or now>86400:return None
            if text:
                last=round(now,4)
                if now-last_mark>=8 and len(points)<256 and now>=0:
                    points.append(dict(start=last,cell=index+1))
                    last_mark=now
            now+=span
        if last is not None:return dict(lastHead=last,cues=points)
    except (ValueError,OverflowError,ZeroDivisionError):
        return None

def draft(folder):
    if folder.is_file() and folder.name.lower()=="maidata.txt":folder=folder.parent
    folder=safe(folder)
    source=safe(folder/'maidata.txt')
    song=read(source,4*1024*1024).decode("utf-8-sig")
    fields={m[1].lower():m[2].strip() for m in re.finditer(r'(?ms)^[ \t]*&(\w+)[ \t]*=(.*?)(?=^[ \t]*&\w+[ \t]*=|\Z)',song)}
    notes=[int(k.split("_")[1]) for k in fields if re.fullmatch(r"inote_[1-7]",k) and fields[k]]
    if not notes:raise ValueError("没有可读的 &inote 难度")
    files=[x for x in folder.iterdir() if x.is_file() and x.suffix.lower() in ('.wav','.mp3')]
    audio=next((x for stem in ("track","song","music","audio") for suffix in (".mp3",".wav")
             for x in files if x.name.lower()==stem+suffix),files[0] if len(files)==1 else None)
    if not audio:raise ValueError("请将音频命名为 track.mp3 或 track.wav")
    charts=[]
    length=audio_length(audio)
    problems=[]
    for i in sorted(notes):
        chart=fields["inote_"+str(i)]
        timing=cue_marks(chart,fields.get("first","0"),fields.get("wholebpm",""))
        if timing and length is not None and timing["lastHead"]>length+.1:
            problems.append(f'INOTE {i} 最晚起音约 {timing["lastHead"]:.2f} 秒，超出 {length:.2f} 秒的音频')
        charts.append(dict(timing=timing,inote=i,level=fields.get("lv_"+str(i),""),subdivisions=chart.count(","),
            bpms=re.findall(r"\((\d+(?:\.\d+)?)\)",chart)[:48],text=chart))
    key=hashlib.sha256((digest(source)+"/"+digest(audio)).encode()).hexdigest()
    return dict(schema=1,draft=key,audioSeconds=length,warnings=problems,title=fields.get("title") or "Untitled",artist=fields.get("artist",""),
        offset=fields.get("first","0"),bpm=fields.get("wholebpm",""),charts=charts),audio

def offline_config(dist):
    cfg=data(dist/'ame.json' if (dist/'ame.json').is_file() else dist.parent/'config'/'ame.json')
    # Rebuild every field from explicit, non-personal choices. No arbitrary plugin code.
    def subset(key,names):
        return {k:v for k,v in cfg.get(key,{}).items() if k in names and type(v) in (int,float,str,bool)}
    return dict(schemaVersion=1,cartridgePath=cfg["cartridgePath"],
        network=dict(mode="offline",server="127.0.0.1:1",aimeDb="127.0.0.1:1",useHttps=False),
        audio=subset("audio",("exclusiveWasapi","mode","bufferMs")),
        display=subset("display",("monitorIndex","width","height","singlePlayer","singularity","pacer",
            "exoskeletonV6","singularityTearing","targetDisplay","rtBoost")),
        timing=subset("timing",("adjustOffsetFrames","judgeOffsetFrames","touchOffsetMs")),
        gameplay=dict(scoreAutoSave=False,photoMode="off",freeplay=True,quickRetry=True,infiniteTime=True,
            infiniteFreedomTime=True,warningSkip=True,unlockAll=True,fastTrackSkip=True),
        pulse=subset("pulse",("keyboardMatrix","polarTouch")),mods={})
def prepare(dist,source,sandbox):
    source=safe(source).resolve(strict=True)
    config=offline_config(dist)
    # A new, exclusive folder for every run. Never reuse an old executable or link.
    if sandbox.exists(): raise ValueError("请为本次试玩指定一个全新目录")
    parent=safe(sandbox.parent).resolve(strict=True)
    for locked in [Path(config["cartridgePath"]).resolve(),source,dist.resolve()]:
        if parent==locked or locked in parent.parents: raise ValueError("试玩目录须与原盘、当前安装和原谱分开")
    target=parent/sandbox.name
    target.mkdir()
    dest=target/'dist'
    (dest/'runtime').mkdir(parents=True)
    (dest/'mods').mkdir()
    safe(dist/'runtime')
    for path in CODE:
        f=safe(dist/path)
        shutil.copyfile(f,dest/path)
        if digest(f)!=digest(dest/path):raise ValueError("试玩组件校验失败")
    write(dest/'ame.json',config)
    obj=cli(dest,"--library","import",source)
    if obj["added"]!=1 or obj["issues"]:raise ValueError("每次请只选一个可用的创作项目")
    track=obj["imported"][0]
    # Import verifies the staged notes and final sound files before the
    # atomic publication. Its receipt already identifies the installed chart.
    if not re.fullmatch('audio1-[0-9A-Fa-f]{64}',track['identity']) or not re.fullmatch('v1-[0-9A-Fa-f]{64}',track['version']):
        raise ValueError("未取得有效的导入指纹")
    record=dict(schema=1,version=track["version"],identity=track["identity"],song=track["id"],
                levels=track["levels"],build=digest(dest/"runtime"/"AmeRuntime.dll"))
    if source.is_dir() and (source/"maidata.txt").is_file():
        summary=draft(source)[0]
        record.update({k:summary[k] for k in ("draft","warnings","audioSeconds")})
    write(target/"rehearsal.json",record)
    return dest,record


def playtest(record,status):
    # A guest can close the window at title, change songs or leave a chart
    # early. Keep a valid draft receipt even when the song never started.
    def part(name):
        obj=status.get(name) if isinstance(status,dict) else None
        return obj if isinstance(obj,dict) else {}
    song=part("track").get("song")
    matched=type(song) is int and song==record["song"]
    report=dict(record,matched=matched)
    if not matched:
        report["observation"]="different-track" if type(song) is int else "no-track"
        return report
    for key in ("timing","active","focus","opening","remainder","collections"):
        report[key]={k:v for k,v in part(key).items() if type(v) in (int,float) and math.isfinite(v)}
    complete=report["timing"].get("complete")
    report["observation"]="finished" if complete==1 else "interrupted" if complete==0 else "track-seen"
    return report

def result(dest,record):
    # Query only our freshly built guest directly after it exits.
    request=[dict(jsonrpc="2.0",id=1,method="initialize",params=dict(protocolVersion="2025-06-18",
             capabilities={},clientInfo=dict(name="AmeStudio",version="1"))),
             dict(jsonrpc="2.0",method="notifications/initialized"),
             dict(jsonrpc="2.0",id=2,method="tools/call",params=dict(name="game_status",arguments={}))]
    proc=subprocess.run([dest/EXE,"--mcp"],input="".join(json.dumps(x)+"\n" for x in request).encode(),
                        cwd=dest,capture_output=True,check=True,timeout=10)
    status=json.loads(json.loads(proc.stdout.decode("utf-8-sig").splitlines()[-1])["result"]["content"][0]["text"])
    report=playtest(record,status)
    write(dest.parent/"playtest.json",report)
    return report

def feedback(folder,tag,bar,comment,output):
    if bar<0 or bar>999999 or len(comment)>640:raise ValueError("请检查小节号或批注")
    record=data(safe(folder)/'rehearsal.json')
    fixed={key:record[key] for key in ("version","identity","build","draft")
           if key in record and re.fullmatch(r"(?:v1-|audio1-|name1-|game1-)?[0-9a-fA-F]{6,64}",record[key])}
    if "version" not in fixed:raise ValueError("缺少演练版本")
    return write(output,dict(schema=1,**fixed,atBar=bar,tag=tag,note=comment,recordedUtc=datetime.datetime.now(
        datetime.timezone.utc).isoformat(timespec="seconds")))

def preview(source,output):
    info,audio=draft(source)
    esc=html.escape
    raw=base64.b64encode(read(audio,64*1024*1024)).decode("ascii")
    mime="wav" if audio.suffix.lower()==".wav" else "mpeg"
    sections=[]
    for c in info["charts"]:
        bpm=" → ".join(c["bpms"]) or info["bpm"]
        guide=c['timing']
        bars=[]
        if guide:
            for n in guide['cues']:
                when=n['start']
                mm,ss=divmod(when,60)
                bars.append(f'<button data-at="{when}" title="第 {n["cell"]} 格">{int(mm)}:{ss:04.1f}</button>')
            hint=f'<p data-last="{guide["lastHead"]}">最晚起音约 {guide["lastHead"]:.2f} 秒</p>'
        else:
            hint='<p>未解析全部时间标记，保留原文供核对。</p>'
        sections.append(f'<section><header><b>INOTE {c["inote"]}</b>　{esc(c["level"])}　·　{esc(bpm)} BPM</header>'
            +hint+'<nav>'+"".join(bars)+'</nav><details><summary>查看谱面原文</summary>'
            +f'<pre>{esc(c["text"])}</pre></details></section>')
    script="""const a=document.querySelector('audio');
function fit(){
 for(const el of document.querySelectorAll('[data-last]')){
   if(Number(el.dataset.last)>a.duration+.1){el.textContent='最晚起音晚于音频结尾，请检查偏移与音源长度。';el.className='warning'}
 }
 for(const b of document.querySelectorAll('[data-at]')) b.disabled=Number(b.dataset.at)>a.duration;
}
a.addEventListener('loadedmetadata',fit);
if(a.readyState>=1)fit();
document.addEventListener('click',e=>{
 const b=e.target.closest('[data-at]');if(!b || b.disabled)return;
 a.currentTime=Number(b.dataset.at);a.play().catch(()=>{});
});
a.addEventListener('timeupdate',()=>{
 for(const box of document.querySelectorAll('nav')){
   const all=Array.from(box.children);
   const target=all.filter(b=>Number(b.dataset.at)<=a.currentTime).pop();
   for(const b of all)b.classList.toggle('now',target===b);
 }
});"""
    pin=base64.b64encode(hashlib.sha256(script.encode('utf-8')).digest()).decode('ascii')
    page='''<!doctype html><html lang="zh-Hans"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; media-src data:; style-src 'unsafe-inline'; script-src 'sha256-SCRIPT'">
<title>AME · 分段试听</title><style>
html{background:#132532;color:#ecfaf6;font:17px/1.65 "Segoe UI","Microsoft Yahei",sans-serif}
body{max-width:820px;margin:8vh auto;padding:0 6vw}small,b{color:#8befd7;letter-spacing:.06em}
h1{font-size:clamp(28px,6vw,54px);line-height:1.2;margin:.5em 0 .1em;overflow-wrap:anywhere}
audio{width:100%;margin:1.7rem 0}section{border-top:1px solid #507079;padding:1.5rem 0}
pre{font:16px/1.9 Consolas,monospace;white-space:pre-wrap;word-break:break-all}
nav{display:flex;flex-wrap:wrap;gap:8px}button{border-radius:10px;padding:10px 14px;min-height:44px;color:#cdf4ef;
font:600 14px Consolas,monospace;cursor:pointer;background:#203b4e;border:1px solid #41697c}
button:disabled{opacity:.38;cursor:default}.now,button:not(:disabled):hover{background:#93ede1;color:#152934}
p,summary{font-size:15px;color:#b3cbd5}summary{margin-top:1em;cursor:pointer}.warning{color:#ffca82}
</style><small>AME　 /　 CHROMAI　　 LOCAL PREVIEW</small>'''.replace('SCRIPT',pin)
    page+=f'<h1>{esc(info["title"])}</h1><div>{esc(info["artist"])}　·　起始偏移 {esc(info["offset"])} s</div>'
    page+=f'<audio controls preload="metadata" src="data:audio/{mime};base64,{raw}"></audio>'
    page+='<p>点时间跳转试听。按谱面节拍估算起音，长按和滑键的尾部请在游戏里确认。</p>'
    return write(output,page+"".join(sections)+"<script>"+script+"</script></html>")

def theme_preview(dist,theme_id,out):
    # Validate with AME's real parser first. The preview deliberately uses
    # neutral wireframes. It contains no game images or captured player data.
    spec=cli(dist,"--theme","preview",theme_id)
    raw=data(dist/'themes'/theme_id/'theme.json')
    manifest={key.lower():v for key,v in raw.get('roles',{}).items()}
    names=["","分类卡片","选中框","标题","难度","背景","过场"]
    anchors=[None,(540,292),(540,440),(540,142),(540,142),(540,540),(540,540)]
    panels=[];details=[]
    for layer in spec['roles']:
        k=layer['key']
        r=layer["role"]
        x,y=anchors[k]
        ink=layer["color"] or "#ffffff"
        text=html.escape(layer["text"] or "")
        font=layer["font"] or "Segoe UI"
        if not re.fullmatch(r'[\w .-]{1,80}',font):font="Segoe UI"
        size=f'width:{layer["width"]}px;height:{layer["height"]}px;'
        position=f'left:{x+layer["x"]}px;top:{y-layer["y"]}px;--scale:{layer["scale"]};'
        style=f'--alpha:{layer["opacity"]};color:{ink};font:{layer["size"]}px &quot;{font}&quot;,sans-serif;'
        if layer["picture"]:
            asset=manifest[r.lower()]["image"]
            image=read(safe(dist/"themes"/theme_id/asset),8*1024*1024)
            text='<img alt="" src="data:image/png;base64,'+base64.b64encode(image).decode("ascii")+'">'
        elif not text:style+=f'background:{ink};'
        motion=f'--rise:{layer["rise"]}px;'
        if layer["fadeMs"]:
            motion+=f'animation:{"pass" if k==6 else "appear"} {max(1,layer["fadeMs"])*(2 if k==6 else 1)}ms both;'
        if layer["cycleMs"]:
            style+=f'animation:breathe {layer["cycleMs"]}ms ease-in-out infinite;'
        panels.append(f'<div class="a" style="{position+size+motion}"><div class="tag" style="{style}">{text}</div></div>')
        details.append(f'<li><span style="background:{ink}"></span><div><b>{names[k]}</b><br><code>{r}　{ink}</code></div>'
            f'<small>{layer["width"]} × {layer["height"]}<br>偏移 {layer["x"]} / {layer["y"]}</small></li>')
    markup='''<!doctype html><html lang="zh-Hans"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'">
<title>AME · 主题样张</title><style>
*{box-sizing:border-box}html{font:16px/1.6 "Segoe UI","Microsoft YaHei",sans-serif;background:#f7f8f9;color:#193747}
body{margin:0 auto;padding:5vh 4vw;max-width:1320px}
main{display:grid;grid-template-columns:1.5fr 1fr;gap:5vw;align-items:center}
aside{min-width:0}h1{font-size:clamp(30px,4vw,52px);line-height:1.15;margin:.5em 0 1em}p{font-size:14px}
strong{color:#24736d;font-size:14px;letter-spacing:.14em}li{list-style:none;display:flex;gap:16px;
align-items:center;border-top:1px solid #dce2e5;padding:13px 0}
li span{width:11px;height:36px;border:1px solid #0001;border-radius:4px}li small{text-align:right;margin-left:auto}
code,small,p{color:#55707a}figure{position:relative;margin:0;overflow:hidden;aspect-ratio:1;container-type:inline-size;border-radius:26px;
background:linear-gradient(155deg,#cae3e4,#f1f5f4 40%,#bddde2)}
.stage{position:absolute;width:1080px;height:1080px;transform-origin:0 0;
transform:scale(tan(atan2(100cqw,1080px)));color:#39516b}
.hint{position:absolute;text-align:center;background:#ffffffbf;box-shadow:0 14px 55px #163a5012;border-radius:30px}
h2{margin:0;font-size:42px;line-height:84px;top:100px;left:180px;width:720px}
nav{font-size:30px;line-height:88px;top:248px;left:170px;width:740px}
article{top:378px;left:245px;width:590px;height:124px;line-height:124px;font-size:38px}
.ring{width:612px;height:612px;position:absolute;border-radius:50%;left:234px;top:390px;
border:2px solid #fff8;box-shadow:inset 0 0 0 70px #fff4}
.a{position:absolute;transform:translate(-50%,-50%) scale(var(--scale));display:grid}
.tag{width:100%;height:100%;display:grid;place-items:center;opacity:var(--alpha)}img{width:100%;height:100%;object-fit:fill}
@keyframes appear{from{opacity:0;margin-top:var(--rise)}to{opacity:1;margin-top:0}}
@keyframes pass{0%,100%{opacity:0}50%{opacity:1}}
@keyframes breathe{25%{translate:0 calc(-1 * var(--rise))}75%{translate:0 var(--rise)}}
@media(prefers-reduced-motion:reduce){*{animation:none!important}}
@media(max-width:820px){main{grid-template-columns:1fr}}
</style><main><figure><div class="stage"><div class="ring"></div><h2 class="hint">标题　　　12 +</h2>
<nav class="hint">分类　 ·　 我的谱库　 ·　 收藏</nav><article class="hint">选择歌曲</article>'''
    markup+="".join(panels)+'</div></figure><aside><strong>AME　 /　 THEME PREVIEW</strong>'
    markup+=f'<h1>{html.escape(spec["name"])}</h1>'+"".join(details)
    markup+='<p>示意坐标用于检查颜色、字体与动效。游戏中的父节点、透明度和实际尺寸请在选曲时查看 MCP 的 game_status。</p></aside></main></html>'
    return write(out,markup)


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--dist',type=Path,default=HOME/'dist' if (HOME/'dist').is_dir() else HOME)
    actions=p.add_subparsers(dest="action",required=True)
    for command in ("analyze","listen","prepare","rehearse"):
        cmd=actions.add_parser(command)
        cmd.add_argument('source',type=Path)
        if command!="analyze":
            cmd.add_argument('out',type=Path,help="new HTML file" if command=="listen" else "new workspace folder")
    cmd=actions.add_parser("feedback")
    cmd.add_argument("session",type=Path)
    cmd.add_argument("out",type=Path)
    cmd.add_argument("--bar",type=int,required=True)
    cmd.add_argument("--tag",choices=("timing","layout","difficulty","reading","other"),required=True)
    cmd.add_argument("--note",default="")
    cmd=actions.add_parser("theme")
    cmd.add_argument("id")
    cmd.add_argument("out",type=Path)
    args=p.parse_args()
    dist=args.dist.resolve()
    if args.action=="analyze":return draft(args.source)[0]
    if args.action=="listen":return preview(args.source,args.out)
    if args.action=="theme":return theme_preview(dist,args.id,args.out)
    if args.action=="feedback":return feedback(args.session,args.tag,args.bar,args.note,args.out)
    dest,info=prepare(dist,args.source,args.out)
    if args.action=="prepare":return info
    for note in info.get('warnings',[]):print("请核对音源　"+note,flush=True)
    print("离线游客演练 · 自制谱编号",info["song"],"· 请选择游客并进入自制谱分类",flush=True)
    subprocess.run([dest/EXE,"--play"],cwd=dest,check=True)
    return result(dest,info)

if __name__=="__main__":
    try:
        print(json.dumps(main(),ensure_ascii=False,indent=2))
    except (OSError,ValueError,KeyError,subprocess.SubprocessError) as e:
        print("未完成 · "+str(e),file=sys.stderr)
        sys.exit(2)
