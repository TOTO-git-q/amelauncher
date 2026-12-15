"""Real package and recovery paths. A fresh dist, no game, network or user profile."""
import hashlib
import json
from pathlib import Path
import runpy
import shutil
import os
import subprocess
import sys
import tempfile
import zipfile

root = Path(__file__).resolve().parents[1]
care = root/'tools'/'AmeCare.py'
api = runpy.run_path(str(care))
installed = root/'dist'
fixtures = Path(tempfile.mkdtemp(prefix='care-',dir=os.environ.get('AME_TEST_TMP')))
src, dst = fixtures/'src'/'dist', fixtures/'dst'/'dist'
sha = api['digest']
pending = dst/'recovery'/'pending.json'
plugin = 'mods/hide-perfect-fx/'
info = plugin+'plugin.json'
assembly = plugin+'HidePerfectFx.dll'
datafile = 'personal/practice.json'
folder = api['PERSONAL']['LOCAL']
partner = api['PERSONAL']['PARTNER']
extras=('AssetBundleImages/jacket/ui_jacket_001234.png','AssetBundleImages/jacket_s/ui_jacket_001234_s.jpg',
    'AssetBundleImages/jacket/ui_jacket_005001.ab','MovieData/001234.dat','MovieData/001234.mp4',
    'music/music101234/101234_03_L.ma2','music/music101234/101234_03_R.ma2',
    'musicGenre/musicGenre000150/MusicGenre.xml')


def command(*args, dist=dst, ok=True):
    p = subprocess.run([sys.executable, '-I','-B','-X','utf8',care,'--dist',dist,*args],
                       capture_output=True,timeout=90,stdin=subprocess.DEVNULL)
    assert p.stdout and not p.stderr, p.stderr[:300]
    result = json.loads(p.stdout.decode('utf-8'))
    assert result['ok'] == ok and ((p.returncode == 0) == ok), result
    return result['data'] if ok else result['reason']


def put(path, content):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(content if isinstance(content,bytes) else api['encode'](content))


def reject(fn):
    try:
        fn()
    except (KeyError, ValueError, OSError, zipfile.BadZipFile):
        return
    raise AssertionError('must reject')


def init():
    for base in (src,dst):
        for rel in sorted(api['CORE'] | {info, assembly}):
            (base/rel).parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(installed/rel,base/rel)
        put(base/'ame.json',dict(cartridgePath='',aime=dict(cards=[dict(accessCode='private-test-code')]),
            gameplay=dict(quickRetry=base==src,scoreAutoSave=base==dst,freeplay=True,photoMode='off'),
            visuals=dict(statusStrip=False), timing=dict(judgeOffsetFrames=9),
            network=dict(mode='offline',server='local.private.test'), future='untouched'))
    for rel in ('saves/example.bin','personal/devices.json','logs/raw.log','slot/ignored','mods/unknown/inject.dll',
                'charts/ignored.iso','charts/portable.exe','personal/practice.json.previous'):
        put(src/rel,b'local-only')
    put(src/datafile,dict(schema=1, favorites=['audio1-'+'f'*64,'game1-100004'],extra='private-test-code',
        charts={'B'*64:dict(starts=9,lastBar=20,editedUtc=12345678912345678,extra='private-test-code')}))
    put(src/'personal/theme.txt',b'tideline')
    theme = 'themes/tideline/theme.json'
    put(src/theme,(installed/theme).read_bytes())
    put(src/(folder+'music/music101234/101234_03.ma2'),b'owned-custom')
    put(src/(folder+'SoundData/music101234.awb'),b'owned-custom-audio')
    put(src/(folder+'.ame-library'),b'1')
    for n in extras:
        put(src/(folder+n),b'owned-'+n.encode())
    put(src/(partner+'settings.ini'),b"selectView = true\nhttp = private-test-code\n# private-test-code\n")
    put(src/(partner+'hiyori/partner.ini'),b"model = model/Test.model3.json\nidle = Idle\n")
    put(src/(partner+'hiyori/model/Test.model3.json'),dict(FileReferences=dict(Moc="a.moc3")))
    put(src/(partner+'hiyori/model/a.moc3'),b'owned-model')
    put(src/(partner+'example.exe'),b'private-test-code')
    put(src/'charts/disabled',b'true')


def check_updates():
    initial = command('doctor')
    assert initial['components'] and not initial['ready'] and initial['mods']['packages'][0]['binary'], initial
    bundle = fixtures/'program.zip'
    before = (dst/info).read_bytes()
    manifest = json.loads(before)
    manifest['version']='1.3.0'
    put(src/info,manifest)
    result = command('backup',bundle,dist=src)
    assert result['files'] == len(api['CORE']) + 2
    pin = sha(bundle)
    assert pin == result['sha256']
    with zipfile.ZipFile(bundle) as z:
        assert sorted(z.namelist()) == sorted(['manifest.json']+['files/'+f for f in (api['CORE']|{info,assembly})])
    command('update',bundle,'--sha256','0'*64,ok=False)
    assert command('update',bundle,'--sha256',pin,'--dry-run')['files']==1 and (dst/info).read_bytes()==before
    ok = command('update',bundle,'--sha256',pin)
    assert ok['files']==1 and command('doctor')['mods']['packages'][0]['version']=='1.3.0'
    assert command('update',bundle,'--sha256',pin)['unchanged']
    assert command('history')['versions'][0]['id']==ok['id'] and not pending.exists()
    command('rollback','--plugin','hide-perfect-fx')
    assert (dst/info).read_bytes()==before
    command('rollback')
    assert sha(dst/info)==sha(src/info)
    put(dst/info,b'changed while not running')
    command('rollback',ok=False)
    assert not pending.exists() and (dst/info).read_bytes().startswith(b'changed')
    put(dst/info,before)
    put(src/assembly,b'this file is not a plugin')
    damaged=fixtures/'corrupt.zip'
    command('backup',damaged,'--plugin','hide-perfect-fx',dist=src)
    old=sha(dst/assembly)
    why=command('update',damaged,'--sha256',sha(damaged),ok=False)
    assert '插件' in why, why
    assert sha(dst/assembly)==old and (dst/info).read_bytes()==before and not pending.exists()
    print('PASS trusted hash, full and single-plugin packages, idempotence, stale change, backup and failed startup rollback')


