"""Allowlisted AME data transfer, independent of executable updates."""
import re

PARTNER='assets/LocalAssets/PartnerLive2D/'
LOCAL='charts/Sinmai_Data/StreamingAssets/A950/'
PRACTICE='personal/practice.json'
PREFERENCE='personal/preferences.json'
THEME='personal/theme.txt'
TAG=r'[a-z][a-z0-9_-]{0,47}'
# No cards, game scores, network endpoints, calibration or input bindings
# can be derived from these constrained fields.
VISUALS=('centerReticle','timingBar','statusStrip')
PLAY=('quickRetry','fastTrackSkip','levelDecimal','infiniteTime','infiniteFreedomTime','warningSkip')
PREFS={'visuals':VISUALS, 'gameplay':PLAY}
PATTERNS=(
    r'(?:DataConfig\.xml|\.ame-library)',
    r'music/music\d{4,8}/(?:Music\.xml|[^/]+\.ma2)',
    r'musicGenre/musicGenre000150/MusicGenre\.xml',
    r'AssetBundleImages/(?:jacket/ui_jacket_\d{4,8}|jacket_s/ui_jacket_\d{4,8}_s)\.(?:ab|png|jpg|jpeg)',
    r'SoundData/music\d{4,8}\.(?:acb|awb)',
    r'MovieData/\d{4,8}\.(?:dat|mp4)'
)

def require(test, why):
    if not test:
        raise ValueError(why)


def allowed(name):
    if name in (PRACTICE, PREFERENCE, THEME, 'charts/disabled'):
        return True
    if name.startswith(LOCAL):
        return any(re.fullmatch(p, name[len(LOCAL):], re.I|re.ASCII) for p in PATTERNS)
    if re.fullmatch(r'charts/[0-9a-fA-F]{64}\.imported', name):
        return True
    if name.startswith('themes/'):
        return bool(re.fullmatch('themes/'+TAG+r'/(?:theme\.json|.+\.(?:png|jpg|jpeg))', name, re.ASCII))
    if name.startswith(PARTNER):
        rel = name[len(PARTNER):]
        if rel in ('settings.ini','select_layout.ini','ngo_open_cards.txt','ngo_tint.txt','pixel_font.txt'):
            return True
        if '/' not in rel:
            return False
        return rel.endswith(('/partner.ini','.motion3.json','.physics3.json','.pose3.json','.model3.json',
                             '.cdi3.json','.exp3.json','.userdata3.json','.moc3','.png','.jpg','.jpeg')) or (
            rel.startswith('ngo_pair/') and (rel.endswith('/manifest.json') or rel.endswith('.bin')))
    return False


def preferences(config):
    output = {}
    for area, fields in PREFS.items():
        values = config.get(area, {})
        result = {k:v for k,v in values.items() if k in fields and type(v) is bool}
        if area == 'gameplay':
            if values.get('categoryInput') in ('extended','original'):
                result['categoryInput'] = values['categoryInput']
            wait = values.get('quickRetryWaitMs')
            if type(wait) in (int,float) and 0 <= wait <= 10000:
                result['quickRetryWaitMs'] = wait
            seconds = values.get('freedomTimeSeconds')
            if type(seconds) is int and 30 <= seconds <= 86400:
                result['freedomTimeSeconds'] = seconds
        if result:
            output[area] = result
    return output


def practice(book):
    require(book.get('schema') == 1 and isinstance(book['favorites'], list) and isinstance(book['charts'],dict),
            '练习记录格式不受支持')
    favorites = []
    for value in book['favorites']:
        require(re.fullmatch(r'(?:(?:audio|name)1-[a-fA-F0-9]{64}|game1-[0-9]{6,9})', value), '收藏标识有误')
        favorites.append(value)
    charts = {}
    for key, row in book['charts'].items():
        require(re.fullmatch('[a-fA-F0-9]{64}',key), '练习标识有误')
        params = {k: row[k] for k in ('starts','lastBar','editedUtc')}
        require(all(type(v) is int and 0 <= v <= 9223372036854775807 for v in params.values()) and
                params['starts'] <= 2147483647 and params['lastBar'] <= 999999, '练习记录越界')
        charts[key] = params
    return dict(schema=1, favorites=favorites, charts=charts)


