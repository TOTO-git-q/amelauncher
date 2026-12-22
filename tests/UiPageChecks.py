"""Opens the launcher's page in headless Edge with a made-up launcher behind it (tests/ui/host.js) and uses it.

    python tests/UiPageChecks.py [check ...] [--ui folder] [--shots folder]

Checks: controls setup play songs scores controller settings dialogs messages. Without a name all of them run,
about 30 s together. Needs playwright; no browser window is shown and nothing leaves this computer.
"""
import argparse, functools, http.server, pathlib, sys, threading

from playwright.sync_api import sync_playwright

ROOT = pathlib.Path(__file__).resolve().parent.parent
MAIN, SECOND = '12345678901234567890', '21098765432109876543'   # the made-up launcher's cards


class Quiet(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *args):
        pass


class Page:
    """One fresh page, and what it asked the launcher for."""

    def __init__(self, browser, url, shots, size=(1040, 720), before=''):
        self.shots = shots
        self.p = browser.new_page(viewport={'width': size[0], 'height': size[1]})
        self.errors = []
        self.p.on('pageerror', lambda e: self.errors.append(str(e)))
        self.p.on('console', lambda m: self.errors.append(m.text) if m.type == 'error' else None)
        self.p.route('**/favicon.ico', lambda route: route.fulfill(status=204))   # the browser asks for one, the launcher does not
        self.p.add_init_script(path=str(ROOT / 'tests' / 'ui' / 'host.js'))
        if before:
            self.p.add_init_script(before)
        self.p.goto(url + '/index.html')
        self.p.wait_for_function('typeof S !== "undefined" && S !== null')
        self.p.wait_for_timeout(250)

    def __getattr__(self, name):
        return getattr(self.p, name)

    def calls(self, ch=None):
        got = self.p.evaluate('window.__calls.splice(0)')
        return [c for c in got if ch is None or c[0] == ch]

    def settle(self, ms=120):
        self.p.wait_for_timeout(ms)

    def does(self, act, *expected):
        """act() has to send exactly this message; others, like reads that follow, may come along."""
        self.calls()
        act()
        self.settle()
        got = self.calls()
        assert list(expected) in got, f'expected {list(expected)}, got {got}'

    def push(self, ch, value):
        self.p.evaluate('([ch, value]) => window.__push(ch, value)', [ch, value])
        self.settle()

    def state(self, js):
        """Changes the launcher's state and lets it send it."""
        self.p.evaluate(f'(() => {{ const s = window.__state; {js}; window.__push("state", s); }})()')
        self.settle(300)

    def tab(self, name):
        self.p.click(f'.nav-tab[data-tab="{name}"]')
        self.settle(300)

    def enter(self, field, text):
        self.p.fill(field, text)
        self.p.press(field, 'Tab')

    def shot(self, name):
        if self.shots:
            self.p.screenshot(path=str(self.shots / (name + '.png')))

    def done(self):
        bad = self.errors + [c[1] for c in self.calls('ui-error')]
        self.p.close()
        assert not bad, 'script errors: ' + ' | '.join(bad)


CHECKS = {}


def check(f):
    CHECKS[f.__name__] = f
    return f


@check
def controls(open):
    """Every button, switch, list and field on the page does something."""
    page = open()
    silent = page.evaluate('''() => {
        const read = ['inServer', 'inKey', 'inCard', 'onlineApiUrl', 'pName', 'pServer', 'pAimeDb', 'pKey', 'aimeNewName', 'aimeNewCode', 'agentMcpUrl'];
        const waits = ['btnCopyMcpJson'];   // gets its text when the dialog opens
        return [...document.querySelectorAll('button, input, select, [role=button]')]
          .filter(e => !e.onclick && !e.onchange && !e.oninput && !e.onkeydown && !read.includes(e.id) && !waits.includes(e.id)).map(e => e.outerHTML.slice(0, 120));
    }''')
    assert not silent, 'no handler: ' + '\n'.join(silent)
    page.done()


