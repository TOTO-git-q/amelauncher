// AmeLauncher — Windose 20 launcher UI
const api = window.ngo;
const $ = id => document.getElementById(id);
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

window.onerror = (m, _, l, c, e) => api.uiError(`${m} @${l}:${c} ${(e && e.stack) || ''}`);
window.onunhandledrejection = e => api.uiError('reject: ' + (e.reason && (e.reason.stack || e.reason.message || e.reason)));

let S = null;
let activeTab = 'play';
let chartSub = 'library';
let ctlSub = 'test';
let pending = null;
let smCfg = null;
let onlineApiUrl = 'https://majdata.net/api3/api';

// ---------------------------------------------------------------- Toast & Progress
let toastTimer = null;
function showToast(text, actions = [], persist = false) {
  if (!text) return;
  clearTimeout(toastTimer);
  $('toastText').textContent = text;
  const box = $('toastActs');
  box.innerHTML = '';
  for (const act of actions || []) {
    const b = document.createElement('button');
    b.className = 'ngo-btn' + (act.primary ? ' primary' : '');
    b.textContent = act.label;
    b.onclick = () => { hideToast(); act.onClick && act.onClick(); };
    box.appendChild(b);
  }
  $('toast').hidden = false;
  if (!persist && (!actions || !actions.length)) {
    toastTimer = setTimeout(hideToast, 4600);
  }
}
function hideToast() {
  clearTimeout(toastTimer);
  $('toast').hidden = true;
}
$('toastClose').onclick = hideToast;

api.on('busy', b => {
  if (S) S.busy = b;
  const bar = $('busyBar');
  if (b) {
    $('toastText').textContent = b.label || '处理中…';
    $('toastActs').innerHTML = '';
    bar.hidden = false;
    bar.firstElementChild.style.width = b.pct != null ? b.pct + '%' : '35%';
    $('toast').hidden = false;
  } else {
    bar.hidden = true;
    if (!$('toastActs').children.length) hideToast();
  }
  $('btnStart').disabled = !!b;
});

api.on('open', target => {
  const tab = typeof target === 'string' ? target : (target && target.tab);
  if (tab) switchTab(tab);
});

api.on('jine', m => {
  if (!m || !m.text) return;
  const acts = (m.actions || []).map((a, idx) => ({
    label: a.label,
    primary: idx === 0,
    onClick: () => {
      if (a.act === 'open-settings') { switchTab('settings'); return; }
      if (a.act === 'open-tab' && a.arg) { switchTab(a.arg); return; }
      api.jineAction(m.id, idx);
    }
  }));
  showToast(m.text, acts, acts.length > 0);
});

// ---------------------------------------------------------------- Navigation
function switchTab(tab) {
  if (!['play', 'charts', 'controller', 'settings'].includes(tab)) tab = 'play';
  if (activeTab === 'controller' && tab !== 'controller') stopTest();
  if (activeTab === 'charts' && tab !== 'charts') stopMetronome();
  activeTab = tab;
  document.querySelectorAll('.nav-tab').forEach(b => b.setAttribute('aria-selected', String(b.dataset.tab === tab)));
  for (const k of ['play', 'charts', 'controller', 'settings']) {
    $('pane-' + k).hidden = k !== tab;
  }
  const vp = document.querySelector('.sl-viewport');
  if (vp) vp.classList.toggle('locked', tab === 'charts');
  if (tab === 'charts') showChartSub(chartSub);
  if (tab === 'controller') loadControllerTab();
  if (tab === 'settings') loadSettingsTab();
}
document.querySelectorAll('.nav-tab').forEach(b => {
  b.onclick = () => switchTab(b.dataset.tab);
});

// ---------------------------------------------------------------- Confirm Modal
let confirmCb = null;
function confirmBox(text, yes) {
  $('confirmText').textContent = text;
  confirmCb = yes;
  $('modal').hidden = false;
}
$('confirmNo').onclick = () => { $('modal').hidden = true; confirmCb = null; };
$('confirmYes').onclick = () => { $('modal').hidden = true; const f = confirmCb; confirmCb = null; f && f(); };

// ---------------------------------------------------------------- State -> Screen
function render(st) {
  S = st;
  const setup = !st.setupDone || st.pending || st.needAccount;
  $('navBar').hidden = setup;
  $('setupwin').hidden = !setup;
  for (const k of ['play', 'charts', 'controller', 'settings']) {
    $('pane-' + k).hidden = setup || activeTab !== k;
  }

  if (setup) {
    renderSetup(st);
    return;
  }

  renderPlay(st);
  if (activeTab === 'charts') {
    if (chartSub === 'library') { renderLibrary(); renderPacks(); }
    if (chartSub === 'online' && onlineItems.length) renderOnlineList();
  }
  if (activeTab === 'settings') renderSettingsState(st);
}

// ---------------------------------------------------------------- Setup Wizard
let setupChoice = { skin: true, packs: true, partner: true, plates: true, controller: 'auto', place: 'keep' };
if ($('setupCtlKind')) { $('setupCtlKind').onchange = () => { setupChoice.controller = $('setupCtlKind').value; }; }
function renderSetup(st) {
  pending = st.pending;
  $('pickzone').hidden = !!(pending || st.needAccount);
  $('plan').hidden = !pending || st.needAccount;
  $('acct').hidden = !st.needAccount;
  $('btnSkipPick').hidden = !st.game;
  if (pending) {
    $('planPath').textContent = pending.source;
    drawSteps();
  }
  if (st.needAccount) {
    api.accountGet().then(a => {
      $('acctServer').textContent = a && a.server ? '服务器 · ' + a.server : '';
      if (a && a.keychipValid && !$('inKey').value) $('inKey').value = a.keychip;
      if (a && a.cardValid && !$('inCard').value) $('inCard').value = a.card;
      if (a && a.oldCard) {
        $('btnOldCard').hidden = false;
        $('btnOldCard').textContent = '沿用旧卡 ' + a.oldCard;
        $('btnOldCard').onclick = () => { $('inCard').value = a.oldCard; };
      } else $('btnOldCard').hidden = true;
    });
  }
}

function drawSteps() {
  if (!pending) return;
  const ul = $('steps');
  ul.innerHTML = '';
  const items = [
    ['game', pending.kind === 'archive' ? '解压游戏压缩包' : '关联游戏目录'],
    ['loader', '只读挂载卡带并装好内核'],
    ['skin', '启用 NGO 外观与自带插件', 'skin'],
    ['packs', '导入曲包', 'packs'],
  ];
  for (const [key, label, opt] of items) {
    const li = document.createElement('li');
    li.dataset.step = key;
    li.innerHTML = `<span class="mark">·</span><span>${esc(label)}</span>`;
    if (opt) {
      const cb = document.createElement('input');
      cb.type = 'checkbox'; cb.className = 'ngo-switch'; cb.style.marginLeft = 'auto';
      cb.checked = !!setupChoice[opt];
      cb.onchange = () => { setupChoice[opt] = cb.checked; };
      li.appendChild(cb);
    }
    ul.appendChild(li);
  }
}

$('btnPickDir').onclick = () => api.pick('dir');
$('btnPickZip').onclick = () => api.pick('zip');
$('btnOther').onclick = () => api.setupCancel();
document.querySelectorAll('[data-skip="guide"]').forEach(b => { b.onclick = () => api.setupSkip(); });
$('btnInstall').onclick = () => api.setupRun(setupChoice);
$('btnRand').onclick = async () => { $('inCard').value = await api.randomCard(); };
$('btnSkipAcct').onclick = () => api.setupFinish({ skip: true });
$('btnFinish').onclick = async () => {
  const r = await api.setupFinish({ keychip: $('inKey').value.trim(), card: $('inCard').value.trim() });
  if (r && !r.ok) showToast(r.why === 'keychip' ? 'Keychip 格式不对' : '卡号需要 20 位数字');
};

// ---------------------------------------------------------------- Surface 1: Play
let playTimer = null, playStart = 0;
let lastProfileSig = '', switchingProfile = false;

function renderPlay(st) {
  $('startrow').hidden = !!st.running;
  $('runrow').hidden = !st.running;
  if (st.running && !playTimer) {
    playStart = Date.now();
    playTimer = setInterval(() => {
      const s = Math.floor((Date.now() - playStart) / 1000);
      $('playtime').textContent = String(Math.floor(s / 60)).padStart(2, '0') + ':' + String(s % 60).padStart(2, '0');
    }, 1000);
  }
  if (!st.running && playTimer) { clearInterval(playTimer); playTimer = null; $('playtime').textContent = '00:00'; }
  $('stage').textContent = st.running && st.stage ? st.stage : '运行中';
  $('btnStart').disabled = !!st.busy;

  if (st.game) {
    $('heroMeta').textContent = (st.game.version ? st.game.version + ' · ' : '') + st.game.root;
  }

  // Player Sanctuary Banner (real local profile + B50 jump)
  const p = st.player;
  const pb = $('playerBanner');
  if (p && (p.name || p.rating > 0 || p.playedSongs > 0)) {
    pb.hidden = false;
    $('pbName').textContent = p.name || 'PLAYER';
    const r = p.rating || 0;
    const rCls = r >= 15000 ? 'rainbow' : r >= 14500 ? 'platinum' : r >= 14000 ? 'gold' : r >= 13000 ? 'purple' : '';
    $('pbRating').textContent = String(r);
    $('pbRating').className = 'rating-badge' + (rCls ? ' ' + rCls : '');
    const totalSongs = (st.charts || []).length;
    $('pbStat').textContent = `${p.playCount || 0} PC · 点亮 ${p.playedSongs || 0}/${totalSongs} · SSS+ ${p.sssPlusCount || 0}`;
  } else {
    pb.hidden = true;
  }

  // Profiles
  const sel = $('profileSel');
  const prof = st.profiles;
  if (prof && prof.items) {
    const sig = prof.items.map(p => `${p.id}|${p.name}|${p.mode}`).join(';;');
    if (sig !== lastProfileSig) {
      lastProfileSig = sig;
      sel.innerHTML = prof.items.map(p =>
        `<option value="${esc(p.id)}">${esc(p.name)}</option>`).join('');
    }
    if (!switchingProfile) sel.value = prof.activeId || 'online';
    sel.disabled = !!st.running || !!st.busy || switchingProfile;
  }

  // Hardware Pulse Chips
  const c = st.checks || {};
  document.querySelectorAll('#checks .pulse-chip').forEach(btn => {
    const k = btn.dataset.chip;
    const v = c[k] || 'none';
    btn.className = 'ngo-tag pulse-chip ' + v;
    btn.onclick = () => showToast(describeCheck(k, v, c));
  });
  $('btnHealNet').hidden = !(c.network === 'bad' && !c.offlineMode);
  $('btnKillStale').hidden = !c.port19874Busy;
}

function describeCheck(k, v, c) {
  if (k === 'controller') return c.controllerName ? `手台已连接：${c.controllerName}` : '未检测到手台（键盘游玩不受影响）';
  if (k === 'touch') return v === 'ok' ? '触屏通道正常' : v === 'bad' ? `触屏端口 ${c.touchPort || ''} 存在冲突` : '未检测到串口触屏';
  if (k === 'network') return c.offlineMode ? '当前处于离线绿网模式' : v === 'ok' ? `服务器连通：${c.server || ''}` : `服务器不可达：${c.server || ''}`;
  if (k === 'audio') return c.audioName ? `输出设备：${c.audioName}${c.audioSampleRate ? ` (${c.audioSampleRate} Hz)` : ''}${c.audioBluetooth ? ' · 蓝牙，已改用共享模式' : ''}` : '未检测到默认音频设备';
  return '状态正常';
}

