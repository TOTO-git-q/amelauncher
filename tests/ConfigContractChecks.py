"""ame.json has three readers: the kernel (native/ame_config.h), the runtime (runtime/AmeRuntimeConfig.cs) and the
launcher (launcher/LauncherConfig.cs). A key one of them knows and another does not, or a default that differs, is a
setting that shows one thing and does another. Run: python tests/ConfigContractChecks.py"""
import re, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
LAUNCHER, RUNTIME, KERNEL = 'launcher/LauncherConfig.cs', 'runtime/AmeRuntimeConfig.cs', 'native/ame_config.h'

# Settings of the launcher itself. No other program acts on them.
LAUNCHER_ONLY = {'network.primaryOnline', 'network.activeProfile', 'network.profiles', 'pulse.driverToolPath'}
# Older spellings the kernel still accepts.
OLD_NAMES = {'network.regionCode', 'gameplay.freePlay', 'pulse.customRules.activeLow', 'pulse.customRules.buttonIndex'}
# "" means "not chosen yet" to the launcher, which then refuses to start online. The kernel needs some text.
OWN_DEFAULT = {'network.keychip', 'aime.activeCard'}
# Switches the kernel turns into a setting of another shape: what its default has to be for the launcher's default.
DERIVED = {'network.mode': ('offlineMode', None), 'audio.exclusiveWasapi': ('audioMode', 'exclusive'),
           'display.singularity': ('pacer', 'singularity'), 'display.exoskeletonV6': ('pacer', 'singularity')}


def text(path):
    return (ROOT / path).read_text(encoding='utf-8-sig')


def value(raw):
    """A default as the file would hold it."""
    raw = (raw or '').strip()
    if raw in ('', 'null', '""'): return None
    if raw in ('true', 'false'): return raw == 'true' or None
    if raw.startswith('new '): return None
    if re.fullmatch(r'-?[\d.]+f?', raw): return float(raw.rstrip('f')) or None
    return raw.strip('"')


def managed(path, attribute, root):
    """{'section.key': default} of a set of config classes, and the keys left out of the file while they are unset."""
    classes = {}
    for name, body in re.findall(r'public sealed class (\w+)[^{]*\{(.*?)\n    \}', text(path), re.S):
        classes[name] = re.findall(r'\[' + attribute + r'"(\w+)"([^\]]*)\]\s*public ([\w<>?\[\], ]+?) \w+ \{ get; set; \}(?:\s*=\s*([^;]+);)?', body)
    found, omitted = {}, set()

    def walk(name, prefix):
        for key, options, kind, default in classes[name]:
            inner = next((c for c in re.findall(r'\w+', kind) if c in classes), None)
            if inner and not (prefix + key).startswith('network.pro') and key != 'primaryOnline': walk(inner, prefix + key + '.')
            else:
                found[prefix + key] = value(default)
                if 'EmitDefaultValue = false' in options and value(default) is None: omitted.add(prefix + key)
    walk(root, '')
    return found, omitted


def kernel():
    source = text(KERNEL)
    struct = source[source.index('struct AmeUnifiedConfig'):source.index('static AmeUnifiedConfig')]
    fields = re.findall(r'^\s+[\w:]+\s+(\w+)(?:\[\w+\])?;', struct, re.M)
    defaults = {}
    begin = source[source.index('static void AmeInitDefaultConfig'):]
    begin = begin[:begin.index('\n}\n')]
    for field, quoted in re.findall(r'AmeCopyA\(g_ameCfg\.(\w+), sizeof\(g_ameCfg\.\w+\), ("[^"]*")\)', begin): defaults[field] = value(quoted)
    for field, raw in re.findall(r'g_ameCfg\.(\w+) = ([\w.]+);', begin): defaults[field] = value(raw)
    scopes = {'s': '', 'ns': 'network.', 'as': 'aime.', 'gs': 'gameplay.', 'ds': 'display.', 'aus': 'audio.', 'ps': 'pulse.'}
    load = source[source.index('static bool AmeLoadUnifiedConfig'):]
    rules = load.index('"customRules"')
    keys = {}
    for call in re.finditer(r'(?:AmeJsonRead(?:String|Bool|Int)|AmeConfigCard)\((\w+), \w+, "(\w+)"(.*)', load):
        scope, key, rest = call.groups()
        prefix = scopes.get(scope) if scope != 'cur' else 'pulse.customRules.' if call.start() > rules else 'aime.cards.'
        target = re.search(r'g_ameCfg\.(\w+)', rest) or re.match(r'[^\n]*\n[^\n]*?g_ameCfg\.(\w+)', load[call.start():])
        keys[prefix + key] = target.group(1) if target else None
    outside = '\n'.join(p.read_text(encoding='utf-8-sig') for p in (ROOT / 'native').glob('*') if p.suffix in ('.h', '.cpp') and p.name != 'ame_config.h')
    unused = [f for f in fields if f not in ('configPath', 'loaded') and not re.search(r'g_ameCfg\.' + f + r'\b', outside)]
    return keys, defaults, fields, unused


def problems():
    launcher, omitted = managed(LAUNCHER, r'DataMember\(Name = ', 'AmeConfig')
    runtime, _ = managed(RUNTIME, r'JsonKey\(', 'AmeConfigRoot')
    native, defaults, fields, unused = kernel()
    assert len(launcher) > 70 and len(runtime) > 60 and len(native) > 40, (len(launcher), len(runtime), len(native))
    for key in sorted(runtime.keys() - launcher.keys()): yield f'{key}: the runtime reads it, the launcher does not know it'
    for key in sorted(native.keys() - launcher.keys() - OLD_NAMES): yield f'{key}: the kernel reads it, the launcher does not know it'
    for key in sorted(launcher.keys() - runtime.keys() - native.keys() - LAUNCHER_ONLY): yield f'{key}: the launcher writes it, nothing reads it'
    for key in sorted(launcher.keys() & runtime.keys()):
        if launcher[key] != runtime[key] and key not in OWN_DEFAULT:
            yield f'{key}: default {launcher[key]!r} in the launcher, {runtime[key]!r} in the runtime'
    for key, field in sorted(native.items()):
        field, expected = DERIVED.get(key, (field, launcher.get(key)))
        if key in launcher and key not in OWN_DEFAULT | omitted and field in fields and defaults.get(field) != expected:
            yield f'{key}: default {launcher[key]!r} in the launcher, {field} = {defaults.get(field)!r} in the kernel'
    for field in unused: yield f'{KERNEL}: {field} is read and never used'


if __name__ == '__main__':
    found = list(problems())
    print('\n'.join(found))
    print('FAIL ConfigContract' if found else 'PASS ConfigContract')
    sys.exit(bool(found))
