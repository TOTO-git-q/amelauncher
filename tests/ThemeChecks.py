"""Exercise the shipping serializer, path policy and local preference writer."""
import json, shutil, subprocess, tempfile, sys, struct, zlib, binascii
from pathlib import Path

root=Path(__file__).resolve().parents[1]
source=root/'dist'
def call(*args,bad=False):
    r=subprocess.run([str(app/'AmeLauncher.exe'),'--theme',*args],cwd=app,stdout=subprocess.PIPE,stderr=subprocess.PIPE,timeout=8)
    obj=json.loads(r.stdout.decode('utf-8-sig'))
    assert r.returncode==(2 if bad else 0) and obj["ok"]== (not bad),(args,obj,r.stderr[:160])
    return obj.get("data")

def png(width):
    def chunk(key,b):
        return struct.pack(">I",len(b))+key+b+struct.pack(">I",binascii.crc32(key+b)&0xffffffff)
    return b"\x89PNG\r\n\x1a\n"+chunk(b"IHDR",struct.pack(">IIBBBBB",width,1,8,6,0,0,0))+chunk(b"IDAT",zlib.compress(b"\0"*5))+chunk(b"IEND",b"")

with tempfile.TemporaryDirectory(prefix="ame-theme-") as tmp:
    app=Path(tmp)/'dist'
    (app/"runtime").mkdir(parents=True)
    for item in source.iterdir():
        if item.is_file() and item.suffix.lower() in ('.dll','.exe','.config') and not item.is_symlink():
            shutil.copyfile(item,app/item.name)
    (app/'ame.json').write_text('{}')
    folder=app/'themes'/'tideline'
    shutil.copytree(root/'themes'/'tideline',folder)
    page=call('preview','tideline')
    assert len(page['roles'])==6 and {i['key'] for i in page['roles']}==set(range(1,7))
    assert call('list')['preference']=='auto' and len(call('list')['themes'])==1
    assert call('select','tideline')['restart'] and call('list')['preference']=='tideline'
    assert call('check',folder)==page
    for name in ('..','unknown','../tideline','a:b','con','nul.test'):
        call('select',name,bad=True)
    assert call('list')['preference']=='tideline'
    invalid=app/'themes'/'example'
    invalid.mkdir()
    def write(**changes):
        data={'schema':1,'id':'example','name':'Example','roles':{'category':{'color':'#ABCDE0'}}}
        data.update(changes)
        (invalid/'theme.json').write_text(json.dumps(data),encoding='utf-8')
    for d in [dict(id='auto'),dict(id='off'),dict(schema=2),dict(roles={}),dict(roles={'5':{'color':'#ffff11'}}),
              dict(roles={'name':{'label':'N'}}),dict(roles={'selection':None}),dict(palette=[{}])]:
        write(**d)
        call('check',invalid,bad=True)
    for d in [dict(color='#notrgb'),dict(image='../tideline/theme.json'),dict(color='#111111',height=5000),
              dict(label='<font>',font='c:/'),dict(image='missing.png'),dict(label='x',cycleMs=5)]:
        write(roles={'category':d})
        call('check',invalid,bad=True)
    write(roles={'title':{'image':'item.png'}})
    image=invalid/'item.png'
    for b in (b'?',b'not a png'*22,png(100000)):
        image.write_bytes(b)
        call('check',invalid,bad=True)
    image.write_bytes(png(1))
    assert call('check',invalid)['pixels']==1
    write(textures='list.txt',palette=[{'from':30,'until':60,'to':90}])
    (invalid/'list.txt').write_text('; ignore\npanel1\npanel2\npanel2\n',encoding='utf-8')
    assert call('preview','example')['textures']==2
    assert call('select','off')['preference']=='off'
    assert call('select','auto')['preference']=='auto'
    assert (app/'ame.json').read_text()=='{}'
print('PASS themes, 6 anchors, palette, PNG budgets, invalid paths, missing assets, configuration unchanged')
