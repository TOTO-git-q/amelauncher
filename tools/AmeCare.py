"""离线维护 AME。只安装你信任且已独立核对 SHA-256 的本地包。Python 3.10+。"""
import argparse
import contextlib
import ctypes
import hashlib
import json
import os
from pathlib import Path
import re
import runpy
import secrets
import shutil
import stat
import subprocess
import sys
import time
import zipfile

HOME = Path(__file__).resolve().parents[1]
CORE = frozenset((
    'AmeLauncher.exe', 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll',
    'WebView2Loader.dll', 'SinChart.dll', 'SinMod.Core.dll', 'runtime/0Harmony.dll',
    'runtime/ame_kernel.dll', 'runtime/ame_watchdog.exe', 'runtime/AmeRuntime.dll',
    'runtime/Ame.Api.dll', 'runtime/Ame.Api.Unity.dll', 'runtime/Mono.Cecil.dll',
    'runtime/MonoMod.RuntimeDetour.dll', 'runtime/MonoMod.Utils.dll', 'runtime/SinMod.Api.dll',
    'runtime/native/Live2DCubismCore.dll',
    'ui/index.html', 'ui/bridge.js', 'ui/app.js', 'ui/songs.js', 'ui/scores.js', 'ui/controller.js',
    'ui/settings.js', 'ui/app.css', 'ui/kit/ngo.css', 'ui/icon.ico', 'ui/icon.png', 'ui/logo.png'
))
# Whatever else the page's folder holds belongs to the program too: pictures, fonts, scripts of other versions.
PAGE = re.compile(r'ui/(?:[A-Za-z0-9_-]+/){0,2}[A-Za-z0-9_-]+(?:\.[A-Za-z0-9_-]+)*\.(?:html|js|css|png|svg|ico|woff2)')
PACKAGES = {
    'ngo-style': 'NgoStyle.dll', 'partner-live2d': 'PartnerLive2D.dll',
    'ngo-plates': 'NgoPlates.dll', 'maimai-pet': 'MaimaiPet.dll',
    'hide-perfect-fx': 'HidePerfectFx.dll',
    'ame-hud': 'AmeHud.dll', 'ame-stats': 'AmeStats.dll'
}
MIB = 1024**2
CAPACITY = 100_000
TOTAL = 64 * 1024 * MIB
MANIFEST = 32 * MIB
PIN = re.compile('[0-9a-f]{64}')
TAG = re.compile('[0-9]{19}-[0-9a-f]{12}')
DOS = re.compile(r'(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³])', re.I)
PERSONAL = runpy.run_path(str(Path(__file__).with_name('PersonalData.py')))


def require(test, reason):
    if not test:
        raise ValueError(reason)


def tagged():
    return f'{time.time_ns():019d}-{secrets.token_hex(6)}'


