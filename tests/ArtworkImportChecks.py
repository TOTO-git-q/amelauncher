"""Isolated project import. Requires a configured local installation and a test
folder with maidata.txt + track.wav. The source and installation are read only."""
import sys, runpy, shutil, struct, zlib, tempfile
from pathlib import Path
base=Path(__file__).resolve().parents[1]
studio=runpy.run_path(str(base/'tools'/'AmeStudio.py'))
cli=studio['cli']
digest=studio['digest']

def fixture(rgb):
    def chunk(key,data):
        return struct.pack('>I',len(data))+key+data+struct.pack('>I',zlib.crc32(key+data))
    return (b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',2,2,8,2,0,0,0))+
            chunk(b'IDAT',zlib.compress((b'\0'+bytes(rgb)*2)*2))+chunk(b'IEND',b''))

def check(source,work):
    draft=work/'draft'
    draft.mkdir()
    for name in ('maidata.txt','track.wav'):shutil.copyfile(source/name,draft/name)
    dest,record=studio['prepare'](base/'dist',draft,work/'isolated')
    assert not (dest/'slot').exists()
    assert studio['result'](dest,record)['observation']=='no-track'
    cue=record['song']%10000
    pack=dest/'charts'/'Sinmai_Data'/'StreamingAssets'/'A950'
    pictures=pack/'AssetBundleImages'
    big=pictures/'jacket'/('ui_jacket_%06d.png'%cue)
    small=pictures/'jacket_s'/('ui_jacket_%06d_s.png'%cue)
    old=[digest(big),digest(small)]
    songfiles={p:digest(p) for name in ('SoundData','music') for p in (pack/name).rglob('*') if p.is_file()}
    assert len(songfiles)>=4
    def repeat(expected,selected=draft):
        data=cli(dest,'--library','import',selected)
        assert [data[k] for k in ('added','duplicates','issues','covers')]==[0,1,0,expected],data
        assert all(digest(p)==saved for p,saved in songfiles.items())
        assert not data['imported']
    repeat(0)
    art=draft/'cover.png'
    art.write_bytes(fixture((90,185,64)))
    repeat(1)
    new=[digest(big),digest(small)]
    assert all(a!=b for a,b in zip(old,new))
    assert [struct.unpack('>I',p.read_bytes()[16:20])[0] for p in (big,small)]==[400,200]
    repeat(0)
    small.unlink()
    repeat(1)
    assert digest(small)==new[1]
    explicit=fixture((70,240,240))
    small.write_bytes(explicit)
    art.write_bytes(fixture((240,70,70)))
    repeat(0)
    assert digest(big)==new[0] and small.read_bytes()==explicit
    other=work/'other'
    for name in ('SoundData','music','AssetBundleImages'):shutil.copytree(pack/name,other/name)
    for filename in (small,big):filename.unlink()
    bundle=big.with_suffix('.ab')
    bundle.write_bytes(b'untouched test asset')
    repeat(0)
    assert not small.exists() and not big.exists() and bundle.read_bytes()==b'untouched test asset'
    bundle.unlink()
    repeat(1,other/'music')
    assert small.is_file() and big.is_file()
    assert cli(dest,'--library','show',str(record['song']))['version']==record['version']
    print('PASS two sizes, missing file, placeholder, explicit art, bundle, XML reimport, same notes, sound and revision, no-game MCP')

if __name__=='__main__':
    with tempfile.TemporaryDirectory(prefix='ame-cover-') as temp:
        check(Path(sys.argv[1]),Path(temp))