@check
def setup(open):
    page = open(before='window.__state.setupDone = false; window.__state.game = null; window.__state.player = null;')
    assert page.is_visible('#pickzone') and not page.is_visible('#navBar') and not page.is_visible('#btnRetryRoot')
    page.shot('setup-pick')
    page.does(lambda: page.click('#btnPickDir'), 'pick', 'dir')
    page.state('s.lostRoot = "X:/gone/Package"')
    assert 'X:/gone/Package' in page.inner_text('#lostRoot')
    page.does(lambda: page.click('#btnRetryRoot'), 'setup-cancel')
    page.state('s.lostRoot = ""; s.pending = { source: "X:/games/Package", version: "SDEZ 1.70", packs: 12, loaders: 3 }')
    facts = page.inner_text('#planFacts')
    assert all(word in facts for word in ('X:/games/Package', 'SDEZ 1.70', '12 个', '旧加载器'))
    page.shot('setup-plan')
    page.evaluate('() => { window.__state.game = { version: "SDEZ 1.70", root: "X:/games/Package", optionPacks: 12 }; }')
    page.does(lambda: page.click('#btnInstall'), 'setup-run')
    page.settle(300)
    assert page.is_visible('#acct') and page.input_value('#inServer') == 'play.example.net' and page.input_value('#inCard') == MAIN
    page.shot('setup-account')
    page.click('#btnUseOld')
    page.does(lambda: page.click('#btnFinish'), 'setup-finish',
              {'server': 'old.example', 'keychip': 'TEST-11111111111', 'card': MAIN, 'aimeDb': 'aime.old.example'})
    page.settle(300)
    assert page.is_visible('#btnStart') and page.is_visible('#navBar')
    page.done()


@check
def play(open):
    page = open()
    page.settle(300)
    page.shot('play')
    assert '321 次游玩' in page.inner_text('#pbStat') and page.inner_text('#pbRating') == '15234' and 'rainbow' in page.get_attribute('#pbRating', 'class')
    assert '2 条成绩' in page.inner_text('#scoreHint')
    page.does(lambda: page.select_option('#profileSel', 'offline'), 'profile-select', 'offline')
    assert page.input_value('#profileSel') == 'offline'
    page.click('[data-chip="audio"]')
    assert '蓝牙' in page.inner_text('#toastText')
    page.click('#toastClose')
    assert not page.is_visible('#toast') and not page.is_visible('#btnHealNet') and not page.is_visible('#btnKillStale')
    page.push('checks', {**page.evaluate('S.checks'), 'network': {'state': 'bad', 'text': '连不上。'}, 'leftover': True})
    page.does(lambda: page.click('#btnHealNet'), 'network-heal')
    page.click('#btnKillStale')
    page.does(lambda: page.click('#confirmYes'), 'kill-stale-game')
    page.does(lambda: page.click('#btnStart'), 'start')
    page.settle(1200)
    assert page.is_visible('#btnStop') and page.inner_text('#playtime') != '00:00' and page.is_disabled('#profileSel')
    page.shot('play-running')
    page.does(lambda: page.click('#btnFocus'), 'focus')
    page.does(lambda: page.click('#btnCard'), 'card-swipe')
    page.click('#btnStop')
    page.click('#confirmNo')
    assert not page.calls('stop')
    page.click('#btnStop')
    page.does(lambda: page.click('#confirmYes'), 'stop')
    assert page.is_visible('#btnStart') and page.inner_text('#playtime') == '00:00'
    page.state('s.running = true; s.stage = "正在准备…"')
    assert page.is_disabled('#btnStop') and page.inner_text('#stage') == '正在准备…'
    page.state('s.running = false; s.player = null')
    assert not page.is_visible('#playerBanner')
    page.done()