def no_alias(path, allow_missing=False):
    try:
        info = path.lstat()
    except FileNotFoundError:
        if allow_missing:
            return path
        raise
    if getattr(info, 'st_file_attributes', 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT or stat.S_ISLNK(info.st_mode):
        raise ValueError('保留链接、挂载点或联接，不做修改')
    require(stat.S_ISDIR(info.st_mode) or (stat.S_ISREG(info.st_mode) and info.st_nlink == 1),
            '仅处理普通目录和独立文件')
    return path


def portable(name):
    require(isinstance(name, str) and 0 < len(name) < 700 and not re.search(r'[\x00-\x1f\\:*?"<>|~]', name),
            '包内路径不兼容')
    for part in name.split('/'):
        require(part and len(part) <= 220 and part[-1] not in '. ' and part == part.strip()
                and not DOS.fullmatch(part.split('.')[0].rstrip()), '包内路径不兼容')
    return name


def child(root, name):
    # Never normalize away '..' or follow a link when looking for a missing file.
    current = no_alias(root)
    for part in portable(name).split('/'):
        current = no_alias(current / part, True)
    return current


def read(file, limit):
    require(no_alias(file).stat().st_size <= limit, '文件过大')
    return file.read_bytes()


def unique(items):
    result = dict(items)
    require(len(items) == len(result), '重复的 JSON 属性')
    return result


def load(raw):
    return json.loads(raw.decode('utf-8-sig'), object_pairs_hook=unique,
                      parse_constant=lambda _: require(False, '无效数值'))


def encode(obj):
    return json.dumps(obj, ensure_ascii=False, separators=(',', ':'), sort_keys=True,
                      allow_nan=False).encode('utf-8')


def transfer(stream, output=None, limit=TOTAL):
    hasher = hashlib.sha256()
    total = 0
    while chunk := stream.read(1024 * 1024):
        total += len(chunk)
        require(total <= limit, '超出声明的数据量')
        hasher.update(chunk)
        if output is not None:
            output.write(chunk)
    return hasher.hexdigest(), total


def digest(file):
    with no_alias(file).open('rb') as f:
        return transfer(f)[0]


def current(path):
    no_alias(path, True)
    return digest(path) if path.exists() else None


def flush(file):
    file.flush()
    os.fsync(file.fileno())


def write(path, raw):
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_name('.ame-' + secrets.token_hex(12) + '.tmp')
    try:
        with tmp.open('xb') as f:
            f.write(raw)
            flush(f)
        os.replace(tmp, no_alias(path, True))
    finally:
        tmp.unlink(missing_ok=True)


def copy_verified(path, dest, expected):
    dest.parent.mkdir(parents=True, exist_ok=True)
    temp = dest.with_name('.ame-' + secrets.token_hex(12) + '.tmp')
    try:
        with no_alias(path).open('rb') as f, temp.open('xb') as target:
            saved, _ = transfer(f, target)
            flush(target)
        require(saved == expected, '复制期间文件发生变化')
        os.replace(temp, no_alias(dest, True))
    finally:
        temp.unlink(missing_ok=True)


@contextlib.contextmanager
def maintenance(dist):
    require(os.name == 'nt' and sys.version_info >= (3, 10), '需要 Windows 与 Python 3.10 或更新版本')
    require(no_alias(dist).is_dir() and child(dist, 'runtime').is_dir(), '请选择 AME 的 dist 目录')
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    kernel.CreateMutexW.restype = ctypes.c_void_p
    kernel.CreateMutexW.argtypes = (ctypes.c_void_p, ctypes.c_int, ctypes.c_wchar_p)
    kernel.CloseHandle.argtypes = (ctypes.c_void_p,)
    kernel.ReleaseMutex.argtypes = (ctypes.c_void_p,)
    ctypes.set_last_error(0)
    handle = kernel.CreateMutexW(None, True, r'Local\AmeLauncher.Desktop')
    busy = ctypes.get_last_error() == 183
    if not handle:
        raise ctypes.WinError(ctypes.get_last_error())
    try:
        require(not busy, '请退出游戏、管理页和其他维护工具')
        yield
    finally:
        if not busy:
            kernel.ReleaseMutex(handle)
        kernel.CloseHandle(handle)


def cli(dist, *args):
    result = subprocess.run([child(dist, 'AmeLauncher.exe'), *args], cwd=dist, capture_output=True,
                            timeout=60, stdin=subprocess.DEVNULL)
    require(result.returncode == 0, '启动器预检失败')
    obj = load(result.stdout)
    require(obj.get('ok') is True and isinstance(obj.get('data'), dict), '启动器预检结果无效')
    return obj['data']


def scope_of(name):
    if name in CORE or PAGE.fullmatch(name):
        return 'core'
    parts = name.split('/')
    if len(parts) == 3 and parts[0] == 'mods' and parts[1] in PACKAGES:
        plugin = parts[1]
        options = {PACKAGES[plugin], 'plugin.json'}
        if plugin == 'ngo-style':
            options.update(('skinpack.json', 'theme.json'))
        if parts[2] in options:
            return plugin
    return None


def check_set(kind, files):
    require(kind in ('program', 'personal') and 0 < len(files) <= CAPACITY, '更新清单为空或不兼容')
    folded = {portable(x).casefold() for x in files}
    require(len(files) == len(folded), '包内存在同名文件')
    if kind == 'personal':
        require(all(PERSONAL['allowed'](n) for n in files), '迁移包包含非个人数据')
        return
    parts = {scope_of(n) for n in files}
    require(None not in parts, '包包含未获支持的组件')
    for part in parts:
        if part == 'core':
            require(CORE <= files, '缺少核心运行组件')
        else:
            require({'mods/' + part + '/' + tail for tail in (PACKAGES[part], 'plugin.json')} <= files,
                    '插件缺少清单或程序集')


def page_files(dist):
    names = (f.relative_to(dist).as_posix() for f in child(dist, 'ui').rglob('*') if f.is_file())
    return {n for n in names if PAGE.fullmatch(n)}


def binaries(dist, plugin):
    source = {} if plugin else {n: child(dist, n) for n in CORE | page_files(dist)}
    for name, dll in PACKAGES.items():
        if plugin and plugin != name:
            continue
        base = 'mods/' + name + '/'
        if not plugin and not child(dist, base + 'plugin.json').exists():
            continue
        for tail in (dll, 'plugin.json', 'skinpack.json', 'theme.json'):
            n = base + tail
            if scope_of(n) and child(dist, n).is_file():
                source[n] = child(dist, n)
        require(base + 'plugin.json' in source, '缺少指定的插件')
    return source


def package(dist, out, kind, plugin=None):
    sources = (binaries(dist, plugin) if kind == 'program' else
               PERSONAL['assets'](dist, child, no_alias, read, load, encode))
    check_set(kind, set(sources))
    # The package never includes its own output, slot views, game assets, logs
    # or account state. Generated metadata is serialized before it is hashed.
    require(not out.is_relative_to(dist), '请把备份放在 dist 目录之外')
    require(not out.exists(), '保留已有文件，请换一个文件名')
    total = 0
    manifest = {}
    temp = out.with_name('.ame-' + secrets.token_hex(12) + '.tmp')
    try:
        with temp.open('xb') as archive:
            with zipfile.ZipFile(archive, 'w', allowZip64=True) as z:
                for name, file in sorted(sources.items()):
                    with z.open('files/' + name, 'w', force_zip64=True) as dst:
                        if isinstance(file, bytes):
                            size, sha = len(file), hashlib.sha256(file).hexdigest()
                            dst.write(file)
                        else:
                            with no_alias(file).open('rb') as src:
                                sha, size = transfer(src, dst, TOTAL - total)
                    total += size
                    manifest[name] = [sha, size]
                raw = encode(dict(format=1, kind=kind, files=manifest))
                require(total <= TOTAL and len(raw) <= MANIFEST, '请分批迁移')
                z.writestr('manifest.json', raw)
            flush(archive)
        temp.rename(out)
    finally:
        temp.unlink(missing_ok=True)
    return dict(kind=kind, sha256=digest(out), files=len(manifest), bytes=total,
                private=kind == 'personal')


def inspect_package(z, kind):
    entries = z.infolist()
    require(len(entries) <= CAPACITY + 1 and len({f.filename for f in entries}) == len(entries),
            '包条目数量或名称有误')
    for entry in entries:
        require(entry.filename == entry.orig_filename and not entry.is_dir() and not (entry.flag_bits & 1)
                and stat.S_IFMT(entry.external_attr >> 16) in (0, stat.S_IFREG)
                and entry.compress_type in (zipfile.ZIP_STORED, zipfile.ZIP_DEFLATED), '不支持的包格式')
    require(z.getinfo('manifest.json').file_size <= MANIFEST, '清单过大')
    data = load(z.read('manifest.json'))
    require(data['format'] == 1 and data['kind'] == kind and isinstance(data['files'], dict), '包的用途或版本不匹配')
    files = data['files']
    check_set(kind, set(files))
    require(len(files)+1 == len(entries), '存在未登记内容')
    total = 0
    for name, (sha, size) in files.items():
        require(PIN.fullmatch(sha) and type(size) is int and 0 <= size <= 4*1024*MIB
                and z.getinfo('files/' + name).file_size == size, '文件长度或摘要不一致')
        total += size
    require(total <= TOTAL, '超出包容量上限')
    return files, total

def decode_manifest(dist, stamp, expected):
    require(TAG.fullmatch(stamp) and PIN.fullmatch(expected), '恢复记录损坏')
    base = child(dist, 'recovery/' + stamp)
    raw = read(child(base, 'restore.json'), MANIFEST)
    require(hashlib.sha256(raw).hexdigest() == expected, '恢复记录的校验未通过')
    record = load(raw)
    require(record['format'] == 1 and record['id'] == stamp and record['kind'] in ('program', 'personal'),
            '无法识别恢复记录')
    files = record['changes']
    require(isinstance(files, dict) and 0 < len(files) <= CAPACITY and
            len({portable(x).casefold() for x in files}) == len(files), '恢复条目有误')
    for name, (old, new) in files.items():
        require((scope_of(name) if record['kind'] == 'program' else PERSONAL['allowed'](name))
                and (old is None or PIN.fullmatch(old)) and (new is None or PIN.fullmatch(new))
                and old != new, '恢复目标不受支持')
    return record, base


def pointer(dist):
    return child(dist, 'recovery/pending.json')


def undo(dist, snapshot, dry=False):
    record, base = decode_manifest(dist, snapshot['id'], snapshot['sha256'])
    changes = record['changes']
    actions = {}
    # Check every target and backup before the first write, even when
    # recovering after power loss. A locally edited file is never clobbered.
    for name, (old, new) in changes.items():
        path = child(dist, name)
        here = current(path)
        if here == old:
            continue
        require(here == new, '发现更新后手工更改的文件，已保留，请先另存并核对')
        backup = child(base, 'before/' + name) if old else None
        if old:
            require(digest(backup) == old, '旧版本备份损坏，未执行还原')
        actions[name] = (backup, new, old)
    if not dry:
        for name, (backup, new, old) in reversed(list(actions.items())):
            path = child(dist, name)
            require(current(path) == new, '还原时目标发生变化')
            if backup:
                copy_verified(backup, path, old)
            else:
                # Only a file freshly created by this exact transaction.
                path.unlink()
            require(current(path) == old, '旧版本校验失败')
    return len(actions)


def resume(dist):
    pending = pointer(dist)
    if not pending.exists():
        return dict(recovered=False, pending=False)
    snapshot = load(read(pending, 1024))
    record, base = decode_manifest(dist, snapshot['id'], snapshot['sha256'])
    commit = child(base, 'ok.json')
    if commit.exists():
        require(read(commit, 1024) == encode(snapshot) and
                all(current(child(dist, n)) == p[1] for n, p in record['changes'].items()),
                '已提交的文件与恢复记录不一致')
        count = 0
    else:
        count = undo(dist, snapshot)
    pending.unlink()
    return dict(recovered=True, pending=False, id=record['id'], files=count)


def guard(dist):
    require(not pointer(dist).exists(), '有未完成的操作，请先运行 recover')


def history(dist):
    recovery = child(dist, 'recovery')
    if not recovery.exists():
        return
    for entry in sorted(recovery.iterdir(), reverse=True):
        if not TAG.fullmatch(entry.name):
            continue
        ok = child(entry, 'ok.json')
        if not ok.is_file():
            continue
        snapshot = load(read(ok, 1024))
        require(entry.name == snapshot['id'], '恢复记录不匹配')
        yield decode_manifest(dist, entry.name, snapshot['sha256'])


def log_item(record):
    return dict(id=record['id'], kind=record['kind'], source=record.get('source'),
                files=len(record['changes']), plugins=sorted({scope_of(n) for n in record['changes']
                                                             if scope_of(n) not in (None, 'core')}))


def verify_install(dist, kind, affected):
    exe = child(dist, 'AmeLauncher.exe')
    # A legacy GUI may interpret unknown switches as a play request.
    # Recovery uses hashes only, and never starts the restored program.
    require('--doctor'.encode('utf-16-le') in read(exe, 128*MIB), '目标版本没有只读预检')
    report = cli(dist, '--doctor')
    require(report.get('components') is True, '缺少组件或组件不可用')
    if kind == 'program':
        impacted = {scope_of(n) for n in affected} - {'core'}
        inventory = report['mods']
        visible = {p['id']: p for p in inventory['packages']}
        require(all(pid in visible and visible[pid].get('binary') and visible[pid]['version']
                    and (not visible[pid]['enabled'] or visible[pid]['ready']) for pid in impacted),
                '更新的插件有缺失依赖或程序集不匹配')
        require(not (impacted and inventory['invalidTheme']), '插件主题缺少素材或描述无效')
    return dict(game=report['game'], configured=report['configured'],
                components=report['components'], devices=report.get('devices') is not None,
                theme=report['theme'])


def commit(dist, kind, plan, source, *, replace=False, rollback=False, dry=False):
    """A plan maps exact names to (expected old digest, new digest, source file).
    All changes in a transaction share the same journal, including plugin metadata.
    """
    guard(dist)
    changes = {k: [old, new] for k, (old, new, _) in plan.items() if old != new}
    if not changes:
        return dict(kind=kind, files=0, unchanged=True)
    for name, (old, new) in changes.items():
        if kind == 'personal' and old and not (replace or rollback):
            raise ValueError('保留已有个人内容。请先导出本机备份，确认后才使用 --replace')
        require(current(child(dist, name)) == old, '文件已变化，请重新检查')
        if new:
            require(digest(plan[name][2]) == new, '待安装内容校验失败')
    if dry:
        return dict(kind=kind, files=len(changes), dryRun=True)
    stamp = tagged()
    base = child(dist, 'recovery/' + stamp)
    base.mkdir(parents=True, exist_ok=False)
    for name, (old, _) in changes.items():
        if old:
            copy_verified(child(dist, name), child(base, 'before/' + name), old)
    data = encode(dict(id=stamp, format=1, changes=changes, kind=kind, source=source))
    require(len(data) <= MANIFEST, '更改过多，请分批操作')
    write(child(base, 'restore.json'), data)
    snapshot = dict(id=stamp, sha256=hashlib.sha256(data).hexdigest())
    # Validate the journal and backups before publishing the pending flag.
    decode_manifest(dist, stamp, snapshot['sha256'])
    for name, (old, _) in changes.items():
        if old:
            require(digest(child(base, 'before/' + name)) == old, '备份写入校验失败')
    pending = pointer(dist)
    write(pending, encode(snapshot))
    try:
        for name, (old, new) in changes.items():
            path = child(dist, name)
            require(current(path) == old, '安装时文件发生变化')
            if new:
                copy_verified(plan[name][2], path, new)
            else:
                require(rollback and old is not None, '只有回退会移除本次新增文件')
                path.unlink()
            require(current(path) == new, '安装文件校验失败')
        report = None if rollback else verify_install(dist, kind, changes)
        write(child(base, 'ok.json'), encode(snapshot))
    except BaseException:
        # If rollback itself is interrupted, pending remains for 'recover'.
        if not child(base, 'ok.json').exists():
            undo(dist, snapshot)
            pending.unlink()
        raise
    pending.unlink()
    return dict(id=stamp, kind=kind, files=len(changes), preflight=report,
                previous=source if rollback else None)


def rollback_to(dist, kind, stamp=None, plugin=None, dry=False):
    guard(dist)
    require(not stamp or TAG.fullmatch(stamp), '版本编号无效')
    require(not plugin or kind == 'program', '迁移包不包含插件程序')
    for record, base in history(dist):
        if record['kind'] != kind or (stamp and record['id'] != stamp):
            continue
        changes = {n: pair for n, pair in record['changes'].items()
                   if not plugin or scope_of(n) == plugin}
        if not changes:
            continue
        plan = {name: (new, old, child(base, 'before/' + name) if old else None)
                for name, (old, new) in changes.items()}
        return commit(dist, kind, plan, record['id'], rollback=True, dry=dry)
    raise ValueError('没有符合条件的本机恢复点')


def verify_payload(dist, stage, files, kind):
    if kind == 'personal':
        PERSONAL['validate'](stage, files, child, read, load, encode)
        for name in files:
            if name.startswith('themes/') and name.endswith('/theme.json'):
                obj = cli(dist, '--theme', 'check', str(child(stage, name).parent))
                require(obj.get('id') == name.split('/')[1], '主题标识不匹配')
        return
    for pid, dll in PACKAGES.items():
        manifest = 'mods/' + pid + '/plugin.json'
        if manifest in files:
            obj = load(read(child(stage, manifest), MIB))
            require(obj['id'] == pid and obj['entryDll'] == dll and
                    re.fullmatch(r'[0-9]+(?:\.[0-9]+){1,3}', obj['version']), '插件版本信息不匹配')


@contextlib.contextmanager
def staging(dist):
    # Keep transient package data out of the game's mount and plugin scans.
    place = child(dist, 'recovery/.staging-' + tagged())
    place.mkdir(parents=True, exist_ok=False)
    files = []
    try:
        yield place, files
    finally:
        # Do not follow an unknown directory encountered during cleanup.
        dirs = {place}
        for name in files:
            path = child(place, name)
            path.unlink(missing_ok=True)
            while path.parent != place:
                path = path.parent
                dirs.add(path)
        for folder in sorted(dirs, key=lambda p: -len(p.parts)):
            try:
                no_alias(folder).rmdir()
            except OSError:
                pass


def install(dist, archive, expected, kind, *, replace=False, dry=False):
    guard(dist)
    require(PIN.fullmatch(expected.lower()), '请提供完整的 SHA-256')
    with no_alias(archive).open('rb') as stream:
        sha, _ = transfer(stream, limit=TOTAL + MANIFEST*2)
        require(secrets.compare_digest(sha, expected.lower()), '包的 SHA-256 与预期不一致')
        stream.seek(0)
        with zipfile.ZipFile(stream) as z, staging(dist) as (folder, cleanup):
            files, total = inspect_package(z, kind)
            plan = {}
            # Hold the same handle from integrity check through extraction.
            require(shutil.disk_usage(folder).free > total + 64*MIB, '空间不足，已保留现有文件')
            for name, (pin, size) in files.items():
                dest = child(folder, name)
                dest.parent.mkdir(parents=True, exist_ok=True)
                with z.open('files/' + name) as src, dest.open('xb') as out:
                    cleanup.append(name)
                    require(transfer(src, out, size) == (pin, size), '单项校验失败')
                plan[name] = (current(child(dist, name)), pin, dest)
            verify_payload(dist, folder, files, kind)
            changed = [k for k, (a, b, _) in plan.items() if a != b]
            room = sum(child(dist, k).stat().st_size for k in changed if plan[k][0])
            growth = sum(files[k][1] for k in changed)
            require(dry or shutil.disk_usage(folder).free > room + growth + 64*MIB, '备份与恢复空间不足')
            return commit(dist, kind, plan, sha, replace=replace, dry=dry)

def apply_choices(dist, dry):
    guard(dist)
    chosen = child(dist, 'personal/preferences.json')
    portable_settings = load(read(chosen, MIB))
    require(portable_settings == PERSONAL['preferences'](portable_settings), '偏好文件含有不支持的字段')
    path = child(dist, 'ame.json')
    if not path.is_file():
        path = child(dist.parent, 'config/ame.json')
    before = read(path, 8*MIB)
    original = load(before)
    changes = 0
    for area, values in portable_settings.items():
        group = original.setdefault(area, {})
        for key, value in values.items():
            if group.get(key) != value:
                changes += 1
                group[key] = value
    if not changes or dry:
        return dict(changes=changes, dryRun=dry)
    # Private backup next to the original. Never part of either export.
    backup = path.with_name(path.name + '.before-' + tagged())
    require(not backup.exists(), '配置备份名冲突')
    write(backup, before)
    after = encode(original)
    require(before == read(path, 8*MIB) == read(backup, 8*MIB), '配置已变化')
    write(path, after)
    require(read(path, 8*MIB) == after, '偏好写入失败')
    return dict(changes=changes, backup=backup.name)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--dist', type=Path, default=HOME/'dist')
    cmd = parser.add_subparsers(dest='operation', required=True)
    for action in ('backup', 'export'):
        sub = cmd.add_parser(action, help='导出程序版本' if action == 'backup' else '导出本机个人内容')
        sub.add_argument('archive', type=Path)
        if action == 'backup':
            sub.add_argument('--plugin', choices=PACKAGES)
    for action in ('update', 'import'):
        sub = cmd.add_parser(action, help='从可信本地包更新程序' if action == 'update' else '导入个人内容')
        sub.add_argument('archive', type=Path)
        sub.add_argument('--sha256', required=True)
        sub.add_argument('--dry-run', action='store_true')
        if action == 'import':
            sub.add_argument('--replace', action='store_true', help='备份后替换有冲突的个人内容')
    sub = cmd.add_parser('rollback', help='恢复上一次更改或指定的恢复点')
    sub.add_argument('--id')
    sub.add_argument('--plugin', choices=PACKAGES)
    sub.add_argument('--personal', action='store_true')
    sub.add_argument('--dry-run', action='store_true')
    cmd.add_parser('history', help='列出已提交的恢复点')
    cmd.add_parser('recover', help='撤销中途停止的操作')
    cmd.add_parser('doctor', help='检查本机硬件与版本')
    cmd.add_parser('apply-preferences', help='在本机应用已迁移的安全偏好').add_argument('--dry-run', action='store_true')
    args = parser.parse_args()
    dist = args.dist.absolute()
    action = args.operation
    if action == 'doctor':
        return cli(dist, '--doctor')
    with maintenance(dist):
        if action == 'recover':
            return resume(dist)
        if action == 'history':
            return dict(pending=pointer(dist).exists(), versions=[log_item(record) for record, _ in history(dist)])
        guard(dist)
        if action == 'apply-preferences':
            return apply_choices(dist, args.dry_run)
        if action == 'rollback':
            return rollback_to(dist, 'personal' if args.personal else 'program', args.id, args.plugin, args.dry_run)
        kind = 'program' if action in ('backup', 'update') else 'personal'
        if action in ('backup', 'export'):
            return package(dist, args.archive.absolute(), kind, getattr(args, 'plugin', None))
        return install(dist, args.archive.absolute(), args.sha256, kind, dry=args.dry_run,
                       replace=getattr(args, 'replace', False))


if __name__ == '__main__':
    try:
        answer = main()
    except Exception as exc:
        reason = str(exc) if type(exc) is ValueError else type(exc).__name__
        print(json.dumps(dict(ok=False, reason=reason), ensure_ascii=False))
        sys.exit(2)
    print(json.dumps(dict(ok=True, data=answer), ensure_ascii=False, indent=2))