def ini(raw, model):
    # Keep only display preferences. The historical file also has networking,
    # camera and launch options which should never move with a character.
    prefs = {'selectView','selectPartner','categoryKeys','rankBadges'}
    keys = {'model','naviCharaId','partnerId','icon','resultImage','idle','tap','scale',
            'offsetX','offsetY','renderSize','flipY','lookStrength'} if model else prefs
    result = {}
    for line in raw.decode('utf-8-sig').splitlines():
        key, eq, value = line.partition('=')
        key, value = key.strip(), value.strip()
        if not eq or key not in keys:
            continue
        require(key not in result and len(value)<180 and '..' not in value and
                not value.startswith(('/','\\')) and re.fullmatch(r'[\w \-+./\\]*',value),
                '搭档设置含非本地路径或重复值，请先核对')
        if not model:
            require(re.fullmatch(r'[a-zA-Z0-9_\-]{1,32}',value), '搭档选择项无法迁移')
        result[key] = value
    return ''.join(f'{k} = {v}\n' for k,v in result.items()).encode('utf-8')


def clean(name, file, read, load, encode):
    if name in (PRACTICE, PREFERENCE):
        raw = load(read(file, 16*1024**2))
        return encode(practice(raw) if name == PRACTICE else preferences(raw))
    if name == THEME:
        chosen = read(file, 256).decode('utf-8-sig').strip()
        require(re.fullmatch(TAG,chosen,re.ASCII), '主题标识有误')
        return chosen.encode('ascii')
    if name.endswith('/settings.ini') or name.endswith('/partner.ini'):
        return ini(read(file,65536), name.endswith('/partner.ini'))
    if name.endswith('.imported'):
        raw = read(file, 180)
        require(re.fullmatch(rb'[0-9]{1,8}\|v1-[A-Fa-f0-9]{64}',raw),'导入收据无效')
        return raw
    if name == 'charts/disabled':
        return b''
    if name.endswith('/.ame-library'):
        require(read(file, 16).strip() == b'1','无法识别自制谱库标记')
        return b'1'
    return None


def assets(dist, child, regular, read, load, encode):
    def files(folder, depth=0):
        require(depth<24, '素材路径层级过深')
        for item in folder.iterdir():
            regular(item)
            if item.is_dir():
                yield from files(item,depth+1)
            else:
                yield item
    output = {}
    for directory in ('charts', 'themes', PARTNER.rstrip('/')):
        root = child(dist, directory)
        if not root.is_dir():
            continue
        for file in files(root):
            name = file.relative_to(dist).as_posix()
            if not allowed(name):
                continue
            data = clean(name,file,read,load,encode)
            output[name] = file if data is None else data
    for name in (PRACTICE, THEME):
        file = child(dist, name)
        if file.is_file():
            output[name] = clean(name,file,read,load,encode)
    config = child(dist, 'ame.json')
    if not config.is_file():
        config = child(dist.parent, 'config/ame.json')
    if config.is_file():
        output[PREFERENCE] = encode(preferences(load(read(config,8*1024**2))))
    return output


def validate(stage, files, child, read, load, encode):
    for name in files:
        file = child(stage, name)
        canonical = clean(name,file,read,load,encode)
        if canonical is not None:
            require(canonical == read(file,16*1024**2), '包中含有多余或非标准的个人字段')
        if name.startswith('themes/'):
            require('/'.join(name.split('/')[:2])+'/theme.json' in files, '主题缺少描述文件')
        if name.startswith(PARTNER) and name.endswith('.model3.json'):
            model = load(read(file,4*1024**2))
            def verify(node):
                if isinstance(node,dict):
                    for k, v in node.items():
                        if k in ('Moc','File','Physics','Pose','UserData','DisplayInfo') and isinstance(v,str):
                            child(file.parent, v)
                        else:
                            verify(v)
                elif isinstance(node,list):
                    for sub in node:
                        if isinstance(sub,str):
                            child(file.parent, sub)
                        else:
                            verify(sub)
            verify(model.get('FileReferences',{}))