@check
def songs(open):
    page = open()
    page.click('#playerBanner')
    page.settle(900)
    assert page.is_visible('#galaxyCanvas') and page.get_attribute('.rail-item[data-lens="b50"]', 'aria-pressed') == 'true'
    page.shot('songs-stars-b50')
    for mode in ('bpm', 'notes', 'era', 'ring'):
        page.click(f'.gmode[data-gmode="{mode}"]')
        page.settle(700)
        page.shot('songs-stars-' + mode)
    page.click('.vbtn[data-view="list"]')
    page.click('.rail-item[data-lens="all"]')
    assert page.locator('#chartlist .song-row').count() == 120
    page.click('#chartlist .more-btn')
    assert page.locator('#chartlist .song-row').count() == 240
    page.click('#chartlist .song-row >> nth=2')
    page.shot('songs-list')
    page.keyboard.press('ArrowDown')
    assert page.evaluate('matched.findIndex(s => s.musicId === selectedId)') == 3
    page.keyboard.press(' ')
    assert page.evaluate('!!metronome')
    page.keyboard.press('Escape')
    assert not page.evaluate('!!metronome')
    page.keyboard.press('/')
    page.keyboard.type('方程式')
    assert page.evaluate('matched.length > 0 && matched.every(s => s.title.includes("方程式"))')
    page.keyboard.press('Escape')
    assert page.input_value('#localChartSearch') == ''
    page.fill('#localChartSearch', '没有这首歌')
    page.shot('songs-miss')
    page.does(lambda: page.click('#btnMissImport'), 'pick', 'other')
    page.click('#btnMissOnline')
    page.settle(300)
    assert page.is_visible('#onlinePane') and page.input_value('#onlineQuery') == '没有这首歌' and page.locator('#onlineList .list-row').count() == 20
    page.shot('songs-online')
    page.does(lambda: page.click('#onlineList .list-row >> nth=1 >> button'), 'chart-online-import',
              {'url': 'https://majdata.net/api3/api', 'id': 'o1', 'title': '在线曲 1', 'artist': '某某', 'designer': '某谱师', 'imageUrl': ''})
    page.fill('#onlineQuery', '坏掉')
    page.press('#onlineQuery', 'Enter')
    page.settle(200)
    assert '连不上谱源' in page.inner_text('#onlineList')
    page.fill('#onlineApiUrl', 'https://other.example/api')
    page.does(lambda: page.click('#btnOnlineApiApply'), 'chart-online-list', {'url': 'https://other.example/api', 'query': '坏掉', 'sort': 0, 'page': 0})
    page.click('#tabLibrary')
    page.fill('#localChartSearch', '')
    page.click('.rail-item[data-lens="custom"]')
    page.click('#chartlist .song-row >> nth=0')
    song = page.evaluate('selectedId')
    page.click('#btnInspDel')
    page.shot('songs-delete')
    page.does(lambda: page.click('#confirmYes'), 'chart-delete', song)
    page.click('.rail-item[data-lens="unplayed"]')
    assert not page.evaluate('matched.some(s => scoreMap.has(s.musicId))')
    page.click('#btnFatePick')
    page.settle(700)
    assert page.evaluate('matchedIds.has(selectedId)')
    page.click('#btnImportMenu')
    page.shot('songs-import')
    page.does(lambda: page.click('#btnAddChart'), 'chart-add')
    page.click('#btnImportMenu')
    page.click('#btnTogglePacks')
    page.shot('songs-packs')
    page.does(lambda: page.click('#packlist input'), 'pack-toggle', 'A950', False)
    page.does(lambda: page.click('#btnOwnFolder'), 'open-folder', 'charts')
    page.keyboard.press('Escape')
    assert not page.is_visible('#packwin')
    page.push('library', {'ready': False, 'charts': [], 'packs': [], 'issues': []})   # the songs are read again
    page.shot('songs-loading')
    assert page.locator('#chartlist .ngo-skeleton').count() > 3
    page.done()
    page = open(size=(600, 700))
    page.tab('charts')
    page.shot('songs-narrow')
    page.done()


