"""The page, its bridge and the launcher have to agree. Reads the sources only.

    python tests/UiContractChecks.py

Fails when the page calls something the bridge does not have, when a channel has no answer in the launcher or
nobody asks for it, when the launcher pushes what the page does not hear, or when a script and the page do not
know the same elements.
"""
import pathlib, re, sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
UI = ROOT / 'launcher' / 'ui'
SCRIPTS = [UI / name for name in re.findall(r'<script src="([\w.]+)">', (UI / 'index.html').read_text('utf-8'))]


def text(path):
    return path.read_text('utf-8-sig')


def without_comments(js):
    return re.sub(r'(?m)^\s*//.*$|\s//\s.*$', '', js)


def main():
    page = text(UI / 'index.html')
    bridge = text(UI / 'bridge.js')
    pages = {p.name: without_comments(text(p)) for p in SCRIPTS if p.name != 'bridge.js'}
    script = '\n'.join(pages.values())
    host = '\n'.join(text(p) for p in (ROOT / 'launcher').glob('*.cs'))
    problems = []

    def compare(what, have, need):
        for name in sorted(need - have):
            problems.append(f'{what}: {name}')

    # page -> bridge -> launcher
    functions = dict(re.findall(r"(?m)^    (\w+): (?:async )?\(?[\w, ]*\)? => (?:call|request)\('([\w-]+)'", bridge))
    used = set(re.findall(r'\bapi\.(\w+)', script)) - {'on'}
    compare('the page calls it, the bridge does not have it', set(functions), used)
    compare('the bridge has it, the page never calls it', used, set(functions))
    dispatch = host[host.index('private async Task<object> DispatchRpc'):host.index('private const string BadKeychip')]
    scores = host[host.index('private async Task<object> ScoreRpc'):host.index('private Task ImportScoresAsync')]
    cases = set(re.findall(r'(?m)^                case "([\w-]+)":', dispatch)) | set(re.findall(r'(?m)^                case "([\w-]+)":', scores))
    compare('the bridge sends it, the launcher does not answer', cases, set(functions.values()))
    compare('the launcher answers it, the bridge never sends it', set(functions.values()), cases)

    # launcher -> page
    pushed = set(re.findall(r'\bPush\("([\w-]+)"', host))
    heard = set(re.findall(r"api\.on\('([\w-]+)'", script))
    compare('the launcher pushes it, the page does not hear it', heard, pushed)
    compare('the page listens to it, the launcher never pushes it', pushed, heard)

    # settings by name
    keys = set(re.findall(r'"(\w+)"', re.search(r'PlayKeys =\s*\{(.*?)\}', host, re.S).group(1)))
    settings = pages['settings.js']
    sent = set(re.findall(r"\w+: '(\w+)'", re.search(r'PLAY_SWITCHES = \{(.*?)\}', settings, re.S).group(1)))
    sent |= set(re.findall(r"\['sc\w+', '(\w+)'\]", pages['scores.js'])) | {'touchOffsetMs'}
    compare('the page sets it, the launcher does not take it', keys, sent)
    compare('the launcher takes it, the page never sets it', sent, keys)

    # elements
    ids = set(re.findall(r'\bid="([\w-]+)"', page))
    made = set(re.findall(r'\bid="(\w+)"', script))
    wanted = set(re.findall(r"\$\('([\w-]+)'\)", script))
    compare('a script looks for it, the page does not have it', ids | made, wanted)
    # The rest of the ids are reached through tables, selectors or the stylesheet: their name has to stand somewhere.
    everything = script + text(UI / 'app.css')
    compare('nothing uses this element', set(re.findall(r'[\w-]+', everything)) | {i for i in ids if i.startswith('pane-')} | {'shell'}, ids)
    double = [i for i in ids if len(re.findall(rf'\bid="{i}"', page)) > 1]
    compare('two elements share it', set(), set(double))

    # styles: a class that nothing carries is left over
    css = re.sub(r'/\*.*?\*/', '', text(UI / 'app.css'), flags=re.S)
    selectors = ' '.join(re.findall(r'([^{}]+)\{', css))
    classes = set(re.findall(r'\.([a-z][\w-]*)', selectors))
    words = set(re.findall(r'[\w-]+', page + script)) | {f'l{n}' for n in range(6)}
    compare('a style nothing carries', words, classes)

    left = [p.name for p in UI.iterdir() if p.suffix in ('.js', '.css') and p.name not in page]
    compare('a file the page does not load', set(), set(left))

    print(f'{len(functions)} channels, {len(pushed)} pushes, {len(ids)} elements, {len(classes)} styles, {len(pages)} scripts')
    for problem in problems:
        print('FAIL', problem)
    print('PASS UiContract' if not problems else f'{len(problems)} problem(s)')
    return 1 if problems else 0


sys.exit(main())