$('profileSel').onchange = async () => {
  const sel = $('profileSel');
  sel.disabled = switchingProfile = true;
  try {
    const result = await api.profileSelect(sel.value);
    if (!result || !result.ok) showToast(result?.error || '切换渠道失败');
    else if (activeTab === 'settings') await loadSettingsTab();
  } catch (e) { showToast(e.message || '切换渠道失败'); }
  finally {
    switchingProfile = false;
    sel.value = S?.profiles?.activeId || 'online';
    sel.disabled = !!(S?.running || S?.busy);
  }
};
$('btnStart').onclick = () => api.start();
$('btnFocus').onclick = () => api.focus();
$('btnStop').onclick = () => api.stop();
$('btnCard').onclick = () => api.cardSwipe();
$('btnHealNet').onclick = async () => {
  const r = await api.networkHeal();
  showToast(r && r.ok ? '网络已修复' : '未能自动修复网络');
};
$('btnKillStale').onclick = async () => {
  const r = await api.killStaleGame();
  showToast(r && r.killed > 0 ? `已清理 ${r.killed} 个残留进程` : '没有发现残留进程');
};
api.on('stage', t => { if ($('stage')) $('stage').textContent = t || '运行中'; });
$('playerBanner').onclick = () => {
  localLens = (S && S.player && S.player.b50 && S.player.b50.length) ? 'b50' : 'played';
  localLimit = 120;
  chartSub = 'library';
  setLibView('stars');
  switchTab('charts');
};

// ---------------------------------------------------------------- Web Audio Micro-Synth (BPM Metronome + Controller Feedback)
let audioCtx = null;
function getAudioCtx() {
  if (!audioCtx) {
    const AC = window.AudioContext || window.webkitAudioContext;
    if (AC) audioCtx = new AC();
  }
  if (audioCtx && audioCtx.state === 'suspended') audioCtx.resume().catch(() => {});
  return audioCtx;
}
function playMetronomeTick(accent) {
  const ctx = getAudioCtx();
  if (!ctx) return;
  const now = ctx.currentTime;
  const osc = ctx.createOscillator();
  const gain = ctx.createGain();
  osc.type = accent ? 'triangle' : 'sine';
  osc.frequency.setValueAtTime(accent ? 1320 : 880, now);
  osc.frequency.exponentialRampToValueAtTime(accent ? 660 : 440, now + 0.032);
  gain.gain.setValueAtTime(accent ? 0.16 : 0.10, now);
  gain.gain.exponentialRampToValueAtTime(0.0008, now + 0.042);
  osc.connect(gain); gain.connect(ctx.destination);
  osc.start(now); osc.stop(now + 0.048);
}
let metroTimer = null, metroBpm = 0, metroBeat = 0, metroSongId = null;
function stopMetronome() {
  if (metroTimer) { clearInterval(metroTimer); metroTimer = null; }
  metroBpm = 0; metroBeat = 0; metroSongId = null;
  const btn = $('btnInspBpm');
  if (btn) btn.classList.remove('playing');
}
function startMetronome(bpm, songId) {
  stopMetronome();
  const safe = Math.max(40, Math.min(320, bpm || 120));
  metroBpm = safe; metroSongId = songId; metroBeat = 0;
  const fire = () => {
    playMetronomeTick((metroBeat++ % 4) === 0);
  };
  fire();
  metroTimer = setInterval(fire, 60000 / safe);
  const btn = $('btnInspBpm');
  if (btn) btn.classList.add('playing');
}
function toggleMetronome(bpm, songId) {
  if (metroTimer && metroSongId === songId) stopMetronome();
  else startMetronome(bpm, songId);
}

let ctlSoundOn = true;
function playCtlFeedback(kind, id) {
  if (!ctlSoundOn) return;
  const ctx = getAudioCtx();
  if (!ctx) return;
  const now = ctx.currentTime;
  const osc = ctx.createOscillator();
  const gain = ctx.createGain();
  if (kind === 'btn') {
    const f = 520 + ((Number(id) || 1) - 1) * 42;
    osc.type = 'triangle';
    osc.frequency.setValueAtTime(f, now);
    osc.frequency.exponentialRampToValueAtTime(f * 0.45, now + 0.028);
    gain.gain.setValueAtTime(0.14, now);
    gain.gain.exponentialRampToValueAtTime(0.001, now + 0.036);
    osc.connect(gain); gain.connect(ctx.destination);
    osc.start(now); osc.stop(now + 0.04);
  } else {
    const ring = String(id || 'A')[0];
    const scale = { A: 784, B: 880, C: 1046.5, D: 659.25, E: 587.33 };
    const base = scale[ring] || 784;
    const idx = parseInt(String(id || '1').slice(1), 10) || 1;
    const f = base * (1 + ((idx - 1) % 8) * 0.035);
    osc.type = 'sine';
    osc.frequency.setValueAtTime(f, now);
    gain.gain.setValueAtTime(0.09, now);
    gain.gain.exponentialRampToValueAtTime(0.001, now + 0.065);
    osc.connect(gain); gain.connect(ctx.destination);
    osc.start(now); osc.stop(now + 0.07);
  }
}

// ---------------------------------------------------------------- Surface 2: Song Cabinet
let onlineSort = 0, onlinePage = 0, onlineItems = [], onlineLoading = false;
let localLens = 'all', localLimit = 120;
let libView = localStorage.getItem('ame.libView') === 'stars' ? 'stars' : 'list';
let galaxyMode = 'ring'; // 'ring' | 'bpm' | 'notes' | 'era'
const galaxyColorMode = 'score'; // score colours when the player has scores, genre colours otherwise
let selectedSongId = null, lastMatchedSongs = [];
let stars = [], starById = new Map(), starHover = null, galaxyRaf = 0, lastStarSig = '';
let matchedIdSet = new Set();
let scoreMap = new Map(), b50Map = new Map(), b50OldIds = [], b50NewIds = [];
let jumpArc = null; // { fromId, toId, t0 }

const GENRE_PALETTE = [
  '#d9c6ff', // 0: maimai
  '#ff85c8', // 1: POPS & アニメ
  '#b692ff', // 2: niconico & ボーカロイド
  '#ff6b81', // 3: 東方Project
  '#72ccff', // 4: ゲーム & バラエティ
  '#ffd166', // 5: オンゲキ & CHUNITHM
  '#f3a4f5', // 6: 宴会場
  '#90f4e4', // 7: 自制
];

function genreSector(s) {
  if (s.category === 'custom') return 7;
  const g = (s.genre || '').toLowerCase();
  if (!g || g === 'maimai') return 0;
  if (g.includes('pops') || g.includes('アニメ')) return 1;
  if (g.includes('niconico') || g.includes('ボーカロイド') || g.includes('vocaloid')) return 2;
  if (g.includes('東方') || g.includes('touhou')) return 3;
  if (g.includes('ゲーム') || g.includes('バラエティ') || g.includes('game')) return 4;
  if (g.includes('オンゲキ') || g.includes('chunithm')) return 5;
  if (g.includes('宴')) return 6;
  return 0;
}
function genreColor(s) {
  return GENRE_PALETTE[genreSector(s)] || '#cbbef2';
}
function hash01(n) {
  const x = Math.sin(n * 12.9898 + 78.233) * 43758.5453;
  return x - Math.floor(x);
}
function rankInfo(ach) {
  if (!ach || ach <= 0) return null;
  if (ach >= 100.5) return { label: 'SSS+', cls: 'r-sssp', color: '#90f4e4', rainbow: true, flare: true };
  if (ach >= 100.0) return { label: 'SSS',  cls: 'r-sss',  color: '#90f4e4', glow: true };
  if (ach >= 99.5)  return { label: 'SS+',  cls: 'r-ss',   color: '#ffe675', glow: true };
  if (ach >= 99.0)  return { label: 'SS',   cls: 'r-ss',   color: '#ffd24c' };
  if (ach >= 98.0)  return { label: 'S+',   cls: 'r-s',    color: '#ffab40' };
  if (ach >= 97.0)  return { label: 'S',    cls: 'r-s',    color: '#ff8c38' };
  if (ach >= 94.0)  return { label: 'AAA',  cls: 'r-a',    color: '#ff6fa8' };
  if (ach >= 90.0)  return { label: 'AA',   cls: 'r-a',    color: '#f278b8' };
  if (ach >= 80.0)  return { label: 'A',    cls: 'r-a',    color: '#d47ac9' };
  if (ach >= 75.0)  return { label: 'BBB',  cls: 'r-b',    color: '#55c5ff' };
  return { label: ach >= 70 ? 'BB' : ach >= 60 ? 'B' : ach >= 50 ? 'C' : 'D', cls: 'r-low', color: '#7892d6' };
}
function constTier(c) {
  return c >= 14.6 ? 't-apex' : c >= 14.0 ? 't-boss' : c >= 13.0 ? 't-hi' : c >= 12.0 ? 't-mid' : 't-lo';
}
function comboLabel(c) {
  return c === 4 ? 'AP+' : c === 3 ? 'AP' : c === 2 ? 'FC+' : c === 1 ? 'FC' : '';
}
function syncPlayerCache() {
  scoreMap = new Map();
  b50Map = new Map();
  b50OldIds = [];
  b50NewIds = [];
  const p = S && S.player;
  if (!p) return;
  if (p.scores) {
    for (const [k, v] of Object.entries(p.scores)) scoreMap.set(Number(k), v);
  }
  let oldIdx = 0, newIdx = 0;
  for (const e of p.b50 || []) {
    const slot = e.isNew ? `B15 #${++newIdx}` : `B35 #${++oldIdx}`;
    if (!b50Map.has(e.musicId)) b50Map.set(e.musicId, { ...e, slot });
    if (e.isNew) b50NewIds.push(e.musicId); else b50OldIds.push(e.musicId);
  }
}
function renderGalaxyLegend() {
  const el = $('galaxyLegend');
  if (!el) return;
  el.innerHTML = scoreMap.size > 0
    ? [
        ['rgba(155,138,205,0.55)', '未打'],
        ['#55c5ff', 'B'],
        ['#ff6fa8', 'A'],
        ['#ffab40', 'S'],
        ['#ffe675', 'SS'],
        ['#90f4e4', 'SSS'],
        ['linear-gradient(90deg,#ff85c8,#ffe675,#90f4e4)', 'SSS+'],
      ].map(([c, t]) => `<span class="gl-dot"><i style="background:${c}"></i>${t}</span>`).join('')
    : '<span>颜色 = 流派 · 星点大小 = 物量</span>';
}

function showChartSub(which) {
  chartSub = which;
  $('tabLibrary').setAttribute('aria-checked', String(which === 'library'));
  $('tabOnline').setAttribute('aria-checked', String(which === 'online'));
  $('libraryPane').hidden = which !== 'library';
  $('libTools').hidden = which !== 'library';
  $('onlinePane').hidden = which !== 'online';
  $('onlineTools').hidden = which !== 'online';
  closeImportMenu();
  if (which === 'library') { setLibView(libView); renderLibrary(); }
  if (which === 'online') {
    stopMetronome();
    if (!onlineItems.length && !onlineLoading) loadOnlineCharts(0);
  }
}
$('tabLibrary').onclick = () => showChartSub('library');
$('tabOnline').onclick = () => showChartSub('online');

function setLibView(v) {
  libView = v === 'stars' ? 'stars' : 'list';
  localStorage.setItem('ame.libView', libView);
  document.querySelectorAll('.vbtn').forEach(b => b.setAttribute('aria-checked', String(b.dataset.view === libView)));
  $('chartlist').hidden = libView !== 'list';
  $('galaxyBox').hidden = libView !== 'stars';
  if (libView === 'stars') { recomputeStarTargets(true); kickGalaxyAnim(); }
  else {
    starHover = null; $('galaxyTip').hidden = true;
    const sel = document.querySelector('#chartlist .song-row.sel');
    if (sel) sel.scrollIntoView({ block: 'nearest' });
  }
}
document.querySelectorAll('.vbtn').forEach(b => { b.onclick = () => setLibView(b.dataset.view); });

