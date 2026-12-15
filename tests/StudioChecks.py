"""Offline draft, timing and preview checks. No audio output or game startup."""
from pathlib import Path
import base64,hashlib,json,os,re,runpy,tempfile,wave

studio=runpy.run_path(str(Path(__file__).resolve().parents[1]/'tools'/'AmeStudio.py'))
idx=studio['cue_marks']
assert idx('(120){4}1,2,3,4,E','0','')['lastHead']==1.5
assert idx('(120){4}1,,(240)2,3,E','0.5','')['lastHead']==1.75
assert idx('{4}1,2,{#0.125}3,4,E','0','120')['lastHead']==1.125
assert idx('(120){4}1,||ignore ,,(999)\n2,3,4,E','0','')['lastHead']==1.5
assert idx('{4}2,3,E','-0.5','120')['cues']==[{'start':0.0,'cell':2}]
for shape in ('1,2,E','{4}1,2,E','(0){4}1,E','(Infinity){4}1,E','(120){0}1,E','(120){foo}1,E'):
    assert idx(shape,'0','') is None
with tempfile.TemporaryDirectory(prefix='ame-studio-',dir=os.environ.get('AME_TEST_TMP')) as folder:
    target=Path(folder)
    source=target/'sample'
    source.mkdir()
    notes='&title=<b>"test"</b>\n&artist=A & B\n&wholebpm=120\n&inote_5=(120){4}1,2,3,4,E\n'
    text=source/'maidata.txt'
    text.write_text(notes,encoding='utf8')
    media=source/'track.wav'
    with wave.open(str(media),'wb') as audio:
        audio.setparams((1,2,22050,0,'NONE','pcm'))
        audio.writeframes(bytes(44100))
    draft, file=studio['draft'](text)
    assert file==media and draft['warnings'] and draft['audioSeconds']==1
    out=target/'preview.html'
    studio['preview'](source,out)
    page=out.read_text('utf8')
    script=re.search(r'<script>(.*)</script>',page,re.S)[1]
    pin=base64.b64encode(hashlib.sha256(script.encode()).digest()).decode()
    assert 'sha256-'+pin in page and '<b>"test"</b>' not in page and 'A &amp; B' in page
    assert 'data-at="0.0"' in page and "media-src data:" in page and str(source) not in page
    try:
        studio['preview'](source,out)
        assert False,'overwrote preview'
    except FileExistsError:pass
    text.write_text(notes.replace('3,4,',''),encoding='utf8')
    newer=studio['draft'](source)[0]
    assert draft['draft']!=newer['draft'] and not newer['warnings']
    record={'version':'v1-'+'A'*64, 'draft':draft['draft'], 'note':'PRIVATE','card':'PRIVATE'}
    (target/'rehearsal.json').write_text(json.dumps(record),encoding='utf8')
    feedback=target/'notes.json'
    studio['feedback'](target,'timing',4,'test',feedback)
    data=json.loads(feedback.read_bytes())
    assert data['draft']==record['draft'] and data['atBar']==4 and 'PRIVATE' not in str(data)
summary=studio['playtest']
receipt={'song':12094}
for early in (None,{},{"track":None},{"track":{}},{"track":{"song":True}}):
    assert summary(receipt,early)=={'song':12094,'matched':False,'observation':'no-track'}
unrelated=summary(receipt,{"track":{"song":5001},"timing":{"complete":1}})
assert unrelated['observation']=='different-track' and 'timing' not in unrelated
for state,label in ((None,'track-seen'),(0,'interrupted'),(1,'finished')):
    observed=summary(receipt,{"track":{"song":12094},"timing":{"complete":state,"name":"PRIVATE"},
                              "focus":None,"active":{"over25":1,"other":float("inf")}})
    assert observed["matched"] and observed["observation"]==label and observed["active"]=={"over25":1}
    assert not observed["focus"] and "PRIVATE" not in str(observed)
print('PASS guest exit, mismatched track, no timing, interrupted and finished rehearsal')
print('PASS draft timing, variable BPM, comments, exact clock, short audio, content integrity, HTML escaping, feedback')
