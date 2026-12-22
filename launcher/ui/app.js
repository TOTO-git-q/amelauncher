// AmeLauncher. This file holds what all pages share, the first start, the play page and the dialogs; songs.js,
// scores.js, controller.js and settings.js are the other pages. The five share these names, and nothing here
// runs before the last of them is loaded.
const api = window.ngo;
const $ = id => document.getElementById(id);
const $$ = (selector, root = document) => [...root.querySelectorAll(selector)];
const esc = text => String(text ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

let S = null;                                                  // the launcher: game, account, settings, plugins
let L = { ready: false, charts: [], packs: [], issues: [] };   // the songs
let D = null;                                                  // the score book of the active card
let tab = 'play';

window.onerror = (message, _, line, column, error) => api.uiError(`${message} @${line}:${column} ${(error && error.stack) || ''}`);
window.onunhandledrejection = e => {
  const why = e.reason;
  api.uiError('reject: ' + ((why && (why.stack || why.message)) || why));
  showToast('没有完成：' + ((why && why.message) || why));
};

// "12-21 19:58" on the player's own clock.
function when(iso) {
  const d = new Date(iso);
  if (!iso || isNaN(d)) return '';
  const two = n => String(n).padStart(2, '0');
  const year = d.getFullYear() === new Date().getFullYear() ? '' : d.getFullYear() + '-';
  return `${year}${two(d.getMonth() + 1)}-${two(d.getDate())} ${two(d.getHours())}:${two(d.getMinutes())}`;
}

// The colours the game itself gives a rating.
const RATE_COLOURS = [[16000, 'kiwami'], [15000, 'rainbow'], [14500, 'platinum'], [14000, 'gold'], [13000, 'silver'], [12000, 'copper'],
  [10000, 'purple'], [7000, 'red'], [4000, 'yellow'], [2000, 'green'], [1000, 'blue'], [0, 'white']];
function paintRating(el, rating) {
  el.hidden = !rating;
  el.textContent = rating;
  el.className = 'rating-badge ' + RATE_COLOURS.find(([from]) => rating >= from)[1];
}

// Leaves a list alone while the player may have it open.
function fillSelect(el, options, value) {
  if (document.activeElement === el) return;
  const sig = JSON.stringify(options);
  if (el.dataset.sig !== sig) {
    el.dataset.sig = sig;
    el.replaceChildren(...options.map(([id, label]) => new Option(label, id)));
  }
  el.value = value;
}

async function copyText(text, done) {
  await navigator.clipboard.writeText(text);
  showToast(done);
}

// ---------------------------------------------------------------- the message box, shared with a running task
let toast = null, toastTimer = 0;

// A question or a list stays until it is answered or closed.
function showToast(text, actions = [], stay = actions.length > 0 || text.includes('\n')) {
  clearTimeout(toastTimer);
  toast = { text, actions };
  paintToast();
  if (!stay) toastTimer = setTimeout(hideToast, Math.min(12000, 3000 + text.length * 80));
}

function hideToast() {
  clearTimeout(toastTimer);
  toast = null;
  paintToast();
}

function paintToast() {
  const busy = S && S.busy;
  $('toast').hidden = !toast && !busy;
  $('toastClose').hidden = !toast;
  $('toastText').textContent = toast ? toast.text : busy ? busy.label : '';
  $('toastActs').hidden = !toast || !toast.actions.length;
  $('toastActs').replaceChildren(...(toast ? toast.actions : []).map((action, i) => {
    const button = document.createElement('button');
    button.className = 'ngo-btn' + (i ? '' : ' primary');
    button.textContent = action.label;
    button.onclick = () => { hideToast(); action.run(); };
    return button;
  }));
  const bar = $('busyBar');
  bar.hidden = !busy;
  bar.classList.toggle('sweep', !!busy && busy.pct == null);
  bar.firstElementChild.style.width = busy && busy.pct != null ? busy.pct + '%' : '';
}

// ---------------------------------------------------------------- pages
const PAGES = {
  play: {},
  charts: { enter: () => showSongs(), leave: () => stopMetronome() },
  controller: { enter: () => showController(), leave: () => stopTest() },
  settings: { enter: () => showSettings() },
};

const inSetup = () => !S.setupDone || !!S.pending || S.needAccount;

function layout() {
  const setup = inSetup();
  $('navBar').hidden = setup;
  $('setupwin').hidden = !setup;
  for (const name in PAGES) $('pane-' + name).hidden = setup || name !== tab;
  for (const button of $$('.nav-tab')) button.setAttribute('aria-selected', String(button.dataset.tab === tab));
  document.querySelector('.sl-viewport').classList.toggle('locked', !setup && tab === 'charts');
}

function switchTab(next) {
  if (!PAGES[next]) return;
  if (tab !== next && PAGES[tab].leave) PAGES[tab].leave();
  tab = next;
  layout();
  if (!inSetup() && PAGES[tab].enter) PAGES[tab].enter();
}

let known = { setup: null, player: '' };

function render(state) {
  S = state;
  layout();
  paintToast();
  const setup = inSetup(), left = known.setup && !setup;
  known.setup = setup;
  if (setup) { renderSetup(); return; }

  const player = JSON.stringify(S.player);
  if (known.player !== player) { known.player = player; takePlayer(); }
  renderPlay();
  if (left && PAGES[tab].enter) PAGES[tab].enter();
  if (tab === 'controller') renderController();
  if (tab === 'settings') renderSettings();
  refreshScores();   // another card, server or switch makes another page of the book
}

// ---------------------------------------------------------------- dialogs
let confirmed = null;

function confirmBox(text, run, label = '确定') {
  $('confirmText').textContent = text;
  $('confirmYes').textContent = label;
  confirmed = run;
  $('modal').hidden = false;
  $('confirmNo').focus();
}

const openDialogs = () => $$('.modal-backdrop').filter(d => !d.hidden);

/** Closes the dialog on top. */
function closeDialog() {
  const top = openDialogs().pop();
  if (!top) return false;
  top.hidden = true;
  if (top.id === 'modal') confirmed = null;
  return true;
}

async function openAgents() {
  const list = await api.mcpAgentsList();
  $('agentMcpUrl').value = list.url;
  $('btnCopyMcpJson').onclick = () => copyText(list.snippet, '已复制 MCP 配置。');
  $('agentList').replaceChildren(...list.agents.map(agent => {
    const row = document.createElement('div');
    row.className = 'compact-row' + (agent.detected ? '' : ' off');
    row.innerHTML = `<div class="grow"><div class="cr-title">${esc(agent.name)}</div><small>${esc(agent.path)}</small></div>` +
      (agent.registered ? '<span class="ngo-tag ok">已接入</span>' : agent.detected ? '<button class="ngo-btn primary">接入</button>' : '<span class="ngo-tag">没装</span>');
    const button = row.querySelector('button');
    if (button) button.onclick = async () => {
      button.disabled = true;
      const r = await api.mcpAgentRegister(agent.id).finally(() => { button.disabled = false; });
      showToast(r.ok ? `已接入 ${agent.name}，重启它就能用。` : r.error);
      if (r.ok) openAgents();
    };
    return row;
  }));
  $('agentwin').hidden = false;
}

function openAbout() {
  const rows = [
    ['版本', `${S.about.release} · ${S.about.built}`],
    ['内核', S.about.kernel],
    ['游戏', `${S.game.version}，${S.game.optionPacks} 个扩展包`],
    ['画面', S.settings.windowNote],
    ['声音', S.settings.soundNote],
    ['目录', S.game.root],
    ['MCP', S.about.mcp],
  ];
  $('aboutList').innerHTML = rows.map(([name, value]) => `<dt>${name}</dt><dd>${esc(value)}</dd>`).join('');
  $('aboutwin').hidden = false;
}

// ---------------------------------------------------------------- first start
const setupTitles = { pickzone: '选择游戏文件夹', plan: '确认这个文件夹', acct: '填上账号' };
let setupStep = '', oldAccount = null;

function renderSetup() {
  const step = S.needAccount ? 'acct' : S.pending ? 'plan' : 'pickzone';
  $('setupTitle').textContent = setupTitles[step];
  for (const id in setupTitles) $(id).hidden = id !== step;
  $('lostRoot').hidden = $('btnRetryRoot').hidden = !S.lostRoot;
  $('lostRoot').textContent = `上次用的 ${S.lostRoot} 现在打不开。`;
  if (step === 'plan') {
    const p = S.pending;
    const facts = [['位置', p.source], ['版本', p.version], ['扩展包', p.packs + ' 个']];
    if (p.loaders) facts.push(['旧加载器', `有 ${p.loaders} 个文件。从这里启动时不加载，也不会删。`]);
    $('planFacts').innerHTML = facts.map(([name, value]) => `<dt>${name}</dt><dd>${esc(value)}</dd>`).join('');
  }
  if (step === 'acct' && setupStep !== 'acct') fillFirstAccount();
  setupStep = step;
}

// What is there already is filled in; the player only adds the rest.
async function fillFirstAccount() {
  const [account, play] = await Promise.all([api.accountGet(), api.sinmodConfigGet()]);
  const card = play.cards.find(c => c.active);
  $('inServer').value = account.server;
  $('inKey').value = account.keychip;
  $('inCard').value = card ? card.code : '';
  oldAccount = account.old;
  $('btnUseOld').hidden = !oldAccount;
}

async function finishSetup() {
  const server = $('inServer').value.trim();
  const r = await api.setupFinish({
    server, keychip: $('inKey').value.trim(), card: $('inCard').value.trim(),
    // The folder's card server goes with the folder's server.
    aimeDb: oldAccount && server === oldAccount.server ? oldAccount.aimeDb : '',
  });
  if (!r.ok) showToast(r.error);
}

// ---------------------------------------------------------------- 启动
let clockTimer = 0;

function runClock(on) {
  if (on === !!clockTimer) return;
  clearInterval(clockTimer);
  clockTimer = 0;
  $('playtime').textContent = '00:00';
  if (!on) return;
  const from = Date.now();
  clockTimer = setInterval(() => {
    const seconds = Math.floor((Date.now() - from) / 1000);
    $('playtime').textContent = String(Math.floor(seconds / 60)).padStart(2, '0') + ':' + String(seconds % 60).padStart(2, '0');
  }, 1000);
}

function renderPlay() {
  $('startrow').hidden = S.running;
  $('runrow').hidden = !S.running;
  $('btnStart').disabled = !!S.busy;
  $('stage').textContent = S.stage;
  for (const id of ['btnFocus', 'btnCard', 'btnStop']) $(id).disabled = !S.started;
  runClock(S.started);
  $('heroMeta').textContent = [S.game.version, S.game.optionPacks + ' 个扩展包', S.game.root].join(' · ');

  const p = S.player;
  $('playerBanner').hidden = !p;
  if (p) {
    $('pbName').textContent = p.name || '本机成绩';
    paintRating($('pbRating'), p.rating);
    $('pbStat').textContent = [p.playCount && p.playCount + ' 次游玩', `打过 ${p.playedSongs} 首`, `SSS+ ${p.sssPlusCount} 首`].filter(Boolean).join(' · ');
  }

  const profiles = $('profileSel');
  fillSelect(profiles, S.profiles.items.map(c => [c.id, c.name]), S.profiles.activeId);
  profiles.disabled = S.running || !!S.busy;
  renderChecks();
  renderHint();
}

function renderChecks() {
  for (const chip of $$('#checks [data-chip]')) {
    const { state, text } = S.checks[chip.dataset.chip];
    chip.className = 'ngo-tag pulse-chip ' + state;
    chip.title = text;
    chip.onclick = () => showToast(text);
  }
  $('btnHealNet').hidden = S.running || !['bad', 'warn'].includes(S.checks.network.state);
  $('btnKillStale').hidden = !S.checks.leftover;
}

function renderHint() {
  const next = D ? D.waiting.filter(w => w.state === 'next').length : 0;
  $('scoreHint').hidden = !next;
  $('scoreHint').textContent = `${next} 条成绩等下次联网登录补传 →`;
}

// ---------------------------------------------------------------- buttons of this file
$('toastClose').onclick = hideToast;
for (const button of $$('.nav-tab')) button.onclick = () => switchTab(button.dataset.tab);
for (const button of $$('[data-win]')) button.onclick = () => api.win(button.dataset.win);
for (const button of $$('[data-act="folder"]')) button.onclick = () => api.openFolder();
for (const button of $$('[data-act="about"]')) button.onclick = openAbout;

$('confirmNo').onclick = $('aboutClose').onclick = $('btnClosePacks').onclick = $('agentClose').onclick = closeDialog;
$('confirmYes').onclick = () => { const run = confirmed; closeDialog(); run(); };
for (const backdrop of $$('.modal-backdrop')) backdrop.onclick = e => { if (e.target === backdrop) closeDialog(); };

$('btnPickDir').onclick = () => api.pick('dir');
$('btnRetryRoot').onclick = $('btnOther').onclick = () => api.setupCancel();
$('btnInstall').onclick = () => api.setupRun();
$('btnRand').onclick = async () => { $('inCard').value = await api.randomCard(); };
$('btnUseOld').onclick = () => {
  for (const [id, value] of [['inServer', oldAccount.server], ['inKey', oldAccount.keychip], ['inCard', oldAccount.card]]) if (value) $(id).value = value;
};
$('btnSkipAcct').onclick = () => api.setupFinish(null);
$('btnFinish').onclick = finishSetup;

$('btnStart').onclick = () => api.start();
$('btnFocus').onclick = () => api.focus();
$('btnCard').onclick = () => api.cardSwipe();
$('btnStop').onclick = () => confirmBox('结束游戏？打到一半的这首不会记下来。', () => api.stop(), '结束');
$('profileSel').onchange = async () => {
  const picked = $('profileSel').value;
  $('profileSel').blur();
  $('profileSel').disabled = true;
  const r = await api.profileSelect(picked).finally(renderPlay);
  if (!r.ok) showToast(r.error);
};
$('btnHealNet').onclick = async () => {
  $('btnHealNet').disabled = true;
  const chip = await api.networkHeal().finally(() => { $('btnHealNet').disabled = false; });
  showToast(chip.text);
};
$('btnKillStale').onclick = () => confirmBox('结束还开着的 Sinmai？里面没存的成绩会丢。', async () => {
  const { killed } = await api.killStaleGame();
  showToast(killed ? `结束了 ${killed} 个进程。` : '没能结束它，请在任务管理器里看一下。');
}, '结束');
$('playerBanner').onclick = () => showBest50();
$('scoreHint').onclick = () => { chartSub = 'scores'; switchTab('charts'); };

window.addEventListener('keydown', e => {
  if (e.key === 'Escape' && closeDialog()) { e.preventDefault(); return; }
  if (S && !inSetup() && tab === 'charts' && !openDialogs().length) songKey(e);
});

// Files can be dropped anywhere. Over the driver field of the controller page they are a driver, elsewhere the
// launcher looks at what they are.
let dragDepth = 0;
const overDriver = e => !!(e.target.closest && e.target.closest('#cDriverDrop'));
function showDrop(over, driver) {
  $('dragcover').hidden = !over || driver;
  $('cDriverDrop').classList.toggle('hot', over && driver);
}
window.addEventListener('dragenter', e => { e.preventDefault(); dragDepth++; showDrop(true, overDriver(e)); });
window.addEventListener('dragover', e => e.preventDefault());
window.addEventListener('dragleave', () => { if (--dragDepth <= 0) { dragDepth = 0; showDrop(false); } });
window.addEventListener('drop', e => {
  e.preventDefault();
  dragDepth = 0;
  showDrop(false);
  if (e.dataTransfer.files.length) api.drop(e.dataTransfer.files, overDriver(e) ? 'vendor-tool' : '');
});

// ---------------------------------------------------------------- start
window.addEventListener('DOMContentLoaded', async () => {
  api.on('state', render);
  api.on('busy', busy => {
    if (!S) return;
    S.busy = busy;
    paintToast();
    if (!inSetup()) renderPlay();
  });
  api.on('checks', checks => {
    if (!S) return;
    S.checks = checks;
    if (inSetup()) return;
    renderChecks();
    if (tab === 'controller') renderController();
  });
  api.on('stage', text => { $('stage').textContent = text; });
  api.on('jine', m => showToast(m.text, m.actions.map((label, i) => ({ label, run: () => api.jineAction(m.id, i) }))));
  api.on('open', switchTab);
  api.on('config', () => { if (!inSetup() && PAGES[tab].enter) PAGES[tab].enter(); });
  api.on('library', takeLibrary);
  api.on('scores', takeScores);
  api.on('hid', takeInput);
  render(await api.state());
});