function closeImportMenu() {
  $('importMenu').hidden = true;
  $('btnImportMenu').setAttribute('aria-expanded', 'false');
}
$('btnImportMenu').onclick = e => {
  e.stopPropagation();
  const open = $('importMenu').hidden;
  $('importMenu').hidden = !open;
  $('btnImportMenu').setAttribute('aria-expanded', String(open));
};
document.addEventListener('click', e => { if (!e.target.closest('.menu-wrap')) closeImportMenu(); });
$('btnImportArchive').onclick = () => { closeImportMenu(); api.pick('update'); };
$('btnAddChart').onclick = () => { closeImportMenu(); api.chartAdd(); };
$('btnTogglePacks').onclick = () => { closeImportMenu(); renderPacks(); $('packwin').hidden = false; };
$('btnClosePacks').onclick = () => { $('packwin').hidden = true; };

document.querySelectorAll('.gmode').forEach(b => {
  b.onclick = () => {
    galaxyMode = b.dataset.gmode;
    document.querySelectorAll('.gmode').forEach(x => x.setAttribute('aria-checked', String(x === b)));
    recomputeStarTargets();
    kickGalaxyAnim();
  };
});

function ownedTitleSet() {
  const set = new Set();
  for (const s of (S && S.charts) || []) if (s && s.title) set.add(s.title.trim().toLowerCase());
  return set;
}

function computeLibraryContentSig(all) {
  let h = 2166136261 >>> 0;
  const mix = str => {
    for (let i = 0; i < str.length; i++) {
      h ^= str.charCodeAt(i);
      h = Math.imul(h, 16777619) >>> 0;
    }
  };
  for (let i = 0; i < all.length; i++) {
    const s = all[i];
    if (!s) continue;
    mix(`${s.musicId}|${s.title || ''}|${s.artist || ''}|${s.bpm || 0}|${s.maxConst || 0}|${s.maxNotes || 0}|${s.category || ''}|${s.packLabel || ''};`);
  }
  return `${all.length}:${h.toString(16)}`;
}

function syncStars(all) {
  const sig = computeLibraryContentSig(all);
  if (sig === lastStarSig) return;
  lastStarSig = sig;
  starById = new Map();
  stars = all.map((s, idx) => {
    const st = {
      s, x: 0.5, y: 0.5, tx: 0.5, ty: 0.5,
      r: Math.max(1.6, Math.min(4.0, 1.6 + ((s.maxNotes || 400) / 1450) * 2.4)),
      genreCol: genreColor(s),
      sector: genreSector(s),
      seed: hash01(s.musicId || idx + 1)
    };
    starById.set(s.musicId, st);
    return st;
  });
  recomputeStarTargets(true);
}

function ringRadii(w, h) {
  const ry = Math.min(h * 0.40, w * 0.36);
  const rx = Math.min(w * 0.38, ry * 1.35);
  return { rx, ry };
}

function recomputeStarTargets(snap = false) {
  const canvas = $('galaxyCanvas');
  const w = (canvas && canvas.clientWidth) || 760;
  const h = (canvas && canvas.clientHeight) || 420;
  const { rx, ry } = ringRadii(w, h);
  const rxN = rx / Math.max(1, w);
  const ryN = ry / Math.max(1, h);
  const maxVer = Math.max(24, ...stars.map(st => st.s.versionId <= 60 ? st.s.versionId : 0));
  for (const st of stars) {
    const s = st.s;
    const c = Math.max(1, Math.min(15.2, s.maxConst || 8));
    const bpm = Math.max(60, Math.min(260, s.bpm || 140));
    const notes = Math.max(80, Math.min(1500, s.maxNotes || 400));
    let nx = 0.5, ny = 0.5;
    if (galaxyMode === 'ring') {
      const sector = (st.sector / 8) * Math.PI * 2 - Math.PI / 2;
      const spread = ((st.seed - 0.5) * 0.74) * (Math.PI * 2 / 8);
      const frac = 0.46 + ((c - 1) / 14.2) * 0.54;
      nx = 0.5 + Math.cos(sector + spread) * rxN * frac;
      ny = 0.5 + Math.sin(sector + spread) * ryN * frac;
    } else if (galaxyMode === 'bpm') {
      nx = 0.05 + ((c - 1) / 14.2) * 0.90 + (st.seed - 0.5) * 0.012;
      ny = 0.90 - ((bpm - 60) / 200) * 0.80;
    } else if (galaxyMode === 'notes') {
      nx = 0.05 + ((c - 1) / 14.2) * 0.90 + (st.seed - 0.5) * 0.012;
      ny = 0.90 - ((notes - 80) / 1420) * 0.80;
    } else {
      const v = s.versionId <= 60 ? s.versionId : maxVer + 1;
      nx = 0.05 + (v / (maxVer + 1.5)) * 0.90 + (st.seed - 0.5) * 0.016;
      ny = 0.90 - ((c - 1) / 14.2) * 0.80;
    }
    st.tx = Math.max(0.03, Math.min(0.97, nx));
    st.ty = Math.max(0.07, Math.min(0.93, ny));
    if (snap) { st.x = st.tx; st.y = st.ty; }
  }
}

function drawGalaxy(nowTs = performance.now()) {
  const canvas = $('galaxyCanvas');
  if (!canvas || canvas.offsetParent === null) return false;
  const dpr = Math.min(2, window.devicePixelRatio || 1);
  const w = canvas.clientWidth, h = canvas.clientHeight;
  if (w <= 0 || h <= 0) return false;
  if (canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)) {
    canvas.width = Math.round(w * dpr);
    canvas.height = Math.round(h * dpr);
    recomputeStarTargets(true);
  }
  const ctx = canvas.getContext('2d');
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.clearRect(0, 0, w, h);

  const cx = w * 0.5, cy = h * 0.5;
  const { rx, ry } = ringRadii(w, h);
  const useScore = galaxyColorMode === 'score' && scoreMap.size > 0;
  const focusStar = starHover || (selectedSongId != null ? starById.get(selectedSongId) : null);

  // Background guide geometry
  ctx.strokeStyle = 'rgba(144, 244, 228, 0.12)';
  ctx.fillStyle = 'rgba(215, 200, 255, 0.65)';
  ctx.font = '10px Consolas, monospace';
  if (galaxyMode === 'ring') {
    for (const frac of [0.44, 0.72, 1.0]) {
      ctx.beginPath(); ctx.ellipse(cx, cy, rx * frac, ry * frac, 0, 0, Math.PI * 2); ctx.stroke();
    }
    // 8 delicate maimai spoke dividers
    ctx.strokeStyle = 'rgba(182, 146, 255, 0.10)';
    for (let i = 0; i < 8; i++) {
      const a = ((i + 0.5) / 8) * Math.PI * 2 - Math.PI / 2;
      ctx.beginPath();
      ctx.moveTo(cx + Math.cos(a) * rx * 0.44, cy + Math.sin(a) * ry * 0.44);
      ctx.lineTo(cx + Math.cos(a) * rx * 1.04, cy + Math.sin(a) * ry * 1.04);
      ctx.stroke();
    }
    const ringLabels = ['maimai', 'POPS', 'VOCALOID', '東方', 'GAME', '音击/中二', '宴', '自制'];
    ctx.textAlign = 'center';
    for (let i = 0; i < 8; i++) {
      const a = (i / 8) * Math.PI * 2 - Math.PI / 2;
      ctx.fillText(ringLabels[i], cx + Math.cos(a) * (rx * 1.15), cy + Math.sin(a) * (ry * 1.11) + 3);
    }
  } else {
    for (let i = 1; i <= 3; i++) {
      const y = h * (i * 0.25);
      ctx.beginPath(); ctx.moveTo(14, y); ctx.lineTo(w - 14, y); ctx.stroke();
    }
    ctx.textAlign = 'right';
    ctx.fillText(galaxyMode === 'bpm' ? '↑ BPM 60–260' : galaxyMode === 'notes' ? '↑ 物量 100–1500' : '↑ 定数 1.0–15.0', w - 10, 18);
    ctx.fillText(galaxyMode === 'era' ? '年代 → (最右为自制)' : '定数 1.0 → 15.0', w - 10, h - 8);
  }

  // B50 Constellation Threads when inspecting B50 lens!
  if (localLens === 'b50' && (b50OldIds.length > 1 || b50NewIds.length > 1)) {
    const drawChain = (ids, stroke) => {
      ctx.save();
      ctx.strokeStyle = stroke;
      ctx.lineWidth = 1.1;
      ctx.beginPath();
      let started = false;
      for (const id of ids) {
        const st = starById.get(id);
        if (!st || !matchedIdSet.has(id)) continue;
        const px = st.x * w, py = st.y * h;
        if (!started) { ctx.moveTo(px, py); started = true; } else ctx.lineTo(px, py);
      }
      ctx.stroke();
      ctx.restore();
    };
    drawChain(b50OldIds, 'rgba(255, 230, 117, 0.28)');
    drawChain(b50NewIds, 'rgba(144, 244, 228, 0.36)');
  }

  // Shooting-star trail when jumping between recommended songs
  let needContinuous = false;
  if (jumpArc) {
    const age = (nowTs - jumpArc.t0) / 520;
    if (age >= 1) {
      jumpArc = null;
    } else {
      needContinuous = true;
      const a = starById.get(jumpArc.fromId), b = starById.get(jumpArc.toId);
      if (a && b) {
        ctx.save();
        ctx.strokeStyle = `rgba(144, 244, 228, ${(1 - age) * 0.85})`;
        ctx.lineWidth = 1.8;
        ctx.setLineDash([4, 4]);
        ctx.beginPath(); ctx.moveTo(a.x * w, a.y * h); ctx.lineTo(b.x * w, b.y * h); ctx.stroke();
        ctx.restore();
      }
    }
  }

  // Laser sightline from ring center to focused star
  if (focusStar && galaxyMode === 'ring') {
    ctx.save();
    ctx.strokeStyle = 'rgba(144, 244, 228, 0.36)';
    ctx.lineWidth = 1;
    ctx.beginPath(); ctx.moveTo(cx, cy); ctx.lineTo(focusStar.x * w, focusStar.y * h); ctx.stroke();
    ctx.restore();
  }

  let moving = false;
  const hueBase = (nowTs * 0.045) % 360;
  let hasSsspVisible = false;

  for (const st of stars) {
    const dx = st.tx - st.x, dy = st.ty - st.y;
    if (Math.abs(dx) > 0.0006 || Math.abs(dy) > 0.0006) {
      st.x += dx * 0.22; st.y += dy * 0.22; moving = true;
    } else {
      st.x = st.tx; st.y = st.ty;
    }
    const px = st.x * w, py = st.y * h;
    const hit = matchedIdSet.has(st.s.musicId);
    const isSel = selectedSongId === st.s.musicId;
    const isHov = starHover === st;
    const sc = scoreMap.get(st.s.musicId);
    const rk = sc ? rankInfo(sc.bestAch) : null;

    let col = st.genreCol;
    let alpha = hit ? 0.86 : 0.10;
    let rad = st.r;

    if (useScore) {
      if (rk) {
        col = rk.rainbow ? `hsl(${(hueBase + st.seed * 160) % 360}, 95%, 76%)` : rk.color;
        alpha = hit ? 0.96 : 0.16;
        rad = st.r + (rk.flare ? 1.15 : rk.glow ? 0.65 : 0.25);
        if (rk.rainbow && hit) hasSsspVisible = true;
      } else {
        col = '#9d8acc';
        alpha = hit ? 0.23 : 0.05;
        rad = Math.max(1.25, st.r * 0.65);
      }
    }

    // Soft halo for SSS / SSS+ / B50 stars
    if (hit && useScore && rk && (rk.flare || rk.glow)) {
      ctx.globalAlpha = rk.flare ? 0.24 : 0.14;
      ctx.fillStyle = col;
      ctx.beginPath(); ctx.arc(px, py, rad + 3.2, 0, Math.PI * 2); ctx.fill();
    }

    ctx.globalAlpha = (isSel || isHov) ? 1 : alpha;
    ctx.fillStyle = isSel ? '#90f4e4' : col;
    ctx.beginPath();
    ctx.arc(px, py, isSel ? rad + 2.2 : isHov ? rad + 1.6 : rad, 0, Math.PI * 2);
    ctx.fill();

    // 4-point starburst flare for SSS+ / AP stars!
    if (hit && useScore && rk && rk.flare) {
      const fl = (isSel || isHov) ? rad + 7.5 : rad + 4.2;
      ctx.globalAlpha = (isSel || isHov) ? 0.9 : 0.55;
      ctx.strokeStyle = col;
      ctx.lineWidth = 1;
      ctx.beginPath();
      ctx.moveTo(px - fl, py); ctx.lineTo(px + fl, py);
      ctx.moveTo(px, py - fl); ctx.lineTo(px, py + fl);
      ctx.stroke();
    }

    if (isSel || isHov) {
      ctx.globalAlpha = 0.72;
      ctx.strokeStyle = '#90f4e4';
      ctx.lineWidth = 1.5;
      ctx.beginPath(); ctx.arc(px, py, rad + 5.5, 0, Math.PI * 2); ctx.stroke();
    }
  }

  // Living Center Maimai Screen HUD inside Ring Mode!
  if (galaxyMode === 'ring') {
    ctx.globalAlpha = 1;
    ctx.textAlign = 'center';
    if (focusStar) {
      const fs = focusStar.s;
      const sc = scoreMap.get(fs.musicId);
      const rk = sc ? rankInfo(sc.bestAch) : null;
      const bpm = fs.bpm || 120;
      const beatPhase = ((nowTs / 1000) * (bpm / 60)) % 1;
      const pulse = 1 - Math.min(1, beatPhase * 2.2);
      needContinuous = true;

      ctx.strokeStyle = `rgba(144, 244, 228, ${0.18 + pulse * 0.42})`;
      ctx.lineWidth = 1.5;
      ctx.beginPath();
      ctx.ellipse(cx, cy, rx * (0.34 + pulse * 0.045), ry * (0.34 + pulse * 0.045), 0, 0, Math.PI * 2);
      ctx.stroke();

      ctx.font = '700 13px Consolas, monospace';
      ctx.fillStyle = rk ? (rk.rainbow ? `hsl(${hueBase}, 95%, 78%)` : rk.color) : '#cbbef2';
      ctx.fillText(rk ? `${rk.label} · ${sc.bestAch.toFixed(2)}%` : `未开荒 · ${fs.maxConst ? fs.maxConst.toFixed(1) : '—'}`, cx, cy - 2);
      ctx.font = '10.5px Consolas, monospace';
      ctx.fillStyle = 'rgba(215, 200, 255, 0.78)';
      const shortTitle = (fs.title || '').length > 16 ? fs.title.slice(0, 15) + '…' : (fs.title || '');
      ctx.fillText(shortTitle, cx, cy + 13);
    } else if (S && S.player) {
      const p = S.player;
      ctx.font = '700 13.5px Consolas, monospace';
      ctx.fillStyle = '#90f4e4';
      ctx.fillText(`${p.name || 'PLAYER'} · ${p.rating || 0}`, cx, cy - 3);
      ctx.font = '10.5px Consolas, monospace';
      ctx.fillStyle = 'rgba(215, 200, 255, 0.75)';
      ctx.fillText(`点亮 ${p.playedSongs || 0}/${stars.length} · SSS+ ${p.sssPlusCount || 0}`, cx, cy + 12);
    } else {
      ctx.font = '700 12px Consolas, monospace';
      ctx.fillStyle = '#90f4e4';
      ctx.fillText(`✦ ${matchedIdSet.size} / ${stars.length}`, cx, cy + 4);
    }
  }

  ctx.globalAlpha = 1;
  const gameRunning = !!(S && S.running);
  return moving || needContinuous || (hasSsspVisible && activeTab === 'charts' && !document.hidden && !gameRunning);
}