@check
def scores(open):
    page = open()
    page.settle(300)
    page.click('#scoreHint')
    page.settle(300)
    page.shot('scores')
    text = page.inner_text('#deskMain')
    assert '2 条等下次登录补传' in text and '服务器没有收' in text and 'FC → AP' in text and 'DX +32' in text
    assert page.locator('#deskMain .desk-row').count() == 4 + 3 + 3 + 1
    assert 'MuNET，游客局' in text and 'DX 1800' in text and page.locator('#deskMain .desk-change > b', has_text='100.5678%').count() == 2
    page.does(lambda: page.click('[data-disown]'), 'scores-not-mine', page.evaluate('D.waiting[0].musicId'), 3, True)
    page.does(lambda: page.click('[data-own]'), 'scores-not-mine', page.evaluate('D.notMine[0].musicId'), 3, False)
    page.does(lambda: page.click('#btnClaim'), 'scores-claim')
    page.does(lambda: page.click('#toastActs button'), 'jine-action', 'k', 0)
    page.click('[data-undo="1"]')
    page.does(lambda: page.click('#confirmYes'), 'scores-undo', 'b.jsonl')
    page.does(lambda: page.click('#btnScoreExport'), 'scores-export')
    page.does(lambda: page.click('#btnScoreImport'), 'scores-import')
    page.does(lambda: page.click('#btnScoreFolder'), 'scores-folder')
    page.does(lambda: page.click('#scCarryOver'), 'sinmod-config-set', {'scoreCarryOver': False})
    page.does(lambda: page.click('#scOffline'), 'sinmod-config-set', {'offlineScores': False})
    page.does(lambda: page.click('#scAutoSave'), 'sinmod-config-set', {'scoreAutoSave': False})
    book = page.evaluate('window.__book')
    nothing = {**book, 'waiting': [], 'unclaimed': 0, 'batches': [], 'notMine': []}
    page.push('scores', nothing)
    assert '没有要补传的' in page.inner_text('#deskMain') and page.evaluate('$("scoreHint").hidden')
    page.shot('scores-even')
    page.push('scores', {**nothing, 'recent': [], 'plays': 0, 'offlinePlays': 0, 'charts': 0, 'clouds': [], 'rating': 0, 'ratingAt': ''})
    page.shot('scores-never')
    page.push('scores', {**nothing, 'card': '', 'clouds': []})
    page.shot('scores-nocard')
    assert not page.is_visible('.desk-side') and page.is_disabled('#btnScoreExport')
    page.click('#deskMain button')
    assert page.is_visible('#pane-settings')
    page.done()


@check
def controller(open):
    page = open()
    page.does(lambda: page.tab('controller'), 'hid-start')
    page.push('hid', {'ev': 'state', 'buttons': [1, 5], 'zones': [0, 16, 33], 'sys': ['test']})
    assert page.inner_text('#ringMid').split('\u3000') == ['按键 1', '按键 5', 'A1', 'C1', 'E8', 'Test'], page.inner_text('#ringMid')
    page.shot('controller-test')
    assert page.locator('#disc .on').count() == 5
    page.click('#btnClearTest')
    page.does(lambda: page.click('#tabCalib'), 'hid-stop')
    page.settle(300)
    page.shot('controller-settings')
    page.does(lambda: page.enter('#aJudgeA', '0.25'), 'controller-set', 'judgeA', 0.25)
    page.does(lambda: page.select_option('#aFn select >> nth=1', 'card.next'), 'controller-set', 'fn2', 'card.next')
    page.does(lambda: page.click('#aLedOn'), 'controller-set', 'ledOn', True)
    page.does(lambda: page.click('#cToolPick'), 'vendor-tool-pick')
    page.does(lambda: page.click('#cTool'), 'vendor-tool-open')
    assert page.is_visible('#cToolRunBadge')
    page.does(lambda: page.click('#cToolClose'), 'vendor-tool-close')
    page.does(lambda: page.click('#cToolDir'), 'vendor-tool-folder')
    page.does(lambda: page.click('#cDriverDrop'), 'vendor-tool-update')
    page.does(lambda: page.click('#aUsbFix'), 'usb-suspend-disable')
    page.does(lambda: page.click('#aUsbBtn'), 'open-power-options')
    page.does(lambda: page.click('#aSoundBtn'), 'open-sound-settings')
    page.click('#tabTest')   # and then the game takes the controller
    page.settle()
    page.calls()
    page.state('s.running = s.started = true')
    assert page.calls('hid-stop') and '归游戏' in page.inner_text('#cNote')
    page.state('s.running = s.started = false')
    assert page.calls('hid-start')
    page.does(lambda: page.tab('play'), 'hid-stop')
    page.done()