def check_crash():
    # Stop between two commits by leaving the same durable record the writer produces.
    base = dst/'recovery'/api['tagged']()
    before=(dst/info).read_bytes()
    put(base/'before'/info,before)
    after=before+b'\n'
    put(dst/info,after)
    added='mods/ngo-style/theme.json'
    put(dst/added,b'new')
    manifest=dict(id=base.name,kind='program',format=1,
        changes={info:[sha(base/'before'/info),sha(dst/info)], added:[None,sha(dst/added)]})
    put(base/'restore.json',manifest)
    put(pending,dict(id=base.name,sha256=sha(base/'restore.json')))
    assert command('doctor')['pendingUpdate']
    command('backup',fixtures/'pending.zip',ok=False)
    cli=subprocess.run([dst/'AmeLauncher.exe','--theme','select','off'],cwd=dst,capture_output=True,timeout=20)
    assert cli.returncode==2 and not (dst/'personal/theme.txt').exists()
    put(base/'before'/info,b'tampered')
    command('recover',ok=False)
    assert pending.is_file() and (dst/added).exists() and (dst/info).read_bytes()==after
    put(base/'before'/info,before)
    assert command('recover')['files']==2
    assert not command('recover')['recovered'] and not (dst/added).exists()
    assert (dst/info).read_bytes()==before and not command('doctor')['pendingUpdate']
    print('PASS interrupted transaction guard, corrupted backup, precise undo, idempotent replay')


def check_transfer():
    original = (dst/'ame.json').read_bytes()
    bundle = fixtures/'personal.zip'
    report=command('export',bundle,dist=src)
    assert report['private']
    pin=sha(bundle)
    with zipfile.ZipFile(bundle) as archive:
        for name in archive.namelist():
            assert not name.endswith(('.previous','.exe','.dll','ame.json','devices.json'))
            content=archive.read(name)
            assert b'private-test-code' not in content and b'local.private.test' not in content and b'local-only' not in content
    command('update',bundle,'--sha256',pin,ok=False)
    assert command('import',bundle,'--sha256',pin,'--dry-run')['files']>=10
    result=command('import',bundle,'--sha256',pin)
    assert (dst/'ame.json').read_bytes()==original and not (dst/'personal/devices.json').exists()
    assert (dst/(folder+'music/music101234/101234_03.ma2')).read_bytes()==b'owned-custom'
    for n in extras:
        assert (dst/(folder+n)).read_bytes()==b'owned-'+n.encode()
    assert json.loads((dst/datafile).read_bytes())['charts']['B'*64]['lastBar']==20
    assert (dst/'personal/theme.txt').read_text()=='tideline'
    assert not (dst/(partner+'example.exe')).exists()
    assert command('import',bundle,'--sha256',pin)['unchanged']
    assert command('apply-preferences','--dry-run')['changes']==1
    reply=command('apply-preferences')
    assert (dst/reply['backup']).read_bytes()==original
    expected=json.loads(original)
    expected['gameplay']['quickRetry']=True
    assert json.loads((dst/'ame.json').read_bytes())==expected
    put(dst/datafile,b'newer local notes')
    command('import',bundle,'--sha256',pin,ok=False)
    assert (dst/datafile).read_bytes()==b'newer local notes'
    command('import',bundle,'--sha256',pin,'--replace')
    command('rollback','--personal')
    assert (dst/datafile).read_bytes()==b'newer local notes'
    command('rollback','--personal','--id',result['id'],ok=False)
    assert (dst/'personal/theme.txt').is_file()
    print('PASS isolated transfer, practice and partner identity, restricted preferences, preserve and restore local edit')


def check_archives():
    p=fixtures/'unsafe.zip'
    for suspicious in ['../escape', r'C:\windows\bad', 'charts/.. /no', 'slot/unknown',
                       'mods/ngo-style:ads/plugin.json','mods/ngo-style/~1/theme.json','themes/test/aux.png',
                       'themes/test/x.png.', 'themes/test/./foo.png', 'personal/devices.json','personal/../ame.json',
                       'themes/test/F.png', 'themes/test/e.png']:
        pin=hashlib.sha256(b'x').hexdigest()
        files={suspicious:[pin,1]}
        if suspicious.endswith('/e.png'):
            files[suspicious]=['0'*64,1]
        with zipfile.ZipFile(p,'w') as z:
            z.writestr('manifest.json',api['encode'](dict(format=1,kind='personal',files=files)))
            data=zipfile.ZipInfo('files/'+suspicious)
            if suspicious.endswith('/F.png'):
                data.external_attr=(0o120777<<16)
            z.writestr(data,b'x')
        reject(lambda:api['install'](dst,p,sha(p),'personal',dry=True))
    assert not list((dst/'recovery').glob('.staging-*'))
    assert not (dst/'escape').exists() and not pending.exists()
    print('PASS link, traversal, ambiguous paths, wrong payload, invalid members, stream bounds')


print('fixture root',fixtures.name)
init()
check_updates()
check_crash()
check_transfer()
check_archives()