if (window.ResizeObserver) new ResizeObserver(() => kickGalaxyAnim()).observe($('galaxyBox'));

function kickGalaxyAnim() {
  if (galaxyRaf) return;
  function step(ts) {
    const again = drawGalaxy(ts);
    galaxyRaf = again ? requestAnimationFrame(step) : 0;
  }
  galaxyRaf = requestAnimationFrame(step);
}

(function bindGalaxyEvents() {
  const canvas = $('galaxyCanvas');
  const tip = $('galaxyTip');
  function pickStar(e) {
    const rect = canvas.getBoundingClientRect();
    const mx = e.clientX - rect.left, my = e.clientY - rect.top;
    let best = null, bestD = 160;
    for (const st of stars) {
      if (!matchedIdSet.has(st.s.musicId)) continue;
      const dx = st.x * rect.width - mx, dy = st.y * rect.height - my;
      const d = dx * dx + dy * dy;
      if (d < bestD) { bestD = d; best = st; }
    }
    return { best, mx, my, w: rect.width, h: rect.height };
  }
  canvas.onmousemove = e => {
    const { best, mx, my, w, h } = pickStar(e);
    if (best !== starHover) { starHover = best; kickGalaxyAnim(); }
    if (!best) { tip.hidden = true; return; }
    const s = best.s;
    const sc = scoreMap.get(s.musicId);
    const rk = sc ? rankInfo(sc.bestAch) : null;
    const b50 = b50Map.get(s.musicId);
    const scoreStr = rk ? ` · ${rk.label} ${sc.bestAch.toFixed(2)}%${b50 ? ' (' + b50.slot + ')' : ''}` : ' · 未开荒';
    tip.innerHTML = `<b>${esc(s.title)}</b><span>${esc(s.artist || '')} · ${s.maxConst ? s.maxConst.toFixed(1) : '—'} · ${s.bpm || '?'} BPM${scoreStr}</span>`;
    tip.hidden = false;
    tip.style.left = Math.min(w - 250, Math.max(8, mx + 12)) + 'px';
    tip.style.top = Math.min(h - 52, Math.max(8, my - 46)) + 'px';
  };
  canvas.onmouseleave = () => { starHover = null; tip.hidden = true; kickGalaxyAnim(); };
  canvas.onclick = e => {
    const { best } = pickStar(e);
    if (best) selectSong(best.s);
  };
})();

function selectSong(s, opts = {}) {
  const prevId = selectedSongId;
  selectedSongId = s ? s.musicId : null;
  if (opts.trail && prevId && selectedSongId && prevId !== selectedSongId) {
    jumpArc = { fromId: prevId, toId: selectedSongId, t0: performance.now() };
  }
  if (metroTimer && s && s.bpm > 0 && metroSongId !== s.musicId) {
    startMetronome(s.bpm, s.musicId);
  } else if (!s) {
    stopMetronome();
  }
  renderInspector(s);
  kickGalaxyAnim();
  let selEl = null;
  document.querySelectorAll('#chartlist .song-row').forEach(el => {
    const on = Number(el.dataset.mid) === selectedSongId;
    el.classList.toggle('sel', on);
    if (on) selEl = el;
  });
  if (opts.scroll && selEl) selEl.scrollIntoView({ block: 'nearest' });
}

function filterByChip(query) {
  localLens = 'all'; localLimit = 120;
  $('localChartSearch').value = query;
  renderLibrary();
}

function findSimilarSongs(target) {
  const all = (S && S.charts) || [];
  if (!target || all.length < 2) return [];
  const tc = target.maxConst || 10, tb = target.bpm || 140;
  return all
    .filter(s => s.musicId !== target.musicId && s.maxConst > 0)
    .map(s => ({
      s,
      dist: Math.abs((s.maxConst || 10) - tc) * 2.2 + Math.abs((s.bpm || 140) - tb) / 70
            + (s.genre === target.genre ? -0.15 : 0)
    }))
    .sort((a, b) => a.dist - b.dist)
    .slice(0, 3)
    .map(x => x.s);
}

function inspectorEmptyHtml() {
  const p = S && S.player;
  const all = (S && S.charts) || [];
  const lit = all.filter(s => scoreMap.has(s.musicId)).length;
  return `<div class="insp-empty">
    <div class="insp-empty-big">${all.length}</div>
    <div>首歌在库${p ? ` · 已点亮 ${lit}` : ''}</div>
    <div class="insp-empty-hint">选一首歌看定数、成绩和节拍<br><kbd>↑</kbd><kbd>↓</kbd> 切歌 · <kbd>Space</kbd> 节拍器 · <kbd>R</kbd> 随机</div>
  </div>`;
}

function renderInspector(s) {
  const box = $('songInspector');
  if (!s) {
    box.innerHTML = inspectorEmptyHtml();
    return;
  }
  const bpm = s.bpm > 0 ? s.bpm : 120;
  const dur = (60 / bpm).toFixed(3) + 's';
  const sc = scoreMap.get(s.musicId);
  const rk = sc ? rankInfo(sc.bestAch) : null;
  const b50 = b50Map.get(s.musicId);
  const lvlScoreMap = new Map();
  if (sc && sc.levels) for (const l of sc.levels) lvlScoreMap.set(l.level, l);

  const bars = (s.levels || []).map(l => {
    const pct = Math.min(100, Math.max(8, ((l.constant || 1) / 15) * 100));
    const tag = ['BAS', 'ADV', 'EXP', 'MAS', 'Re:M'][l.index] || ('L' + l.index);
    const ls = lvlScoreMap.get(l.index);
    const lrk = ls ? rankInfo(ls.ach) : null;
    const rightMeta = lrk
      ? `<span class="rank-tag ${lrk.cls}" style="padding:1px 4px;font-size:9.5px">${lrk.label}</span><span>${ls.ach.toFixed(2)}%</span>`
      : `<span>${l.notes ? Math.round(l.notes) + ' notes' : '—'}</span>`;
    return `<div class="insp-bar">
      <span>${tag}</span>
      <b>${l.constant ? l.constant.toFixed(1) : esc(l.text)}</b>
      <div class="insp-track"><div class="insp-fill l${l.index}" style="width:${pct.toFixed(1)}%"></div></div>
      <span class="insp-bar-meta">${rightMeta}</span>
    </div>`;
  }).join('');

  const scoreStrip = rk
    ? `<div class="insp-score-strip">
         <span class="rank-tag ${rk.cls}">${rk.label}</span>
         <span>${sc.bestAch.toFixed(4)}%</span>
         ${comboLabel(sc.bestCombo) ? `<span class="combo-tag">${comboLabel(sc.bestCombo)}</span>` : ''}
         ${b50 ? `<span class="b50-tag">★ ${b50.slot}</span>` : ''}
         <span class="muted" style="margin-left:auto">游玩 ${sc.plays || 1} 次</span>
       </div>`
    : `<div class="insp-score-strip none"><span>还没打过</span></div>`;

  const chips = [];
  if (s.artist) chips.push(['曲师', s.artist]);
  if (s.designer) chips.push(['谱师', s.designer]);
  if (s.genre) chips.push(['流派', s.genre]);
  if (s.version) chips.push(['时代', s.version]);
  if (!s.base && s.packLabel) chips.push(['曲包', s.packLabel]);

  const sims = findSimilarSongs(s);
  const playingNow = metroTimer && metroSongId === s.musicId;

  const mc = s.maxConst || 0;
  box.innerHTML = `
    <div class="insp-hero">
      <div class="insp-plate ${constTier(mc)}"><b>${mc ? mc.toFixed(1) : '—'}</b><span>${s.dx ? 'DX' : 'STD'}</span></div>
      <div class="insp-head">
        <div class="insp-title">${esc(s.title)}</div>
        <div class="insp-artist">${esc(s.artist || '未知曲师')}${s.hasMovie ? ' · MV' : ''}${s.longMusic ? ' · 长曲' : ''}</div>
        <button id="btnInspBpm" class="bpm-pill${playingNow ? ' playing' : ''}" style="--bpm-dur:${dur}" title="开关这首歌的 BPM 节拍器（Space）">
          <i class="bpm-beat"></i>${bpm} BPM${playingNow ? ' · 播放中' : ''}
        </button>
      </div>
    </div>
    ${scoreStrip}
    <div class="insp-bars">${bars}</div>
    <div class="insp-chips">
      ${chips.map(([k, v]) => `<button class="insp-chip" data-q="${esc(v)}" title="搜索「${esc(v)}」"><i>${k}</i>${esc(v)}</button>`).join('')}
    </div>
    ${sims.length ? `<div class="insp-sim">
      <span class="insp-sim-lbl">手感相近</span>
      <div class="insp-sim-row">${sims.map(x => `<button class="insp-sim-btn" data-sim="${x.musicId}" title="${esc(x.title)} · ${x.maxConst.toFixed(1)} · ${x.bpm} BPM">${esc(x.title)} (${x.maxConst.toFixed(1)})</button>`).join('')}</div>
    </div>` : ''}
    <div class="insp-foot">
      <span class="muted">${s.base ? '游戏本体 · 只读' : esc(s.categoryLabel || s.packLabel || '自制')}</span>
      ${s.base ? '' : '<button id="btnInspDel" class="ngo-btn danger">删除</button>'}
    </div>`;

  $('btnInspBpm').onclick = () => {
    toggleMetronome(bpm, s.musicId);
    renderInspector(s);
  };
  box.querySelectorAll('.insp-chip').forEach(b => { b.onclick = () => filterByChip(b.dataset.q); });
  box.querySelectorAll('.insp-sim-btn').forEach(b => {
    b.onclick = () => {
      const target = ((S && S.charts) || []).find(x => x.musicId === Number(b.dataset.sim));
      if (target) {
        if (!matchedIdSet.has(target.musicId)) { localLens = 'all'; $('localChartSearch').value = ''; renderLibrary(); }
        selectSong(target, { trail: true, scroll: true });
      }
    };
  });
  if (!s.base && $('btnInspDel')) {
    $('btnInspDel').onclick = () =>
      confirmBox(`删除「${s.title}」？`, () => { api.chartDelete(s.musicId, s.packPath); selectSong(null); });
  }
}