@check
def settings(open):
    page = open(size=(1040, 1500))
    page.tab('settings')
    page.shot('settings')
    page.does(lambda: page.select_option('#sMon', 'auto'), 'settings-set', {'monitor': 'auto'})
    page.does(lambda: page.select_option('#sWin', 'window'), 'settings-set', {'window': 'window'})
    page.does(lambda: page.click('#sExclusive'), 'settings-set', {'exclusive': False})
    page.does(lambda: page.click('#sBoost'), 'settings-set', {'boost': False})
    page.does(lambda: page.click('#sSingle'), 'controller-set', 'singlePlayer', False)
    page.does(lambda: page.click('#sFlashMon'), 'flash-display', 'auto')
    page.does(lambda: page.click('#sResetDisp'), 'reset-display')
    for box, key in (('smUnlockAll', 'unlockAll'), ('smInifTicket', 'inifTicket'), ('smInfFreedom', 'infiniteFreedom'), ('smShowDecimal', 'showDecimal'),
                     ('smStatusHudStart', 'statusHudStart'), ('smTimingDisplay', 'timingDisplay'), ('smCenterReticle', 'centerReticle'),
                     ('smDisableMask', 'disableMask'), ('smSyncPortal', 'syncPortal')):
        now = page.is_checked('#' + box)
        page.does(lambda: page.click('#' + box), 'sinmod-config-set', {key: not now})
        assert page.is_checked('#' + box) == (not now), box
    page.does(lambda: page.enter('#smTouchOffsetMs', '-12'), 'sinmod-config-set', {'touchOffsetMs': -12})
    # AmeHud draws three of them; without it they cannot be switched
    page.does(lambda: page.click('#pluginlist input >> nth=0'), 'plugin-toggle', 'ame-hud', False)
    page.settle(300)
    assert page.is_visible('#hudOffNote') and page.is_disabled('#smTimingDisplay') and not page.is_checked('#pluginlist input >> nth=0')
    page.shot('settings-nohud')
    page.does(lambda: page.click('#pluginlist input >> nth=0'), 'plugin-toggle', 'ame-hud', True)
    page.settle(300)
    assert not page.is_visible('#hudOffNote')
    assert page.locator('#pluginlist .compact-row').count() == 4 and page.locator('#pluginlist input').count() == 3
    # channel and account
    assert page.is_disabled('#sSaveAcc')
    page.fill('#sServerIn', 'new.example')
    page.does(lambda: page.click('#sSaveAcc'), 'account-set', {'server': 'new.example', 'aimeDb': 'aime.example.net', 'keychip': 'TEST-00000000000'})
    page.click('#channelList .danger')
    page.does(lambda: page.click('#confirmYes'), 'profile-delete', 'ch-1')
    page.fill('#pName', '新渠道')
    page.fill('#pServer', 'three.example')
    page.does(lambda: page.click('#pAdd'), 'profile-save', {'name': '新渠道', 'server': 'three.example', 'aimeDb': '', 'keychip': ''})
    # cards; the number is covered until it is asked for
    shown = page.inner_text('#aimeWalletList')
    assert MAIN not in shown.replace(' ', '') and '····' in shown
    page.click('.wallet-code >> nth=0')
    assert MAIN in page.inner_text('#aimeWalletList').replace(' ', '')
    page.does(lambda: page.click('#aimeWalletList .wallet-row >> nth=1 >> button >> nth=1'), 'card-use', SECOND)
    page.click('#aimeWalletList .danger >> nth=0')
    page.does(lambda: page.click('#confirmYes'), 'card-delete', MAIN)
    page.fill('#aimeNewName', '第三张')
    page.click('#btnAimeRand')
    page.settle()
    page.does(lambda: page.click('#btnAimeAdd'), 'card-add', {'name': '第三张', 'code': SECOND})
    # tools
    for button, message in (('btnAddMod', ['mod-add']), ('btnReport', ['report']), ('btnSwitchDir', ['pick', 'dir']), ('btnImportFiles', ['pick', 'other']),
                            ('btnLogs', ['open-folder', 'logs']), ('btnCopyPluginSdk', ['plugin-sdk-protocol'])):
        page.does(lambda: page.click('#' + button), *message)
    page.does(lambda: page.click('#btnQuickDiag'), 'expert-diagnose')
    page.shot('settings-checkup')
    page.click('#toastClose')
    # while the game runs, a plugin that needs a restart cannot be switched; the others can
    page.state('s.running = s.started = true')
    assert page.is_disabled('#pluginlist input >> nth=2') and page.is_enabled('#pluginlist input >> nth=1')
    page.click('#smUnlockAll')
    page.settle()
    assert '下次启动游戏' in page.inner_text('#toastText')
    page.click('#smStatusHudStart')
    page.settle()
    assert '回到菜单' in page.inner_text('#toastText')
    # a missing screen and a mode set by hand are shown as such
    page.state('s.running = s.started = false; s.settings.monitor = "missing"; s.settings.window = "custom"; s.settings.early = false')
    assert '没接上' in page.locator('#sMon option:checked').inner_text() and '自定义' in page.locator('#sWin option:checked').inner_text()
    assert page.is_disabled('#smSyncPortal')
    page.done()
    page = open()
    page.tab('settings')
    page.shot('settings-top')
    page.done()


