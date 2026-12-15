"""Disposable Windows library tests. No games are run, media and settings are fixtures."""
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import os

def put(path,value=b"item"):
    path.parent.mkdir(exist_ok=True,parents=True)
    path.write_bytes(value)

def song(pack,i,content=b"test-01",music=b"audio",title='A',custom=True):
    folder=pack/'music'/('music%06d'%i)
    put(folder/'test.ma2',content)
    xml=f'<MusicData><name><str>{title}</str><id>{i}</id></name><notesData><Notes><file><path>test.ma2</path></file></Notes></notesData></MusicData>'
    put(folder/'Music.xml',xml.encode())
    if custom:
        for ext in ('acb','awb'):put(pack/'SoundData'/('music%06d.'%(i%10000)+ext),music)
    return folder

def main():
    count=int(sys.argv[1]) if len(sys.argv)>1 else 1000
    dist=Path(__file__).resolve().parents[1]/"dist"
    with tempfile.TemporaryDirectory(prefix="ame-index-") as tmp:
        root=Path(tmp)
        exe=root/'AmeLauncher.exe'
        shutil.copyfile(dist/exe.name,exe)
        (root/'runtime').mkdir()
        game=root/'game'
        library=root/'charts/Sinmai_Data/StreamingAssets/A950'
        for path in ['Sinmai.exe','Sinmai_Data/Managed/Assembly-CSharp.dll','Sinmai_Data/Managed/AMDaemon.NET.dll']:
            put(game/path)
        cfg=json.dumps({'cartridgePath':str(game),'customFlag':'preserve-this'}).encode('utf8')
        put(root/'ame.json',cfg)
        def run(*args,fail=False):
            cp=subprocess.run([str(exe),'--library',*map(str,args)],cwd=root,capture_output=True,timeout=180)
            assert (cp.returncode==2 if fail else cp.returncode==0),(cp.returncode,cp.stdout[:256],cp.stderr[:256])
            obj=json.loads(cp.stdout)
            if fail:return
            assert obj["ok"]
            return obj["data"]
        for n in range(count):
            song(game/'Sinmai_Data/StreamingAssets/A000',30000+n,custom=False)
        one=song(library,5055)
        two=song(library,5056,b"test-02")
        three=song(library,5057,b"test-02",b"other")
        put(library/'music/music007089/Music.xml',b"<!bad")
        cold=run('status')
        assert cold["songs"]==count+3 and cold["issues"]==1 and cold["hits"]==0,cold
        warm=run('status')
        assert warm["hits"]==count+3 and warm["misses"]==1,warm
        # A fresh library need not open every stock chart to reserve IDs.
        # Only a requested track or a full verify should read its music data.
        stock=game/'Sinmai_Data/StreamingAssets/A000/music/music030000/test.ma2'
        if count:
            base=run("practice",30000,0,42)
            assert base["identity"]=="game1-030000" and base["version"].startswith("v1-")
            assert base["levels"][0]["progress"]["lastBar"]==42
            assert run("favorite",30000,"on")["version"]==base["version"]
            stamp=stock.stat()
            put(stock,b"test-02")
            os.utime(stock,ns=(stamp.st_atime_ns,stamp.st_mtime_ns))
            diff=run("show",30000)
            assert diff["identity"]==base["identity"] and diff["version"]!=base["version"]
            assert diff["favorite"] and diff["levels"][0]["progress"] is None
            assert next(row for row in run("list") if row["id"]==30000)["version"]==diff["version"]
            put(stock,b"test-01")
            assert run("show",30000)["levels"][0]["progress"]["lastBar"]==42
        a=run("favorite",5055,"on")
        assert a['favorite']
        b=run("practice",5055,0,127)
        assert b["levels"][0]["progress"]["lastBar"]==127
        v=run("show",5056)
        assert v['favorite'] and v['version']!=a['version'] and v['levels'][0]['progress'] is None
        assert run("show",5057)["identity"]!=v["identity"]
        f=one/'test.ma2'
        times=f.stat()
        put(f,b"test-03")
        os.utime(f,ns=(times.st_atime_ns,times.st_mtime_ns))
        s=run("status")
        assert s["hits"]==count+2 and s["misses"]==2,s
        c=run('show',5055)
        assert c["favorite"] and c["version"]!=a["version"] and c["levels"][0]["progress"] is None
        put(f,b"test-01")
        put(one/"Music.xml",(one/"Music.xml").read_bytes().replace(b"5055",b"8055"))
        one.rename(one.with_name("music008055"))
        for ext in ('acb','awb'):
            original=library/"SoundData"/("music005055."+ext)
            original.rename(original.with_name("music008055."+ext))
        restored=run("show",8055)
        assert restored["version"]==a["version"] and restored["favorite"]
        assert restored["levels"][0]["progress"]["starts"]==1
        song(library,8056)
        assert run('status')['distinct']==count+3
        cache=root/'cache/catalog-v2.bin'
        put(cache,b"\x04broken")
        rebuilt=run("status")
        assert rebuilt["hits"]==0 and rebuilt["songs"]==count+4 and rebuilt["unavailable"]
        assert run("status")["hits"]==count+4
        verified=run('verify')
        assert verified["hits"]==0 and verified["issues"]==1
        put(library/'music/music007089/Music.xml',b'<MusicData><disable>true</disable></MusicData>')
        assert run("status")["issues"]==0
        conflict=song(library,50000,title="collision")
        # id%10000=0 is illegal. Other cue collisions must never hide a stock song.
        assert run('status')['issues']==1
        put(conflict/'Music.xml',b'<MusicData><disable>true</disable></MusicData>')
        collision=song(library,30001,title="collision")
        assert run('show',30001)['title']=="A"
        assert run('status')['issues']==1
        put(collision/'Music.xml',b'<MusicData><disable>true</disable></MusicData>')
        repeated=song(library,18055,title="ambiguous")
        assert run('status')['issues']==2
        run("show",8055,fail=True)
        put(repeated/'Music.xml',b'<MusicData><disable>true</disable></MusicData>')
        assert run('status')['issues']==0
        assert run('show',8055)['favorite']
        put(two/"test.ma2",b"")
        assert run('status')['issues']==1
        put(two/"test.ma2",b"test-02")
        assert run("status")['issues']==0
        run("practice",8055,9,1,fail=True)
        book=root/"personal/practice.json"
        assert b"preserve-this" not in book.read_bytes()
        put(book,b'{')
        run("practice",8055,0,8,fail=True)
        assert book.read_bytes()==b'{' and (root/'ame.json').read_bytes()==cfg
        assert book.with_name("practice.json.previous").exists()
        print("PASS",count,"base, 5 local, cached/verified, duplicate, moved ID, edited timestamp, versions, invalid XML, history, settings and recovery")

if __name__=='__main__':main()