function getFilteredSongs(all) {
  const rawQ = $('localChartSearch').value.trim();
  const q = rawQ.toLowerCase();
  let list = all.filter(s => {
    const sc = scoreMap.get(s.musicId);
    if (localLens === 'played' && !sc) return false;
    if (localLens === 'b50' && !b50Map.has(s.musicId)) return false;
    if (localLens === 'almost' && !(sc && sc.bestAch >= 99.0 && sc.bestAch < 100.5)) return false;
    if (localLens === 'sssp' && !(sc && sc.bestAch >= 100.5)) return false;
    if (localLens === 'unplayed' && sc) return false;
    if (localLens === 'recent' && s.base) return false;
    if (localLens === 'boss' && (s.maxConst || 0) < 14.6) return false;
    if (localLens === 'fast' && (s.bpm || 0) < 200) return false;
    if (localLens === 'stamina' && (s.maxNotes || 0) < 1000) return false;
    if (localLens === 'custom' && s.category !== 'custom') return false;
    if (!q) return true;
    const constStr = s.maxConst ? s.maxConst.toFixed(1) : '';
    const rk = sc ? rankInfo(sc.bestAch) : null;
    return `${s.title || ''} ${s.artist || ''} ${s.designer || ''} ${s.genre || ''} ${s.version || ''} ${s.packLabel || ''} ${s.pack || ''} ${constStr} ${rk ? rk.label : ''}`.toLowerCase().includes(q);
  });
  if (localLens === 'played' || localLens === 'sssp') list = [...list].sort((a, b) => (scoreMap.get(b.musicId)?.bestAch || 0) - (scoreMap.get(a.musicId)?.bestAch || 0));
  else if (localLens === 'b50') list = [...list].sort((a, b) => {
    const ba = b50Map.get(a.musicId), bb = b50Map.get(b.musicId);
    if (ba && bb && ba.isNew !== bb.isNew) return ba.isNew ? 1 : -1;
    return (bb?.ach || 0) - (ba?.ach || 0);
  });
  else if (localLens === 'almost') list = [...list].sort((a, b) => (scoreMap.get(b.musicId)?.bestAch || 0) - (scoreMap.get(a.musicId)?.bestAch || 0));
  else if (localLens === 'recent') list = [...list].sort((a, b) => (b.mtime || 0) - (a.mtime || 0));
  else if (localLens === 'boss') list = [...list].sort((a, b) => (b.maxConst || 0) - (a.maxConst || 0));
  else if (localLens === 'fast') list = [...list].sort((a, b) => (b.bpm || 0) - (a.bpm || 0));
  else if (localLens === 'stamina') list = [...list].sort((a, b) => (b.maxNotes || 0) - (a.maxNotes || 0));
  return { list, rawQ };
}

function renderLibrary() {
  const all = (S && S.charts) || [];
  syncPlayerCache();
  renderGalaxyLegend();
  $('packCountBadge').textContent = String(((S && S.packs) || []).filter(p => !p.base).length);
  syncStars(all);

  if (selectedSongId == null) renderInspector(null);
  const hasScores = scoreMap.size > 0;
  const cPlayed = all.filter(s => scoreMap.has(s.musicId)).length;
  const cB50    = all.filter(s => b50Map.has(s.musicId)).length;
  const cAlmost = all.filter(s => { const sc = scoreMap.get(s.musicId); return sc && sc.bestAch >= 99.0 && sc.bestAch < 100.5; }).length;
  const cSssp   = all.filter(s => { const sc = scoreMap.get(s.musicId); return sc && sc.bestAch >= 100.5; }).length;
  const cUnplay = all.length - cPlayed;
  const cRecent = all.filter(s => !s.base).length;
  const cBoss   = all.filter(s => (s.maxConst || 0) >= 14.6).length;
  const cFast   = all.filter(s => (s.bpm || 0) >= 200).length;
  const cStam   = all.filter(s => (s.maxNotes || 0) >= 1000).length;
  const cCustom = all.filter(s => s.category === 'custom').length;

  $('chartsSummary').innerHTML = hasScores
    ? `<div class="rail-meter"><i style="width:${(all.length ? cPlayed / all.length * 100 : 0).toFixed(1)}%"></i></div>
       <div>点亮 <b>${cPlayed}</b> / ${all.length}</div>`
    : `<div>共 <b>${all.length}</b> 首</div>`;
  $('localChartSearch').placeholder = `在 ${all.length} 首里搜歌名、曲师、谱师、定数`;

  const groups = [];
  if (hasScores) {
    groups.push(['成绩', [
      ['all', '全部', all.length],
      cB50 > 0 && ['b50', '★ B50', cB50],
      ['played', '已点亮', cPlayed],
      cAlmost > 0 && ['almost', '差一点 SSS+', cAlmost],
      cSssp > 0 && ['sssp', 'SSS+', cSssp],
      ['unplayed', '没打过', cUnplay],
    ]]);
  } else {
    groups.push(['', [['all', '全部', all.length]]]);
  }
  groups.push(['曲库', [
    ['recent', '新加入', cRecent],
    ['custom', '自制', cCustom],
    ['boss', '14.6+', cBoss],
    ['fast', 'BPM 200+', cFast],
    ['stamina', '千物量', cStam],
  ]]);
  const rail = $('localChartCats');
  rail.innerHTML = '';
  for (const [title, items] of groups) {
    if (title) {
      const h = document.createElement('div');
      h.className = 'rail-h';
      h.textContent = title;
      rail.appendChild(h);
    }
    for (const it of items) {
      if (!it) continue;
      const [key, label, n] = it;
      const b = document.createElement('button');
      b.className = 'rail-item' + (localLens === key ? ' on' : '');
      b.setAttribute('aria-pressed', String(localLens === key));
      b.innerHTML = `<span>${esc(label)}</span><em>${n}</em>`;
      b.onclick = () => { localLens = key; localLimit = 120; renderLibrary(); };
      rail.appendChild(b);
    }
  }

  const { list: matched, rawQ } = getFilteredSongs(all);
  lastMatchedSongs = matched;
  matchedIdSet = new Set(matched.map(s => s.musicId));
  kickGalaxyAnim();

  const box = $('chartlist');
  box.innerHTML = '';
  if (!matched.length) {
    if (rawQ) {
      box.innerHTML = `
        <div class="miss-box">
          <div class="miss-title">本地没有「${esc(rawQ)}」</div>
          <div class="muted">可以去 MajdataNet 搜一下，或者直接把压缩包拖进窗口</div>
          <div class="btn-row">
            <button id="btnSearchMissOnline" class="ngo-btn primary">在线搜「${esc(rawQ)}」→</button>
            <button id="btnMissImport" class="ngo-btn">导入压缩包…</button>
          </div>
        </div>`;
      $('btnSearchMissOnline').onclick = () => { $('onlineQuery').value = rawQ; showChartSub('online'); loadOnlineCharts(0); };
      $('btnMissImport').onclick = () => api.pick('update');
    } else {
      box.innerHTML = '<div class="empty-box">这里还没有歌</div>';
    }
    return;
  }

  const slice = matched.slice(0, localLimit);
  const frag = document.createDocumentFragment();
  for (const s of slice) {
    const row = document.createElement('div');
    row.className = 'song-row' + (s.musicId === selectedSongId ? ' sel' : '');
    row.dataset.mid = String(s.musicId);
    const mc = s.maxConst || 0;
    const sc = scoreMap.get(s.musicId);
    const rk = sc ? rankInfo(sc.bestAch) : null;
    const b50 = b50Map.get(s.musicId);
    const meta = [s.artist || '未知曲师', s.bpm ? s.bpm + ' BPM' : '', s.base ? '' : (s.packLabel || '自制')].filter(Boolean).join(' · ');
    row.innerHTML = `
      <span class="lv-plate ${constTier(mc)}">${mc ? mc.toFixed(1) : '—'}</span>
      <div class="row-info">
        <div class="row-title">${esc(s.title || ('#' + s.musicId))}</div>
        <div class="row-meta">${esc(meta)}</div>
      </div>
      <div class="row-score">
        ${b50 ? '<span class="b50-tag" title="' + esc(b50.slot) + '">★</span>' : ''}
        ${rk ? `<span class="row-ach">${sc.bestAch.toFixed(2)}%</span><span class="rank-tag ${rk.cls}">${rk.label}</span>` : ''}
      </div>`;
    row.onclick = () => selectSong(s);
    frag.appendChild(row);
  }
  box.appendChild(frag);

  if (matched.length > slice.length) {
    const more = document.createElement('button');
    more.className = 'ngo-btn more-btn';
    more.textContent = `再显示 ${Math.min(150, matched.length - slice.length)} 首（${slice.length} / ${matched.length}）`;
    more.onclick = () => { localLimit += 150; renderLibrary(); };
    box.appendChild(more);
  }
}

$('btnFatePick').onclick = () => {
  const { list } = getFilteredSongs((S && S.charts) || []);
  if (!list.length) { showToast('当前筛选范围内没有可抽取的歌'); return; }
  let ticks = 0;
  const iv = setInterval(() => {
    const pick = list[Math.floor(Math.random() * list.length)];
    selectSong(pick, { scroll: ticks >= 6 });
    if (++ticks >= 7) {
      clearInterval(iv);
      const sc = scoreMap.get(pick.musicId);
      const rk = sc ? rankInfo(sc.bestAch) : null;
      showToast(`🎲 ${pick.title}（${pick.maxConst ? pick.maxConst.toFixed(1) : '—'} · ${pick.bpm || '?'} BPM${rk ? ' · ' + rk.label : ''}）`);
    }
  }, 55);
};

$('localChartSearch').oninput = () => { localLimit = 120; renderLibrary(); };