@check
def dialogs(open):
    page = open()
    page.click('[data-act="about"]')
    page.shot('about')
    assert 'SDEZ 1.70' in page.inner_text('#aboutList')
    page.keyboard.press('Escape')
    assert not page.is_visible('#aboutwin')
    page.does(lambda: page.click('[data-act="folder"]'), 'open-folder', 'game')
    page.does(lambda: page.click('[data-win="min"]'), 'win', 'min')
    page.tab('settings')
    page.click('#btnOpenAgent')
    page.settle()
    page.shot('agents')
    assert page.locator('#agentList button').count() == 1
    page.does(lambda: page.click('#agentList button'), 'mcp-agent-register', 'a')
    page.done()


@check
def messages(open):
    page = open()
    page.push('busy', {'label': '正在导入谱面…', 'pct': None})
    assert page.is_visible('#busyBar') and '正在导入' in page.inner_text('#toastText') and page.is_disabled('#btnStart') and not page.is_visible('#toastClose')
    page.shot('busy')
    page.push('busy', {'label': '正在下载…', 'pct': 40})
    assert page.evaluate('$("busyBar").firstElementChild.style.width') == '40%'
    page.push('busy', None)
    assert not page.is_visible('#toast') and page.is_enabled('#btnStart')
    page.push('jine', {'id': 'x', 'text': '卡包里还没有卡。', 'actions': ['去加一张']})
    page.does(lambda: page.click('#toastActs button'), 'jine-action', 'x', 0)
    page.push('open', 'settings')
    assert page.is_visible('#pane-settings')
    page.done()
    # a request that failed is told to the player and written down
    page = open()
    page.evaluate('() => { Promise.reject(new Error("磁盘满了")); }')
    page.settle()
    assert '磁盘满了' in page.inner_text('#toastText') and page.calls('ui-error')
    page.errors.clear()
    # files dropped on the window, and on the driver field
    page.tab('controller')
    page.click('#tabCalib')
    page.settle(300)
    page.calls()
    page.evaluate('''() => { for (const target of ['body', '#cDriverDrop']) {
        const files = new DataTransfer();
        files.items.add(new File(['x'], 'a.zip'));
        const at = document.querySelector(target), send = type => at.dispatchEvent(new DragEvent(type, { bubbles: true, cancelable: true, dataTransfer: files }));
        send('dragenter');
        (window.__cover = window.__cover || []).push(!document.getElementById('dragcover').hidden);
        send('drop');
    } }''')
    page.settle()
    assert page.evaluate('window.__cover') == [True, False] and page.is_hidden('#dragcover')
    assert page.calls('drop') == [['drop', '1 files'], ['drop', 'vendor-tool', '1 files']]
    page.done()


def main():
    args = argparse.ArgumentParser()
    args.add_argument('checks', nargs='*')
    args.add_argument('--ui', default=str(ROOT / 'launcher' / 'ui'))
    args.add_argument('--shots')
    args = args.parse_args()
    unknown = [name for name in args.checks if name not in CHECKS]
    if unknown:
        sys.exit(f'no such check: {unknown}; there are {list(CHECKS)}')
    shots = pathlib.Path(args.shots) if args.shots else None
    if shots:
        shots.mkdir(parents=True, exist_ok=True)
    server = http.server.ThreadingHTTPServer(('127.0.0.1', 0), functools.partial(Quiet, directory=args.ui))
    threading.Thread(target=server.serve_forever, daemon=True).start()
    url = f'http://127.0.0.1:{server.server_port}'
    failed = 0
    with sync_playwright() as driver:
        browser = driver.chromium.launch(channel='msedge', headless=True)
        for name in args.checks or CHECKS:
            try:
                CHECKS[name](lambda **more: Page(browser, url, shots, **more))
                print('PASS', name, flush=True)
            except Exception as error:
                failed += 1
                print('FAIL', name, type(error).__name__, str(error)[:1500], flush=True)
                if shots:
                    for page in browser.contexts[-1].pages[-1:] if browser.contexts else []:
                        page.screenshot(path=str(shots / f'FAIL-{name}.png'))
        browser.close()
    server.shutdown()
    return 1 if failed else 0


if __name__ == '__main__':
    sys.exit(main())