// Keyboard shortcuts on the song cabinet
window.addEventListener('keydown', e => {
  if (activeTab !== 'charts' || chartSub !== 'library') return;
  const inInput = document.activeElement && (document.activeElement.tagName === 'INPUT' || document.activeElement.tagName === 'TEXTAREA');
  if (e.key === '/' && !inInput) {
    e.preventDefault();
    $('localChartSearch').focus();
    $('localChartSearch').select();
    return;
  }
  if (e.key === 'Escape') {
    if (!$('importMenu').hidden) { closeImportMenu(); return; }
    if (!$('packwin').hidden) { $('packwin').hidden = true; return; }
    if ($('localChartSearch').value) { $('localChartSearch').value = ''; localLimit = 120; renderLibrary(); }
    else stopMetronome();
    if (inInput) document.activeElement.blur();
    return;
  }
  if (inInput || !$('packwin').hidden) return;
  if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
    if (!lastMatchedSongs.length) return;
    e.preventDefault();
    const curIdx = lastMatchedSongs.findIndex(x => x.musicId === selectedSongId);
    const nextIdx = e.key === 'ArrowDown'
      ? Math.min(lastMatchedSongs.length - 1, curIdx + 1)
      : Math.max(0, curIdx <= 0 ? 0 : curIdx - 1);
    selectSong(lastMatchedSongs[nextIdx], { scroll: true });
  } else if (e.key === ' ') {
    const cur = ((S && S.charts) || []).find(x => x.musicId === selectedSongId);
    if (cur) { e.preventDefault(); toggleMetronome(cur.bpm || 120, cur.musicId); renderInspector(cur); }
  } else if (e.key === 'r' || e.key === 'R') {
    e.preventDefault();
    $('btnFatePick').click();
  }
});

function renderPacks() {
  const packs = ((S && S.packs) || []).filter(p => !p.base);
  const box = $('packlist');
  if (!packs.length) { box.innerHTML = '<div class="empty-box">还没有额外曲包——把压缩包拖进窗口就能装</div>'; return; }
  box.innerHTML = '';
  for (const p of packs) {
    const row = document.createElement('div');
    row.className = 'list-row pack' + (p.enabled ? '' : ' off');
    const samples = (p.sampleSongs || []).length ? ' · ' + p.sampleSongs.slice(0, 3).join('、') : '';
    const locked = !!p.ours;
    row.innerHTML = `
      <span class="ngo-tag">${esc(p.name)}</span>
      <div class="row-info">
        <div class="row-title">${esc(p.label || p.name)}</div>
        <div class="row-meta">${p.songs || 0} 首歌${esc(samples)}</div>
      </div>
      ${locked ? '<span class="ngo-tag ok">系统</span>' : `<input type="checkbox" class="ngo-switch" ${p.enabled ? 'checked' : ''}>`}
      ${locked ? '' : '<button class="ngo-btn danger">删</button>'}`;
    if (!locked) {
      row.querySelector('input').onchange = e => api.packToggle(p.name, e.target.checked);
      row.querySelector('button').onclick = () =>
        confirmBox(`删除整个曲包「${p.label || p.name}」（共 ${p.songs || 0} 首歌）？`, () => api.packDelete(p.name));
    }
    box.appendChild(row);
  }
}

let onlineReqSeq = 0;

async function loadOnlineCharts(page = 0) {
  const seq = ++onlineReqSeq;
  onlineLoading = true;
  const targetPage = Math.max(0, page);
  onlinePage = targetPage;
  const query = $('onlineQuery').value.trim();
  const sort = onlineSort;
  const url = onlineApiUrl;
  $('onlineStatus').textContent = '搜索中…';
  $('onlineList').innerHTML = '<div class="empty-box">正在连接谱库…</div>';
  try {
    const res = await api.chartOnlineList({
      url,
      query,
      sort,
      page: targetPage,
    });
    // Latest-wins: ignore stale responses from superseded searches without dropping newer user input!
    if (seq !== onlineReqSeq) return;
    if (!res || !res.ok) {
      $('onlineList').innerHTML = `<div class="empty-box">加载失败：${esc((res && res.error) || '网络异常')}</div>`;
      $('onlineStatus').textContent = '加载失败';
      return;
    }
    onlineItems = res.items || [];
    $('onlinePageTag').textContent = String(targetPage + 1);
    $('btnOnlinePrev').disabled = targetPage <= 0;
    $('btnOnlineNext').disabled = onlineItems.length < 20;
    $('onlineStatus').textContent = `第 ${targetPage + 1} 页 · ${onlineItems.length} 首`;
    renderOnlineList();
  } finally {
    if (seq === onlineReqSeq) onlineLoading = false;
  }
}

function renderOnlineList() {
  const box = $('onlineList');
  if (!onlineItems.length) { box.innerHTML = '<div class="empty-box">没有找到匹配的谱面</div>'; return; }
  const owned = ownedTitleSet();
  box.innerHTML = '';
  for (const item of onlineItems) {
    const row = document.createElement('div');
    row.className = 'list-row';
    const levels = (item.levels || []).filter(Boolean).join(' / ');
    const hasIt = owned.has((item.title || '').trim().toLowerCase());
    row.innerHTML = `
      <div class="thumb">♪</div>
      <div class="row-info">
        <div class="row-title">${esc(item.title || 'Untitled')}</div>
        <div class="row-meta">${esc(item.artist || '')}${item.designer ? ' · ' + esc(item.designer) : ''}${levels ? ' · ' + esc(levels) : ''}</div>
      </div>
      ${hasIt ? '<span class="ngo-tag ok">✓ 已有</span>' : `<span class="ngo-tag">${esc((item.levels || []).filter(Boolean).slice(-1)[0] || '—')}</span>`}
      <button class="ngo-btn primary">${hasIt ? '再导一份' : '导入'}</button>`;
    const btn = row.querySelector('button');
    btn.onclick = async () => {
      btn.disabled = true; btn.textContent = '导入中…';
      try {
        const r = await api.chartOnlineImport({
          url: onlineApiUrl, id: item.id, title: item.title,
          artist: item.artist, designer: item.designer, imageUrl: item.imageUrl
        });
        btn.textContent = r && r.ok ? '已入库' : '重试';
        if (!(r && r.ok)) { btn.disabled = false; showToast((r && r.error) || '导入失败'); }
        else showToast(`已入库：${item.title}`);
      } catch (e) { btn.disabled = false; btn.textContent = '导入'; }
    };
    box.appendChild(row);
    if (item.imageUrl) {
      const holder = row.querySelector('.thumb');
      api.chartOnlineThumb(item.imageUrl).then(uri => {
        if (uri && holder.isConnected) holder.innerHTML = `<img src="${uri}" alt="">`;
      }).catch(() => {});
    }
  }
}

$('btnOnlineSearch').onclick = () => loadOnlineCharts(0);
$('onlineQuery').onkeydown = e => { if (e.key === 'Enter') loadOnlineCharts(0); };
$('btnOnlinePrev').onclick = () => loadOnlineCharts(onlinePage - 1);
$('btnOnlineNext').onclick = () => loadOnlineCharts(onlinePage + 1);
$('btnOnlineApiApply').onclick = () => {
  const v = $('onlineApiUrl').value.trim();
  if (v) { onlineApiUrl = v; loadOnlineCharts(0); }
};
document.querySelectorAll('.sortbtn').forEach(b => {
  b.onclick = () => {
    onlineSort = +b.dataset.sort;
    document.querySelectorAll('.sortbtn').forEach(x => x.setAttribute('aria-checked', String(x === b)));
    loadOnlineCharts(0);
  };
});

// ---------------------------------------------------------------- Surface 3: Controller
const ZONE_NAMES = [...[1, 2, 3, 4, 5, 6, 7, 8].map(i => 'A' + i), ...[1, 2, 3, 4, 5, 6, 7, 8].map(i => 'B' + i), 'C1', 'C2',
  ...[1, 2, 3, 4, 5, 6, 7, 8].map(i => 'D' + i), ...[1, 2, 3, 4, 5, 6, 7, 8].map(i => 'E' + i)];
const P = (r, deg) => [r * Math.sin(deg * Math.PI / 180), -r * Math.cos(deg * Math.PI / 180)];
const arc = (r, d0, d1) => { const o = [], n = Math.max(2, Math.ceil(Math.abs(d1 - d0) / 3)); for (let i = 0; i <= n; i++) o.push(P(r, d0 + (d1 - d0) * i / n)); return o; };
function zoneShape(name) {
  const k = +name.slice(1) - 1, th = 22.5 + 45 * k, ph = 45 * k;
  switch (name[0]) {
    case 'A': return [...arc(0.985, ph + 7.6, ph + 37.4), P(0.79, ph + 36), P(0.64, ph + 31), ...arc(0.62, ph + 29, ph + 16), P(0.64, ph + 14), P(0.79, ph + 9)];
    case 'D': return [...arc(0.985, ph - 6.7, ph + 6.7), P(0.79, ph + 7.3), P(0.76, ph), P(0.79, ph - 7.3)];
    case 'E': return [P(0.46, ph), P(0.595, ph + 12), P(0.73, ph), P(0.595, ph - 12)];
    case 'B': return [...arc(0.60, th - 12, th + 12), P(0.445, th + 13), ...arc(0.29, th + 18, th - 18), P(0.445, th - 13)];
    case 'C': return name === 'C1' ? [...arc(0.265, 2, 178), P(0.012, 90)] : [...arc(0.265, 182, 358), P(0.012, 270)];
  }
}
const pts = list => list.map(([x, y]) => x.toFixed(3) + ',' + y.toFixed(3)).join(' ');
const center = list => { const s = list.reduce((a, b) => [a[0] + b[0], a[1] + b[1]], [0, 0]); return [s[0] / list.length, s[1] / list.length]; };

(function buildDisc() {
  const ns = 'http://www.w3.org/2000/svg', svg = $('disc');
  const el = (t, a) => { const n = document.createElementNS(ns, t); for (const [k, v] of Object.entries(a)) n.setAttribute(k, v); return n; };
  svg.appendChild(el('circle', { class: 'rim', cx: 0, cy: 0, r: 1.02 }));
  for (const name of ZONE_NAMES) {
    const poly = zoneShape(name), [cx, cy] = center(poly);
    const g = el('g', { class: 'zone', 'data-z': name });
    g.appendChild(el('polygon', { points: pts(poly) }));
    const tx = el('text', { x: cx.toFixed(3), y: (cy + 0.022).toFixed(3) }); tx.textContent = name;
    g.appendChild(tx); svg.appendChild(g);
  }
  for (let i = 1; i <= 8; i++) {
    const th = 22.5 + 45 * (i - 1), poly = [...arc(1.20, th - 14, th + 14), ...arc(1.045, th + 14, th - 14)];
    const [cx, cy] = P(1.123, th);
    const g = el('g', { class: 'btn', 'data-b': i });
    g.appendChild(el('polygon', { points: pts(poly) }));
    const tx = el('text', { x: cx.toFixed(3), y: (cy + 0.025).toFixed(3) }); tx.textContent = String(i);
    g.appendChild(tx); svg.appendChild(g);
  }
})();

let liveZones = new Set(), liveBtns = new Set(), liveSys = new Set(), testRunning = false;
function paintTest() {
  document.querySelectorAll('#disc .zone').forEach(g => g.classList.toggle('on', liveZones.has(g.dataset.z)));
  document.querySelectorAll('#disc .btn').forEach(g => g.classList.toggle('on', liveBtns.has(+g.dataset.b)));
  document.querySelectorAll('.fk').forEach(s => s.classList.toggle('on', liveSys.has(s.dataset.k)));
  const active = [...liveBtns].map(b => 'B' + b).concat([...liveZones], [...liveSys]);
  if (active.length) $('ringMid').textContent = active.join('  ');
}
api.on('touch-serial', ev => {
  if (!ev) return;
  if (ev.ev === 'touch') {
    const next = new Set((ev.z || '').split(',').filter(Boolean).map(i => ZONE_NAMES[+i]).filter(Boolean));
    for (const z of next) if (!liveZones.has(z)) playCtlFeedback('zone', z);
    liveZones = next;
    paintTest();
  }
});
api.on('hid', ev => {
  if (!ev) return;
  if (ev.ev === 'state') {
    const nextB = new Set(ev.buttons || []);
    const nextZ = new Set((ev.zones || []).map(i => ZONE_NAMES[i]).filter(Boolean));
    for (const b of nextB) if (!liveBtns.has(b)) playCtlFeedback('btn', b);
    for (const z of nextZ) if (!liveZones.has(z)) playCtlFeedback('zone', z);
    liveBtns = nextB;
    liveZones = nextZ;
    liveSys = new Set(ev.sys || []);
    paintTest();
  }
});

function startTest() {
  if (testRunning) return;
  testRunning = true;
  api.hidStart().catch(() => {});
  api.touchSerialStart('AUTO').catch(() => {});
}
function stopTest() {
  if (!testRunning) return;
  testRunning = false;
  api.hidStop().catch(() => {});
  api.touchSerialStop().catch(() => {});
}
$('btnClearTest').onclick = () => { liveZones.clear(); liveBtns.clear(); liveSys.clear(); paintTest(); $('ringMid').textContent = '轻触屏幕或按下按键开始测试'; };
$('btnTestSound').onclick = () => {
  ctlSoundOn = !ctlSoundOn;
  $('btnTestSound').setAttribute('aria-pressed', String(ctlSoundOn));
  $('btnTestSound').classList.toggle('primary', ctlSoundOn);
  $('btnTestSound').textContent = ctlSoundOn ? '🔊 反馈音' : '🔇 已静音';
  if (ctlSoundOn) playCtlFeedback('btn', 1);
};

function showCtlTab(which) {
  ctlSub = which;
  $('tabTest').setAttribute('aria-checked', String(which === 'test'));
  $('tabCalib').setAttribute('aria-checked', String(which === 'calib'));
  $('ctlTest').hidden = which !== 'test';
  $('ctlCalib').hidden = which !== 'calib';
  if (which === 'test') startTest(); else stopTest();
}
$('tabTest').onclick = () => showCtlTab('test');
$('tabCalib').onclick = () => showCtlTab('calib');

async function loadControllerTab() {
  const info = await api.controllerGet();
  if (info) fillController(info);
  showCtlTab(ctlSub);
}

function fillController(info) {
  const locked = !!(S && S.running);
  $('cKind').value = info.kind || 'keep';
  $('cKind').disabled = locked;
  $('cNote').textContent = locked ? '游戏运行中，部分硬件项锁定' : '';

  // Global sensitivity
  const sensOpts = '<option value="">默认</option>' + Array.from({ length: 11 }, (_, i) => i - 5)
    .map(n => `<option value="${n}">${n > 0 ? '+' + n : n}</option>`).join('');
  $('cSens').innerHTML = sensOpts + (info.sensitivity === 'custom' ? '<option value="custom">分区自定义</option>' : '');
  $('cSens').value = info.sensitivity == null ? '' : String(info.sensitivity);
  $('cSens').disabled = locked;

  // Zone sensitivity A-E
  const zBox = $('aZones');
  zBox.innerHTML = '';
  for (const z of ['A', 'B', 'C', 'D', 'E']) {
    const lbl = document.createElement('label');
    lbl.innerHTML = `<span>${z}</span><select class="ngo-select">${Array.from({ length: 11 }, (_, i) => i - 5).map(n => `<option value="${n}">${n > 0 ? '+' + n : n}</option>`).join('')}</select>`;
    const s = lbl.querySelector('select');
    const v = info.sensZones && info.sensZones[z];
    s.value = v == null ? '0' : String(v);
    s.disabled = locked;
    s.onchange = () => api.controllerSet('sensZone', { zone: z, level: +s.value });
    zBox.appendChild(lbl);
  }

  $('aJudgeA').value = String(info.judgeA ?? 0);
  $('aJudgeB').value = String(info.judgeB ?? 0);
  $('aLedOn').checked = !!info.ledOn;
  $('aLedOn').disabled = locked;

  // FN1-FN3
  const fnBox = $('aFn');
  fnBox.innerHTML = '';
  const actions = info.fnActions || [];
  const keys = info.fnKeys || ['system.select', 'sinmod.overlay.menu', 'none', 'none'];
  [['Select', 1, true], ['FN1', 2, false], ['FN2', 3, false], ['FN3', 4, false]].forEach(([label, idx, fixed]) => {
    const l = document.createElement('label');
    if (fixed) {
      l.innerHTML = `<span>${label}</span><input class="ngo-input" value="原生 Select" disabled>`;
    } else {
      const cur = keys[idx - 1] || 'none';
      l.innerHTML = `<span>${label}</span><select class="ngo-select">${actions.map(a => `<option value="${esc(a.id)}">${esc(a.label)}</option>`).join('')}</select>`;
      const sel = l.querySelector('select');
      sel.value = cur;
      sel.disabled = locked;
      sel.onchange = () => api.controllerSet('fnKey', { i: idx, v: sel.value });
    }
    fnBox.appendChild(l);
  });

  // Sources pill
  const srcs = $('srcs');
  const ch = (S && S.checks) || {};
  srcs.innerHTML = `
    <span class="ngo-tag src ${ch.controller || ''}">${esc(ch.controllerName || '无手台')}</span>
    <span class="ngo-tag src ${ch.touch || ''}">${ch.touch === 'ok' ? '触屏正常' : '触屏待机'}</span>`;

  // Audio & USB
  $('aAudioDev').textContent = ch.audioName ? `${ch.audioName}${ch.audioSampleRate ? ' · ' + ch.audioSampleRate + 'Hz' : ''}` : '默认音频设备';
  const exo = S && S.exoskeleton;
  $('aExoAudioText').textContent = exo && exo.enabled
    ? (exo.audioMode === 'off' ? '蓝牙设备：已改用共享音频，避免爆音' : `独占音频已开启 · ${exo.audioBufferMs || 4}ms 缓冲`)
    : '内核已关闭，使用游戏原生音频';

  api.usbSuspend().then(u => {
    if (!u) { $('aUsb').textContent = 'USB 省电状态未知'; $('aUsbFix').hidden = true; return; }
    const bad = u.ac !== 0 || u.dc !== 0;
    $('aUsb').textContent = bad ? 'USB 选择性暂停已开启（可能断触）' : 'USB 省电已关闭（安全）';
    $('aUsbFix').hidden = !bad;
  }).catch(() => {});

  refreshVendorTool(info.kind || 'keep');
}

async function refreshVendorTool(kind) {
  const row = $('cToolRow');
  const drop = $('cDriverDrop');
  if (kind !== 'maimoller' && kind !== 'adx') { row.hidden = true; drop.hidden = true; return; }
  row.hidden = false; drop.hidden = false;
  const t = await api.vendorTool(kind);
  $('cTool').textContent = t && t.path ? '打开驱动' : '选择驱动';
  $('cTool').onclick = () => t && t.path ? api.vendorToolOpen(kind) : api.vendorToolPick(kind);
  $('cToolBadge').hidden = !(t && t.version);
  if (t && t.version) $('cToolBadge').textContent = t.version;
  $('cToolRunBadge').hidden = !(t && t.running);
  $('cToolClose').hidden = !(t && t.running);
  $('cToolClose').onclick = async () => { await api.vendorToolClose(kind); refreshVendorTool(kind); };
  $('cToolDir').hidden = !(t && t.path);
  $('cToolDir').onclick = () => api.vendorToolFolder(kind);
  $('cToolPick').onclick = async () => { await api.vendorToolPick(kind); refreshVendorTool(kind); };
}

$('cKind').onchange = async () => { await api.controllerSet('kind', $('cKind').value); refreshVendorTool($('cKind').value); };
$('cSens').onchange = () => api.controllerSet('sensitivity', $('cSens').value === '' ? null : +$('cSens').value);
$('aJudgeA').onchange = () => api.controllerSet('judgeA', +$('aJudgeA').value || 0);
$('aJudgeB').onchange = () => api.controllerSet('judgeB', +$('aJudgeB').value || 0);
$('aLedOn').onchange = () => api.controllerSet('ledOn', $('aLedOn').checked);
$('aUsbFix').onclick = async () => {
  const r = await api.usbSuspendDisable();
  showToast(r && r.ok ? '已关闭 USB 省电' : '需要管理员权限或在电源选项中手动关闭');
  loadControllerTab();
};
$('aUsbBtn').onclick = () => api.openPowerOptions();
$('aSoundBtn').onclick = () => api.openSoundSettings();
$('cDriverDrop').onclick = () => api.vendorToolUpdate($('cKind').value);
$('cDriverDrop').ondragenter = e => { e.preventDefault(); e.stopPropagation(); $('cDriverDrop').classList.add('hot'); };
$('cDriverDrop').ondragover = e => { e.preventDefault(); e.stopPropagation(); };
$('cDriverDrop').ondragleave = () => $('cDriverDrop').classList.remove('hot');
$('cDriverDrop').ondrop = e => {
  e.preventDefault(); e.stopPropagation();
  $('cDriverDrop').classList.remove('hot');
  if (e.dataTransfer && e.dataTransfer.files && e.dataTransfer.files.length)
    api.drop(e.dataTransfer.files, 'vendor-tool:' + $('cKind').value);
};

// ---------------------------------------------------------------- Surface 4: Settings
async function loadSettingsTab() {
  if (S) renderSettingsState(S);
  const [cfg, acc, ctrl] = await Promise.all([api.sinmodConfigGet(), api.accountGet(), api.controllerGet()]);
  if (cfg && cfg.available) { smCfg = cfg; fillPureSettings(cfg); }
  if (ctrl) $('sSingle').checked = !!ctrl.singlePlayer;
  if (acc) fillAccount(acc);
}

function fillAccount(acc) {
  $('sServerIn').value = acc.server || '';
  $('sKey').value = acc.keychipValid ? acc.keychip : '';
  $('sCard').value = acc.cardValid ? acc.card : '';
  $('sServer').textContent = acc.server && /^(127\.0\.0\.1|localhost)(:\d+)?$/i.test(acc.server) ? '当前为本机地址' : '';
}

let lastMonSig = '';
function renderSettingsState(st) {
  const mon = $('sMon');
  const displays = st.displays || [];
  const monSig = displays.map(d => `${d.n}|${d.w}|${d.h}|${d.hz}|${d.primary}`).join(';');
  if (monSig !== lastMonSig || !mon.options.length) {
    lastMonSig = monSig;
    mon.innerHTML = '<option value="auto">自动（竖屏优先，其次副屏）</option>' + displays.map(d =>
      `<option value="${d.n}">屏幕 ${d.n} · ${d.w}×${d.h}${d.hz ? ' ' + d.hz + 'Hz' : ''}${d.primary ? ' · 主屏' : ''}</option>`).join('');
  }
  if (document.activeElement !== mon) mon.value = (st.settings && st.settings.monitor) || 'auto';
  if (document.activeElement !== $('sWin')) $('sWin').value = (st.settings && st.settings.window) || 'fill';
  $('sBoost').checked = !!(st.settings && st.settings.boost);

  const exoOn = !(st.settings && st.settings.exoskeleton === false);
  const exo = st.exoskeleton;
  $('sExo').checked = exoOn;
  $('sExoNote').textContent = !exoOn ? '已关闭，使用游戏原生画面与音频'
    : exo && exo.audioMode === 'off' ? '低延迟画面 · 蓝牙音频走共享模式'
    : `低延迟画面 + ${(exo && exo.audioBufferMs) || 4}ms 独占音频`;

  const box = $('pluginlist');
  box.innerHTML = '';
  const plugins = st.plugins || [];
  if (!plugins.length) box.innerHTML = '<div class="muted">还没有安装插件</div>';
  for (const p of plugins) {
    const row = document.createElement('label');
    row.className = 'compact-row' + (p.enabled ? '' : ' off');
    const restart = p.canToggle === false;
    const locked = restart && !!st.running;
    const note = restart ? (locked ? ' · 退出游戏后可更改' : ' · 下次启动游戏生效') : '';
    row.innerHTML = `<div class="grow"><div class="cr-title">${esc(p.name || p.id)}</div><small>${esc(p.version || '')}${note}</small></div>
      <input type="checkbox" class="ngo-switch" ${p.enabled ? 'checked' : ''} ${locked ? 'disabled title="退出游戏后可更改"' : ''}>`;
    const cb = row.querySelector('input');
    cb.onchange = async () => {
      const desired = cb.checked;
      cb.disabled = true;
      try {
        const r = await api.pluginToggle(p.id, desired);
        if (!r || !r.ok) cb.checked = !!p.enabled;
        else { cb.checked = desired; p.enabled = desired; row.classList.toggle('off', !desired); }
        showToast(r?.message || '插件状态未保存');
      } catch (e) {
        cb.checked = !!p.enabled;
        showToast(e.message || '插件状态未保存');
      } finally { cb.disabled = locked; }
    };
    box.appendChild(row);
  }
}

function fillPureSettings(cfg) {
  $('smUnlockAll').checked = !!cfg.unlockAll;
  $('smInifTicket').checked = !!cfg.inifTicket;
  $('smInfFreedom').checked = !!cfg.infiniteFreedom;
  $('smScoreSave').checked = !!cfg.scoreAutoSave;
  $('smSyncPortal').checked = !!cfg.syncPortal;
  $('smShowDecimal').checked = !!cfg.showDecimal;
  $('smTimingDisplay').checked = !!cfg.timingDisplay;
  $('smCenterReticle').checked = !!cfg.centerReticle;
  $('smStatusHudStart').checked = !!cfg.statusHudStart;
  $('smDisableMask').checked = !!cfg.disableMask;
  $('smTouchOffsetMs').value = String(cfg.touchOffsetMs ?? 0);
  renderWallet(cfg);
}

function renderWallet(cfg) {
  const list = $('aimeWalletList');
  const cards = (cfg && cfg.aimeCards) || [];
  const cur = (cfg && cfg.currentCard) || '';
  list.innerHTML = '';
  if (!cards.length) { list.innerHTML = '<div class="muted">还没有卡，下面加一张</div>'; return; }
  for (const c of cards) {
    const isCur = c.code === cur;
    const row = document.createElement('div');
    row.className = 'wallet-row' + (isCur ? ' cur' : '');
    row.innerHTML = `<div class="wallet-info"><b>${esc(c.name)}</b><span class="wallet-code">${esc(c.code.replace(/(\d{4})(?=\d)/g, '$1 '))}</span></div>
      <button class="ngo-btn">${isCur ? '使用中' : '切换'}</button>
      <button class="ngo-btn danger" title="删除这张卡">删</button>`;
    const [useBtn, delBtn] = row.querySelectorAll('button');
    useBtn.disabled = isCur;
    useBtn.onclick = () => applyWallet({ currentCard: c.code });
    delBtn.onclick = () => confirmBox(`删除卡片「${c.name}」？`, () => applyWallet({ aimeCards: cards.filter(x => x.code !== c.code) }));
    list.appendChild(row);
  }
}

// Wallet and main-card share one source of truth on the host: refresh both after any change.
async function applyWallet(patch) {
  const r = await api.sinmodConfigSet(patch);
  if (r && r.config) { smCfg = r.config; renderWallet(smCfg); }
  const acc = await api.accountGet();
  if (acc) fillAccount(acc);
  return r;
}

async function patchSinMod(patch) {
  try {
    const r = await api.sinmodConfigSet(patch);
    if (!r?.ok || !r.config) throw new Error('设置未保存');
    smCfg = r.config;
    if (S?.running) showToast('设置已保存，下次启动游戏生效');
  } catch (e) { showToast(e.message || '设置未保存'); }
  if (smCfg) fillPureSettings(smCfg);
}

$('sMon').onchange = () => api.settingsSet({ monitor: $('sMon').value });
$('sFlashMon').onclick = () => api.flashDisplay($('sMon').value);
$('sWin').onchange = () => api.settingsSet({ window: $('sWin').value });
$('sResetDisp').onclick = () => api.resetDisplay();
$('sSingle').onchange = () => api.controllerSet('singlePlayer', $('sSingle').checked);
$('sBoost').onchange = () => api.settingsSet({ boost: $('sBoost').checked });
$('sExo').onchange = () => api.settingsSet({ exoskeleton: $('sExo').checked });

$('smUnlockAll').onchange = () => {
  const on = $('smUnlockAll').checked;
  patchSinMod({ unlockAll: on, unlockCollection: on, unlockPartner: on, unlockChara: on, utageUnlock: on, taskSongSkip: on, rivalNoLimit: on });
};
$('smInifTicket').onchange = () => patchSinMod({ inifTicket: $('smInifTicket').checked });
$('smScoreSave').onchange = () => patchSinMod({ scoreAutoSave: $('smScoreSave').checked });
$('smSyncPortal').onchange = () => patchSinMod({ syncPortal: $('smSyncPortal').checked });
$('smInfFreedom').onchange = () => patchSinMod({ infiniteFreedom: $('smInfFreedom').checked });
$('smShowDecimal').onchange = () => {
  const on = $('smShowDecimal').checked;
  patchSinMod({ showDecimal: on });
};
$('smTimingDisplay').onchange = () => patchSinMod({ timingDisplay: $('smTimingDisplay').checked });
$('smCenterReticle').onchange = () => patchSinMod({ centerReticle: $('smCenterReticle').checked });
$('smStatusHudStart').onchange = () => patchSinMod({ statusHudStart: $('smStatusHudStart').checked });
$('smDisableMask').onchange = () => patchSinMod({ disableMask: $('smDisableMask').checked });
$('smTouchOffsetMs').onchange = () => patchSinMod({ touchOffsetMs: +$('smTouchOffsetMs').value || 0 });

$('sRand').onclick = async () => { $('sCard').value = await api.randomCard(); };
$('sSaveAcc').onclick = async () => {
  const r = await api.accountSet({ server: $('sServerIn').value.trim(), keychip: $('sKey').value.trim(), card: $('sCard').value.trim() });
  if (!(r && r.ok)) { showToast(r && r.why === 'keychip' ? 'Keychip 格式不对' : '卡号需要 20 位数字'); return; }
  showToast('账号已保存');
  loadSettingsTab();
};
$('pAdd').onclick = async () => {
  const name = $('pName').value.trim(), server = $('pServer').value.trim();
  if (!name) { showToast('先给渠道起个名字'); $('pName').focus(); return; }
  let r;
  try { r = await api.profileSave({ id: 'ch-' + Date.now().toString(36), name, server }); }
  catch (e) { showToast(e.message || '添加渠道失败'); return; }
  if (!r?.ok) { showToast(r?.error || '添加渠道失败'); return; }
  if (r && r.ok) { $('pName').value = ''; $('pServer').value = ''; showToast(`已添加并切换到渠道：${name}`); loadSettingsTab(); }
};
$('btnAimeRand').onclick = async () => { $('aimeNewCode').value = await api.randomCard(); };
$('btnAimeAdd').onclick = async () => {
  const name = $('aimeNewName').value.trim(), code = $('aimeNewCode').value.trim();
  if (!name || !/^\d{20}$/.test(code)) { showToast('需要卡名和 20 位数字卡号'); return; }
  // One name -> one card: the host remembers the active card by name, so duplicates would be ambiguous.
  const cards = [...((smCfg && smCfg.aimeCards) || []).filter(x => x.code !== code && x.name !== name), { name, code }];
  const r = await applyWallet({ aimeCards: cards, currentCard: code });
  if (r && r.config) { $('aimeNewName').value = ''; $('aimeNewCode').value = ''; }
};
$('btnAddMod').onclick = () => api.modAdd();
$('btnCopyPluginSdk').onclick = async () => {
  const res = await api.pluginSdkProtocol();
  if (res && res.ok && res.text && navigator.clipboard) {
    await navigator.clipboard.writeText(res.text);
    showToast('已复制插件协议');
  }
};
$('btnQuickDiag').onclick = async () => {
  $('btnQuickDiag').disabled = true;
  showToast('体检中…');
  try { await api.expertDiagnose(); } finally { $('btnQuickDiag').disabled = false; }
};

// ---------------------------------------------------------------- Top Bar, About & MCP Modals
document.querySelectorAll('[data-win]').forEach(b => { b.onclick = () => api.win(b.dataset.win); });
document.querySelectorAll('[data-act="folder"]').forEach(b => { b.onclick = () => api.openFolder(); });
document.querySelectorAll('[data-act="report"]').forEach(b => { b.onclick = () => api.report(); });
document.querySelectorAll('[data-act="logs"]').forEach(b => { b.onclick = () => api.openLogs(); });
document.querySelectorAll('[data-sm="switch"]').forEach(b => { b.onclick = () => api.pick('dir'); });
document.querySelectorAll('[data-sm="update"]').forEach(b => { b.onclick = () => api.pick('update'); });

function openAbout() {
  const exo = S && S.exoskeleton;
  const rows = [
    ['版本', 'AmeLauncher ' + ((S && S.version) || 'P8')],
    ['内核', exo && exo.enabled ? `AME-ZERO ${exo.version || 'P8'}${exo.sha256 ? ' · ' + exo.sha256 : ''}` : '已关闭'],
    ['显示', exo && exo.summary ? exo.summary : '—'],
    ['目录', S && S.game ? S.game.root : '—'],
    ['MCP', S && S.mcp && S.mcp.running ? S.mcp.url : '未开启'],
  ];
  $('aboutList').innerHTML = rows.map(([k, v]) => `<dt>${esc(k)}</dt><dd>${esc(v)}</dd>`).join('');
  $('aboutwin').hidden = false;
}
document.querySelectorAll('[data-act="about"]').forEach(b => { b.onclick = openAbout; });
$('aboutClose').onclick = () => { $('aboutwin').hidden = true; };

let latestMcpSnippet = '';
$('btnOpenAgent').onclick = async () => {
  const res = await api.mcpAgentsList();
  latestMcpSnippet = (res && res.snippet) || '';
  $('agentMcpUrl').value = (res && res.url) || (S && S.mcp && S.mcp.url) || '未开启';
  const box = $('agentList');
  box.innerHTML = '';
  for (const a of (res && res.agents) || []) {
    const row = document.createElement('div');
    row.className = 'compact-row';
    row.innerHTML = `<div><div>${esc(a.name)}</div><small>${esc(a.path || '')}</small></div>
      <button class="ngo-btn${a.registered ? '' : ' primary'}">${a.registered ? '已接入' : '一键接入'}</button>`;
    row.querySelector('button').onclick = async () => {
      const r = await api.mcpAgentRegister(a.id);
      showToast(r && r.ok ? `已接入 ${a.name}` : ((r && r.error) || '接入失败'));
      $('btnOpenAgent').click();
    };
    box.appendChild(row);
  }
  $('agentwin').hidden = false;
};
$('agentClose').onclick = () => { $('agentwin').hidden = true; };
$('btnCopyMcpJson').onclick = async () => {
  const url = $('agentMcpUrl').value;
  if (url && navigator.clipboard) {
    await navigator.clipboard.writeText(latestMcpSnippet || JSON.stringify({ mcpServers: { amelauncher: { command: url, args: ['--mcp'] } } }, null, 2));
    showToast('已复制 MCP 配置 JSON');
  }
};

// ---------------------------------------------------------------- Global Drag & Drop
let dragDepth = 0;
window.addEventListener('dragenter', e => { e.preventDefault(); dragDepth++; $('dragcover').hidden = false; });
window.addEventListener('dragover', e => e.preventDefault());
window.addEventListener('dragleave', () => { if (--dragDepth <= 0) { dragDepth = 0; $('dragcover').hidden = true; } });
window.addEventListener('drop', e => {
  e.preventDefault(); dragDepth = 0; $('dragcover').hidden = true;
  if (e.dataTransfer && e.dataTransfer.files && e.dataTransfer.files.length) {
    api.drop(e.dataTransfer.files);
  }
});

// ---------------------------------------------------------------- Boot
api.on('state', render);
api.on('checks', c => { if (S) { S.checks = c; renderPlay(S); } });
api.state().then(render);
