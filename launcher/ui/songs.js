// 谱库: the songs as a list and as a star map, the song card, the packs, and MajdataNet.
let chartSub = 'library';
const chartSubs = {
  library: { button: 'tabLibrary', pane: 'libraryPane', tools: 'libTools' },
  scores: { button: 'tabScores', pane: 'scoresPane', tools: 'scoreTools' },
  online: { button: 'tabOnline', pane: 'onlinePane', tools: 'onlineTools' },
};

function showSongs(which = chartSub) {
  chartSub = which;
  for (const name in chartSubs) {
    const { button, pane, tools } = chartSubs[name];
    $(button).setAttribute('aria-checked', String(name === which));
    $(pane).hidden = $(tools).hidden = name !== which;
  }
  closeImportMenu();
  if (which !== 'library') stopMetronome();
  if (which === 'library') { setLibView(libView); renderLibrary(); }
  if (which === 'scores') renderScores();
  if (which === 'online' && !onlineItems.length) loadOnline(0);
}

const libraryShown = () => tab === 'charts' && chartSub === 'library' && !inSetup();

function takeLibrary(library) {
  L = library;
  placeStars();
  refreshScores();   // the book names its songs from the library
  if (!S || inSetup() || tab !== 'charts') return;
  if (chartSub === 'library') renderLibrary(true);
  if (chartSub === 'online') renderOnline();
  if (!$('packwin').hidden) renderPacks();
}

// ---------------------------------------------------------------- scores of the player, by song
let scoreMap = new Map(), best50 = new Map(), best50Old = [], best50New = [];

function takePlayer() {
  scoreMap = new Map(Object.entries((S.player && S.player.scores) || {}).map(([id, score]) => [Number(id), score]));
  best50 = new Map();
  best50Old = [];
  best50New = [];
  for (const entry of (S.player && S.player.b50) || []) {
    const list = entry.isNew ? best50New : best50Old;
    list.push(entry.musicId);
    // A song can be in it with two charts; the better place names it.
    if (!best50.has(entry.musicId)) best50.set(entry.musicId, { ...entry, slot: `${entry.isNew ? 'B15' : 'B35'} #${list.length}` });
  }
  if (libraryShown()) renderLibrary(true);
}

const RANKS = [
  { from: 100.5, label: 'SSS+', cls: 'r-sssp', colour: '#90f4e4', rainbow: true, flare: true },
  { from: 100, label: 'SSS', cls: 'r-sss', colour: '#90f4e4', glow: true },
  { from: 99.5, label: 'SS+', cls: 'r-ss', colour: '#ffe675', glow: true },
  { from: 99, label: 'SS', cls: 'r-ss', colour: '#ffd24c' },
  { from: 98, label: 'S+', cls: 'r-s', colour: '#ffab40' },
  { from: 97, label: 'S', cls: 'r-s', colour: '#ff8c38' },
  { from: 94, label: 'AAA', cls: 'r-a', colour: '#ff6fa8' },
  { from: 90, label: 'AA', cls: 'r-a', colour: '#f278b8' },
  { from: 80, label: 'A', cls: 'r-a', colour: '#d47ac9' },
  { from: 75, label: 'BBB', cls: 'r-b', colour: '#55c5ff' },
  { from: 70, label: 'BB', cls: 'r-low', colour: '#7892d6' },
  { from: 60, label: 'B', cls: 'r-low', colour: '#7892d6' },
  { from: 50, label: 'C', cls: 'r-low', colour: '#7892d6' },
  { from: 0, label: 'D', cls: 'r-low', colour: '#7892d6' },
];
const rankOf = achievement => achievement > 0 ? RANKS.find(r => achievement >= r.from) : null;
const rankTag = rank => `<span class="rank-tag ${rank.cls}">${rank.label}</span>`;

const COMBO = ['', 'FC', 'FC+', 'AP', 'AP+'];
const SYNC = ['', 'FS', 'FS+', 'FDX', 'FDX+', 'SYNC'];
const levelName = (musicId, level) => musicId >= 100000 ? '宴' : ['BAS', 'ADV', 'EXP', 'MAS', 'Re:M'][level];

const titleOf = s => s.title.trim() || '♪ ' + s.musicId;   // one song is called by a blank
const constant = value => value ? value.toFixed(1) : '—';
const constTier = c => c >= 14.6 ? 't-apex' : c >= 14 ? 't-boss' : c >= 13 ? 't-hi' : c >= 12 ? 't-mid' : 't-lo';
const bpmText = s => s.bpm ? s.bpm + ' BPM' : '';

// ---------------------------------------------------------------- filters
const scoreOf = s => scoreMap.get(s.musicId);
const bestOf = s => { const score = scoreOf(s); return score ? score.bestAch : 0; };
const down = value => (a, b) => value(b) - value(a);
const place50 = s => { const e = best50.get(s.musicId); return (e.isNew ? 0 : 1000) + e.ach; };

const LENSES = [
  ['成绩', [
    { key: 'all', label: '全部', test: () => true },
    { key: 'b50', label: '★ B50', test: s => best50.has(s.musicId), order: down(place50) },
    { key: 'played', label: '打过', test: s => !!scoreOf(s), order: down(bestOf) },
    { key: 'almost', label: '差一点 SSS+', test: s => bestOf(s) >= 99 && bestOf(s) < 100.5, order: down(bestOf) },
    { key: 'sssp', label: 'SSS+', test: s => bestOf(s) >= 100.5, order: down(bestOf) },
    { key: 'unplayed', label: '没打过', test: s => !scoreOf(s) },
  ]],
  ['曲库', [
    { key: 'recent', label: '最近导入', test: s => s.owned, order: down(s => s.mtime) },
    { key: 'custom', label: '自制', test: s => s.category === 'custom' },
    { key: 'boss', label: '14.6 以上', test: s => s.maxConst >= 14.6, order: down(s => s.maxConst) },
    { key: 'fast', label: 'BPM 200 以上', test: s => s.bpm >= 200, order: down(s => s.bpm) },
    { key: 'stamina', label: '千物量', test: s => s.maxNotes >= 1000, order: down(s => s.maxNotes) },
  ]],
];
const lensOf = key => LENSES.flatMap(([, lenses]) => lenses).find(l => l.key === key);

const PAGE = 120;
let lens = 'all', shownRows = PAGE;
let libView = localStorage.getItem('ame.libView') === 'stars' ? 'stars' : 'list';
let selectedId = null, matched = [], matchedIds = new Set();
const songById = id => L.charts.find(s => s.musicId === id);

function filterSongs() {
  const words = $('localChartSearch').value.trim().toLowerCase();
  const { test, order } = lensOf(lens);
  const list = L.charts.filter(s => {
    if (!test(s)) return false;
    if (!words) return true;
    const rank = rankOf(bestOf(s));
    return `${s.title} ${s.artist} ${s.levels.map(l => l.designer).join(' ')} ${s.genre} ${s.version} ${s.packLabel} ${constant(s.maxConst)} ${rank ? rank.label : ''}`
      .toLowerCase().includes(words);
  });
  return order ? list.sort(order) : list;
}

function look(key, words = $('localChartSearch').value) {
  lens = key;
  $('localChartSearch').value = words;
  shownRows = PAGE;
  renderLibrary();
}

function showBest50() {
  lens = best50.size ? 'b50' : 'played';
  $('localChartSearch').value = '';
  shownRows = PAGE;
  libView = 'stars';
  chartSub = 'library';
  switchTab('charts');
}

// ---------------------------------------------------------------- the list
function renderLibrary(stay = false) {
  const top = stay ? $('chartlist').scrollTop : 0;
  if (L.ready) {
    if (selectedId != null && !songById(selectedId)) { selectedId = null; stopMetronome(); }
    if (!L.charts.some(lensOf(lens).test)) lens = 'all';
  }
  matched = filterSongs();
  matchedIds = new Set(matched.map(s => s.musicId));
  renderRail();
  renderLegend();
  renderSong(songById(selectedId));
  renderRows();
  $('chartlist').scrollTop = top;
  kickStars();
}

function renderRail() {
  const played = L.charts.filter(scoreOf).length, total = L.charts.length;
  $('localChartSearch').placeholder = L.ready ? `在 ${total} 首里搜歌名、曲师、谱师、定数` : '正在读谱库…';
  const rail = [];
  for (const [title, lenses] of LENSES) {
    const rows = lenses.map(l => [l, L.charts.filter(l.test).length])
      .filter(([l, n]) => l.key === 'all' || n && (l.key !== 'unplayed' || played));
    if (!rows.length) continue;
    if (title !== '成绩' || played) rail.push(`<div class="rail-h">${title}</div>`);
    for (const [l, n] of rows)
      rail.push(`<button class="rail-item${l.key === lens ? ' on' : ''}" data-lens="${l.key}" aria-pressed="${l.key === lens}"><span>${l.label}</span><em>${n}</em></button>`);
  }
  $('localChartCats').innerHTML = L.ready ? rail.join('') : '<div class="ngo-skeleton"></div>'.repeat(4);
  for (const button of $$('[data-lens]')) button.onclick = () => look(button.dataset.lens);

  $('chartsSummary').innerHTML = !L.ready ? '' :
    (played ? `<div class="rail-meter"><i style="width:${(played / total * 100).toFixed(1)}%"></i></div><div>打过 <b>${played}</b> / ${total}</div>` : `<div>共 <b>${total}</b> 首</div>`) +
    (L.issues.length ? `<button class="rail-issues">${L.issues.length} 处读不出来</button>` : '');
  $('chartsSummary').hidden = !L.ready;
  const issues = $('chartsSummary').querySelector('.rail-issues');
  if (issues) issues.onclick = () => showToast(L.issues.slice(0, 12).join('\n') + (L.issues.length > 12 ? `\n还有 ${L.issues.length - 12} 处。` : ''), [], true);
}

function renderRows() {
  const box = $('chartlist'), words = $('localChartSearch').value.trim();
  if (!L.ready) { box.innerHTML = '<div class="ngo-skeleton song-skeleton"></div>'.repeat(9); return; }
  if (!matched.length) {
    box.innerHTML = words
      ? `<div class="miss-box"><div class="miss-title">本地没有「${esc(words)}」</div>
           <div class="btn-row"><button id="btnMissOnline" class="ngo-btn primary">去 MajdataNet 找</button><button id="btnMissImport" class="ngo-btn">导入文件…</button></div></div>`
      : '<div class="empty-box">这里还没有歌</div>';
    if (words) {
      $('btnMissOnline').onclick = () => { $('onlineQuery').value = words; onlineItems = []; showSongs('online'); };
      $('btnMissImport').onclick = () => api.pick('other');
    }
    return;
  }
  const rows = matched.slice(0, shownRows).map(s => {
    const rank = rankOf(bestOf(s)), in50 = best50.get(s.musicId);
    const row = document.createElement('div');
    row.className = 'song-row' + (s.musicId === selectedId ? ' sel' : '');
    row.dataset.mid = s.musicId;
    row.innerHTML = `<span class="lv-plate ${constTier(s.maxConst)}">${constant(s.maxConst)}</span>
      <div class="row-info"><div class="row-title">${esc(titleOf(s))}</div>
        <div class="row-meta">${esc([s.artist, bpmText(s), s.base ? '' : s.packLabel].filter(Boolean).join(' · '))}</div></div>
      <div class="row-score">${in50 ? `<span class="b50-tag" title="${in50.slot}">★</span>` : ''}${rank ? `<span class="row-ach">${bestOf(s).toFixed(2)}%</span>${rankTag(rank)}` : ''}</div>`;
    row.onclick = () => selectSong(s);
    return row;
  });
  if (matched.length > rows.length) {
    const more = document.createElement('button');
    more.className = 'ngo-btn more-btn';
    more.textContent = `再显示 ${Math.min(PAGE, matched.length - rows.length)} 首（${rows.length} / ${matched.length}）`;
    more.onclick = () => { shownRows += PAGE; renderLibrary(true); };
    rows.push(more);
  }
  box.replaceChildren(...rows);
}

function selectSong(s, { trail = false, scroll = false } = {}) {
  if (trail && selectedId != null && selectedId !== s.musicId) jump = { from: selectedId, to: s.musicId, at: performance.now() };
  selectedId = s.musicId;
  if (metronome && metronome.id !== s.musicId) { if (s.bpm) startMetronome(s); else stopMetronome(); }
  renderSong(s);
  kickStars();
  let row = null;
  for (const el of $$('#chartlist .song-row')) {
    const on = Number(el.dataset.mid) === selectedId;
    el.classList.toggle('sel', on);
    if (on) row = el;
  }
  if (scroll && row) row.scrollIntoView({ block: 'nearest' });
}

// ---------------------------------------------------------------- the song card
function similarSongs(s) {
  if (!s.bpm || !s.maxConst) return [];
  const distance = x => Math.abs(x.maxConst - s.maxConst) * 2.2 + Math.abs(x.bpm - s.bpm) / 70 - (x.genre === s.genre ? 0.15 : 0);
  return L.charts.filter(x => x !== s && x.bpm && x.maxConst).map(x => [distance(x), x]).sort((a, b) => a[0] - b[0]).slice(0, 3).map(([, x]) => x);
}

function renderSong(s) {
  const box = $('songInspector');
  if (!s) {
    box.innerHTML = !L.ready ? '<div class="ngo-skeleton"></div>'.repeat(3) : `<div class="insp-empty">
      <div class="insp-empty-big">${L.charts.length}</div><div>首歌${scoreMap.size ? `，打过 ${L.charts.filter(scoreOf).length}` : ''}</div>
      <div class="insp-empty-hint"><kbd>↑</kbd><kbd>↓</kbd> 切歌 · <kbd>Space</kbd> 节拍器 · <kbd>R</kbd> 随机</div></div>`;
    return;
  }
  const score = scoreOf(s), rank = rankOf(bestOf(s)), in50 = best50.get(s.musicId);
  const levels = new Map(((score && score.levels) || []).map(l => [l.level, l]));
  const beating = metronome && metronome.id === s.musicId;

  const strip = rank ? `<div class="insp-score-strip">${rankTag(rank)}<span>${score.bestAch.toFixed(4)}%</span>
      ${[COMBO[score.bestCombo], SYNC[score.bestSync]].filter(Boolean).map(t => `<span class="combo-tag">${t}</span>`).join('')}
      ${in50 ? `<span class="b50-tag">★ ${in50.slot}</span>` : ''}<span class="muted insp-plays">打过 ${score.plays} 次</span></div>`
    : '<div class="insp-score-strip none">还没打过</div>';

  const bars = s.levels.map(l => {
    const own = levels.get(l.index), ownRank = own && rankOf(own.ach);
    return `<div class="insp-bar"><span>${levelName(s.musicId, l.index)}</span><b>${l.constant ? constant(l.constant) : esc(l.text) || '—'}</b>
      <div class="insp-track"><div class="insp-fill l${l.index}" style="width:${Math.min(100, Math.max(8, l.constant / 15 * 100)).toFixed(1)}%"></div></div>
      <span class="insp-bar-meta">${ownRank ? `${rankTag(ownRank)}<span>${own.ach.toFixed(2)}%</span>` : `<span>${l.notes ? l.notes + ' notes' : '—'}</span>`}</span></div>`;
  }).join('');

  const chips = [['曲师', s.artist], ['谱师', s.designer], ['流派', s.genre], ['版本', s.version], ['曲包', s.base ? '' : s.packLabel]].filter(([, value]) => value)
    .map(([name, value]) => `<button class="insp-chip" data-q="${esc(value)}" title="搜「${esc(value)}」"><i>${name}</i>${esc(value)}</button>`).join('');
  const similar = similarSongs(s).map(x =>
    `<button class="insp-sim-btn" data-sim="${x.musicId}">${esc(titleOf(x))}（${constant(x.maxConst)} · ${x.bpm} BPM）</button>`).join('');

  box.innerHTML = `<div class="insp-hero">
      <div class="insp-plate ${constTier(s.maxConst)}"><b>${constant(s.maxConst)}</b><span>${s.musicId >= 100000 ? '宴' : s.dx ? 'DX' : 'STD'}</span></div>
      <div class="insp-head"><div class="insp-title">${esc(titleOf(s))}</div>
        <div class="insp-artist">${esc([s.artist, s.hasMovie && '有 MV', s.longMusic && '长曲'].filter(Boolean).join(' · '))}</div>
        ${s.bpm ? `<button id="btnBeat" class="bpm-pill${beating ? ' playing' : ''}" style="--bpm-dur:${(60 / s.bpm).toFixed(3)}s" title="按这个速度打拍子（Space）"><i class="bpm-beat"></i>${s.bpm} BPM</button>` : ''}
      </div></div>
    ${strip}<div class="insp-bars">${bars}</div><div class="insp-chips">${chips}</div>
    ${similar ? `<div class="insp-sim"><span class="insp-sim-lbl">定数和 BPM 相近</span><div class="insp-sim-row">${similar}</div></div>` : ''}
    <div class="insp-foot"><span class="muted">${s.owned ? '在我的谱库里' : '在游戏目录里，只读'}</span>${s.owned ? '<button id="btnInspDel" class="ngo-btn danger">删除</button>' : ''}</div>`;

  if (s.bpm) $('btnBeat').onclick = () => toggleMetronome(s);
  for (const chip of $$('.insp-chip', box)) chip.onclick = () => look('all', chip.dataset.q);
  for (const button of $$('.insp-sim-btn', box)) button.onclick = () => {
    const target = songById(Number(button.dataset.sim));
    if (!matchedIds.has(target.musicId)) look('all', '');
    selectSong(target, { trail: true, scroll: true });
  };
  if (s.owned) $('btnInspDel').onclick = () => confirmBox(`删除「${titleOf(s)}」？谱面和它的声音、封面会从硬盘上删掉。`, () => api.chartDelete(s.musicId), '删除');
}

// ---------------------------------------------------------------- sound: a metronome, and answers for the controller test
let audio = null;

function tone({ type = 'sine', from, to = from, volume, length }) {
  if (!audio) audio = new AudioContext();
  if (audio.state === 'suspended') audio.resume();
  const now = audio.currentTime, osc = audio.createOscillator(), gain = audio.createGain();
  osc.type = type;
  osc.frequency.setValueAtTime(from, now);
  osc.frequency.exponentialRampToValueAtTime(to, now + length * 0.8);
  gain.gain.setValueAtTime(volume, now);
  gain.gain.exponentialRampToValueAtTime(0.001, now + length);
  osc.connect(gain);
  gain.connect(audio.destination);
  osc.start(now);
  osc.stop(now + length + 0.01);
}

let metronome = null;   // { id, timer }

function stopMetronome() {
  if (!metronome) return;
  clearInterval(metronome.timer);
  metronome = null;
  if ($('btnBeat')) $('btnBeat').classList.remove('playing');
}

function startMetronome(s) {
  stopMetronome();
  let beat = 0;
  const tick = () => tone(beat++ % 4 === 0 ? { type: 'triangle', from: 1320, to: 660, volume: 0.16, length: 0.042 } : { from: 880, to: 440, volume: 0.1, length: 0.042 });
  tick();
  metronome = { id: s.musicId, timer: setInterval(tick, 60000 / s.bpm) };
  if ($('btnBeat')) $('btnBeat').classList.add('playing');
}

function toggleMetronome(s) {
  if (metronome && metronome.id === s.musicId) stopMetronome(); else if (s.bpm) startMetronome(s);
}

// ---------------------------------------------------------------- the star map
const GENRES = [
  { label: 'maimai', colour: '#d9c6ff', has: [] },
  { label: 'POPS', colour: '#ff85c8', has: ['pops', 'アニメ'] },
  { label: 'VOCALOID', colour: '#b692ff', has: ['niconico', 'ボーカロイド', 'vocaloid'] },
  { label: '東方', colour: '#ff6b81', has: ['東方', 'touhou'] },
  { label: 'GAME', colour: '#72ccff', has: ['ゲーム', 'バラエティ', 'game'] },
  { label: '音击/中二', colour: '#ffd166', has: ['オンゲキ', 'chunithm'] },
  { label: '宴', colour: '#f3a4f5', has: ['宴'] },
  { label: '自制', colour: '#90f4e4', has: [] },
];
function genreOf(s) {
  if (s.category === 'custom') return GENRES.length - 1;
  const name = s.genre.toLowerCase();
  return Math.max(0, GENRES.findIndex(g => g.has.some(word => name.includes(word))));
}
const scatter = n => { const x = Math.sin(n * 12.9898 + 78.233) * 43758.5453; return x - Math.floor(x); };

// Where a value sits between the bottom and the top of the map. A value nobody knows sits on the very edge.
const height = (value, low, high) => value ? 0.9 - (Math.max(low, Math.min(high, value)) - low) / (high - low) * 0.8 : 0.965;
const along = c => 0.05 + (Math.max(1, Math.min(15.2, c || 1)) - 1) / 14.2 * 0.9;
const LAYOUTS = {
  ring: null,
  bpm: { up: '↑ BPM 60–260', right: '定数 1.0 → 15.0', at: s => [along(s.maxConst), height(s.bpm, 60, 260)] },
  notes: { up: '↑ 物量 80–1500', right: '定数 1.0 → 15.0', at: s => [along(s.maxConst), height(s.maxNotes, 80, 1500)] },
  era: { up: '↑ 定数 1.0–15.0', right: '版本 旧 → 新，最右是自制', at: (s, latest) => [0.05 + Math.min(s.versionId, latest + 1) / (latest + 1.5) * 0.9, height(s.maxConst, 1, 15.2)] },
};

const MONO = getComputedStyle(document.documentElement).getPropertyValue('--mono');
let stars = [], starById = new Map(), hovered = null, starLayout = 'ring', starFrame = 0, jump = null;

function placeStars() {
  hovered = null;
  stars = L.charts.map(s => ({ s, x: 0, y: 0, tx: 0, ty: 0, genre: genreOf(s), seed: scatter(s.musicId), r: s.maxNotes ? Math.min(4, 1.6 + s.maxNotes / 1450 * 2.4) : 1.6 }));
  starById = new Map(stars.map(star => [star.s.musicId, star]));
  aimStars(true);
}

function ringRadii(w, h) {
  const ry = Math.min(h * 0.4, w * 0.36);
  return { rx: Math.min(w * 0.38, ry * 1.35), ry };
}

function aimStars(snap = false) {
  const w = $('galaxyCanvas').clientWidth || 760, h = $('galaxyCanvas').clientHeight || 420, { rx, ry } = ringRadii(w, h);
  const latest = Math.max(1, ...L.charts.filter(s => s.category !== 'custom').map(s => s.versionId));
  for (const star of stars) {
    let x, y;
    if (starLayout === 'ring') {
      const angle = (star.genre + (star.seed - 0.5) * 0.74) / GENRES.length * Math.PI * 2 - Math.PI / 2;
      const reach = 0.46 + (Math.max(1, Math.min(15.2, star.s.maxConst || 8)) - 1) / 14.2 * 0.54;
      x = 0.5 + Math.cos(angle) * rx / w * reach;
      y = 0.5 + Math.sin(angle) * ry / h * reach;
    } else {
      [x, y] = LAYOUTS[starLayout].at(star.s, latest);
      x += (star.seed - 0.5) * 0.014;
    }
    star.tx = Math.max(0.03, Math.min(0.97, x));
    star.ty = Math.max(0.07, Math.min(0.97, y));
    if (snap) { star.x = star.tx; star.y = star.ty; }
  }
}

function drawStars(now) {
  const canvas = $('galaxyCanvas'), w = canvas.clientWidth, h = canvas.clientHeight;
  if (canvas.offsetParent === null || !w || !h) return false;
  const dpr = Math.min(2, window.devicePixelRatio || 1);
  if (canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)) {
    canvas.width = Math.round(w * dpr);
    canvas.height = Math.round(h * dpr);
    aimStars(true);
  }
  const ctx = canvas.getContext('2d');
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.clearRect(0, 0, w, h);

  const cx = w / 2, cy = h / 2, { rx, ry } = ringRadii(w, h), ring = starLayout === 'ring';
  const scored = scoreMap.size > 0, focus = hovered || starById.get(selectedId);
  const line = (x0, y0, x1, y1) => { ctx.beginPath(); ctx.moveTo(x0, y0); ctx.lineTo(x1, y1); ctx.stroke(); };
  const oval = scale => { ctx.beginPath(); ctx.ellipse(cx, cy, rx * scale, ry * scale, 0, 0, Math.PI * 2); ctx.stroke(); };
  const dot = (x, y, r) => { ctx.beginPath(); ctx.arc(x, y, r, 0, Math.PI * 2); };

  ctx.lineWidth = 1;
  ctx.strokeStyle = 'rgba(144, 244, 228, 0.12)';
  ctx.fillStyle = 'rgba(215, 200, 255, 0.65)';
  ctx.font = `10px ${MONO}`;
  if (ring) {
    [0.44, 0.72, 1].forEach(oval);
    ctx.strokeStyle = 'rgba(182, 146, 255, 0.10)';
    ctx.textAlign = 'center';
    GENRES.forEach((g, i) => {
      const middle = i / GENRES.length * Math.PI * 2 - Math.PI / 2, edge = middle + Math.PI / GENRES.length;
      line(cx + Math.cos(edge) * rx * 0.44, cy + Math.sin(edge) * ry * 0.44, cx + Math.cos(edge) * rx * 1.04, cy + Math.sin(edge) * ry * 1.04);
      ctx.fillText(g.label, cx + Math.cos(middle) * rx * 1.15, cy + Math.sin(middle) * ry * 1.11 + 3);
    });
  } else {
    for (const y of [0.25, 0.5, 0.75]) line(14, h * y, w - 14, h * y);
    ctx.textAlign = 'right';
    ctx.fillText(LAYOUTS[starLayout].up, w - 10, 18);
    ctx.fillText(LAYOUTS[starLayout].right, w - 10, h - 8);
  }

  let again = false;
  if (lens === 'b50') {   // the best 50 as two constellations
    for (const [ids, colour] of [[best50Old, 'rgba(255, 230, 117, 0.28)'], [best50New, 'rgba(144, 244, 228, 0.36)']]) {
      ctx.strokeStyle = colour;
      ctx.lineWidth = 1.1;
      ctx.beginPath();
      ids.map(id => starById.get(id)).filter(star => star && matchedIds.has(star.s.musicId)).forEach((star, i) => ctx[i ? 'lineTo' : 'moveTo'](star.x * w, star.y * h));
      ctx.stroke();
    }
  }
  if (jump) {
    const age = (now - jump.at) / 520, a = starById.get(jump.from), b = starById.get(jump.to);
    if (age >= 1 || !a || !b) jump = null;
    else {
      again = true;
      ctx.strokeStyle = `rgba(144, 244, 228, ${(1 - age) * 0.85})`;
      ctx.lineWidth = 1.8;
      ctx.setLineDash([4, 4]);
      line(a.x * w, a.y * h, b.x * w, b.y * h);
      ctx.setLineDash([]);
    }
  }
  if (focus && ring) {
    ctx.strokeStyle = 'rgba(144, 244, 228, 0.36)';
    ctx.lineWidth = 1;
    line(cx, cy, focus.x * w, focus.y * h);
  }

  const hue = now * 0.045 % 360;
  let shimmer = false;
  for (const star of stars) {
    const dx = star.tx - star.x, dy = star.ty - star.y;
    if (Math.abs(dx) > 0.0006 || Math.abs(dy) > 0.0006) { star.x += dx * 0.22; star.y += dy * 0.22; again = true; }
    else { star.x = star.tx; star.y = star.ty; }
    const x = star.x * w, y = star.y * h, hit = matchedIds.has(star.s.musicId);
    const selected = star.s.musicId === selectedId, near = selected || star === hovered, rank = rankOf(bestOf(star.s));
    let colour = GENRES[star.genre].colour, alpha = hit ? 0.86 : 0.1, r = star.r;
    if (scored && rank) {
      colour = rank.rainbow ? `hsl(${(hue + star.seed * 160) % 360}, 95%, 76%)` : rank.colour;
      alpha = hit ? 0.96 : 0.16;
      r += rank.flare ? 1.15 : rank.glow ? 0.65 : 0.25;
      shimmer = shimmer || rank.rainbow && hit;
    } else if (scored) { colour = '#9d8acc'; alpha = hit ? 0.23 : 0.05; r = Math.max(1.25, r * 0.65); }

    if (hit && rank && (rank.flare || rank.glow)) {
      ctx.globalAlpha = rank.flare ? 0.24 : 0.14;
      ctx.fillStyle = colour;
      dot(x, y, r + 3.2);
      ctx.fill();
    }
    ctx.globalAlpha = near ? 1 : alpha;
    ctx.fillStyle = selected ? '#90f4e4' : colour;
    dot(x, y, selected ? r + 2.2 : near ? r + 1.6 : r);
    ctx.fill();
    if (hit && rank && rank.flare) {
      const reach = r + (near ? 7.5 : 4.2);
      ctx.globalAlpha = near ? 0.9 : 0.55;
      ctx.strokeStyle = colour;
      ctx.lineWidth = 1;
      line(x - reach, y, x + reach, y);
      line(x, y - reach, x, y + reach);
    }
    if (near) {
      ctx.globalAlpha = 0.72;
      ctx.strokeStyle = '#90f4e4';
      ctx.lineWidth = 1.5;
      dot(x, y, r + 5.5);
      ctx.stroke();
    }
  }
  ctx.globalAlpha = 1;

  if (ring) {   // the middle of the ring, where the game shows the song
    const say = (big, small, colour) => {
      ctx.textAlign = 'center';
      ctx.font = `700 13px ${MONO}`;
      ctx.fillStyle = colour;
      ctx.fillText(big, cx, cy - 2);
      ctx.font = `10.5px ${MONO}`;
      ctx.fillStyle = 'rgba(215, 200, 255, 0.78)';
      ctx.fillText(small, cx, cy + 13);
    };
    if (focus) {
      const s = focus.s, rank = rankOf(bestOf(s));
      if (s.bpm && !S.running) {
        again = true;
        const pulse = 1 - Math.min(1, now / 1000 * s.bpm / 60 % 1 * 2.2);
        ctx.strokeStyle = `rgba(144, 244, 228, ${0.18 + pulse * 0.42})`;
        ctx.lineWidth = 1.5;
        oval(0.34 + pulse * 0.045);
      }
      say(rank ? `${rank.label} · ${bestOf(s).toFixed(2)}%` : `没打过 · ${constant(s.maxConst)}`, titleOf(s).length > 16 ? titleOf(s).slice(0, 15) + '…' : titleOf(s),
        !rank ? '#cbbef2' : rank.rainbow ? `hsl(${hue}, 95%, 78%)` : rank.colour);
    } else if (S.player && S.player.rating) say(`${S.player.name} · ${S.player.rating}`, `打过 ${S.player.playedSongs} / ${stars.length}`, '#90f4e4');
    else say(`${matchedIds.size} / ${stars.length}`, '', '#90f4e4');
  }
  return again || shimmer && !S.running && !document.hidden;
}

function kickStars() {
  if (starFrame) return;
  const step = now => { starFrame = drawStars(now) ? requestAnimationFrame(step) : 0; };
  starFrame = requestAnimationFrame(step);
}

function renderLegend() {
  $('galaxyLegend').innerHTML = scoreMap.size
    ? [['rgba(155,138,205,0.55)', '没打过'], ['#55c5ff', 'B'], ['#ff6fa8', 'A'], ['#ffab40', 'S'], ['#ffe675', 'SS'], ['#90f4e4', 'SSS'], ['linear-gradient(90deg,#ff85c8,#ffe675,#90f4e4)', 'SSS+']]
      .map(([colour, label]) => `<span class="gl-dot"><i style="background:${colour}"></i>${label}</span>`).join('')
    : '<span>颜色是流派，大小是物量</span>';
}

function setLibView(view) {
  libView = view;
  localStorage.setItem('ame.libView', view);
  for (const button of $$('.vbtn')) button.setAttribute('aria-checked', String(button.dataset.view === view));
  $('chartlist').hidden = view !== 'list';
  $('galaxyBox').hidden = view !== 'stars';
  hovered = null;
  $('galaxyTip').hidden = true;
  if (view === 'stars') { aimStars(true); kickStars(); }
}

{
  const canvas = $('galaxyCanvas'), tip = $('galaxyTip');
  const nearest = e => {
    const box = canvas.getBoundingClientRect(), mx = e.clientX - box.left, my = e.clientY - box.top;
    let found = null, closest = 160;
    for (const star of stars) {
      if (!matchedIds.has(star.s.musicId)) continue;
      const distance = (star.x * box.width - mx) ** 2 + (star.y * box.height - my) ** 2;
      if (distance < closest) { closest = distance; found = star; }
    }
    return { found, mx, my, box };
  };
  canvas.onmousemove = e => {
    const { found, mx, my, box } = nearest(e);
    if (found !== hovered) { hovered = found; kickStars(); }
    tip.hidden = !found;
    if (!found) return;
    const s = found.s, rank = rankOf(bestOf(s)), in50 = best50.get(s.musicId);
    const facts = [s.artist, constant(s.maxConst), bpmText(s), rank ? `${rank.label} ${bestOf(s).toFixed(2)}%${in50 ? `（${in50.slot}）` : ''}` : '没打过'];
    tip.innerHTML = `<b>${esc(titleOf(s))}</b><span>${esc(facts.filter(Boolean).join(' · '))}</span>`;
    tip.style.left = Math.min(box.width - tip.offsetWidth - 8, Math.max(8, mx + 12)) + 'px';
    tip.style.top = Math.max(8, my - tip.offsetHeight - 10) + 'px';
  };
  canvas.onmouseleave = () => { hovered = null; tip.hidden = true; kickStars(); };
  canvas.onclick = e => { const { found } = nearest(e); if (found) selectSong(found.s); };
  new ResizeObserver(kickStars).observe($('galaxyBox'));
}

// ---------------------------------------------------------------- tools of the library
function closeImportMenu() {
  $('importMenu').hidden = true;
  $('btnImportMenu').setAttribute('aria-expanded', 'false');
}

let picking = 0;
function pickAny() {
  if (!matched.length) { showToast('这里没有歌可以抽。'); return; }
  clearInterval(picking);
  let turns = 0;
  picking = setInterval(() => {
    const s = matched[Math.floor(Math.random() * matched.length)], last = ++turns === 7;
    if (last) clearInterval(picking);
    selectSong(s, { scroll: last });
    if (last) showToast([`${titleOf(s)}（${constant(s.maxConst)}）`, bpmText(s)].filter(Boolean).join(' · '));
  }, 55);
}

// ↑ ↓ to move, Space for the metronome, R for a random song, / to search.
function songKey(e) {
  if (chartSub !== 'library') return;
  const typing = ['INPUT', 'TEXTAREA', 'SELECT'].includes(document.activeElement.tagName);
  if (e.key === 'Escape') {
    if (!$('importMenu').hidden) closeImportMenu();
    else if ($('localChartSearch').value) look(lens, '');
    else stopMetronome();
    if (typing) document.activeElement.blur();
    return;
  }
  if (typing || e.ctrlKey || e.altKey || e.metaKey) return;
  const current = matched.findIndex(s => s.musicId === selectedId);
  if (e.key === '/') { $('localChartSearch').focus(); $('localChartSearch').select(); }
  else if (e.key === 'ArrowDown' && matched.length) selectSong(matched[Math.min(matched.length - 1, current + 1)], { scroll: true });
  else if (e.key === 'ArrowUp' && matched.length) selectSong(matched[Math.max(0, current - 1)], { scroll: true });
  else if (e.key === ' ' && document.activeElement.tagName !== 'BUTTON' && songById(selectedId)) toggleMetronome(songById(selectedId));
  else if (e.key === 'r' || e.key === 'R') pickAny();
  else return;
  e.preventDefault();
}

for (const name in chartSubs) $(chartSubs[name].button).onclick = () => showSongs(name);
for (const button of $$('.vbtn')) button.onclick = () => setLibView(button.dataset.view);
for (const button of $$('.gmode')) button.onclick = () => {
  starLayout = button.dataset.gmode;
  for (const other of $$('.gmode')) other.setAttribute('aria-checked', String(other === button));
  aimStars();
  kickStars();
};
$('localChartSearch').oninput = () => look(lens);
$('btnFatePick').onclick = pickAny;
$('btnImportMenu').onclick = () => {
  $('importMenu').hidden = !$('importMenu').hidden;
  $('btnImportMenu').setAttribute('aria-expanded', String(!$('importMenu').hidden));
};
document.addEventListener('click', e => { if (!e.target.closest('.menu-wrap')) closeImportMenu(); });
$('btnImportArchive').onclick = () => { closeImportMenu(); api.pick('other'); };
$('btnAddChart').onclick = () => { closeImportMenu(); api.chartAdd(); };
$('btnTogglePacks').onclick = () => { closeImportMenu(); renderPacks(); $('packwin').hidden = false; };
$('btnOwnFolder').onclick = () => api.openFolder('charts');

// ---------------------------------------------------------------- packs
function renderPacks() {
  $('packlist').replaceChildren(...L.packs.map(p => {
    const row = document.createElement('div');
    row.className = 'list-row pack' + (p.enabled ? '' : ' off');
    row.innerHTML = `<span class="ngo-tag">${esc(p.name)}</span>
      <div class="row-info"><div class="row-title">${esc(p.label)}</div><div class="row-meta">${esc([p.songs + ' 首', p.sampleSongs.join('、')].filter(Boolean).join(' · '))}</div></div>
      ${p.owned ? `<input type="checkbox" class="ngo-switch" aria-label="启用${esc(p.label)}"${p.enabled ? ' checked' : ''}>` : '<span class="muted">只读</span>'}`;
    if (p.owned) row.querySelector('input').onchange = e => api.packToggle(p.name, e.target.checked);
    return row;
  }));
}

// ---------------------------------------------------------------- MajdataNet
const ONLINE_PAGE = 20;
let onlineItems = [], onlinePage = 0, onlineSort = 0, onlineAsked = 0;
$('onlineApiUrl').value = localStorage.getItem('ame.onlineApi') || $('onlineApiUrl').value;

async function loadOnline(page) {
  const asked = ++onlineAsked;
  onlinePage = page;
  $('onlineStatus').textContent = '搜索中…';
  $('onlineList').innerHTML = '<div class="ngo-skeleton song-skeleton"></div>'.repeat(8);
  $('btnOnlinePrev').disabled = $('btnOnlineNext').disabled = true;
  const r = await api.chartOnlineList({ url: $('onlineApiUrl').value.trim(), query: $('onlineQuery').value.trim(), sort: onlineSort, page })
    .catch(error => ({ ok: false, error: error.message }));
  if (asked !== onlineAsked) return;   // another search was started meanwhile
  onlineItems = r.ok ? r.items : [];
  $('onlinePageTag').textContent = page + 1;
  $('btnOnlinePrev').disabled = page === 0;
  $('btnOnlineNext').disabled = onlineItems.length < ONLINE_PAGE;
  $('onlineStatus').textContent = r.ok ? `第 ${page + 1} 页，${onlineItems.length} 首` : '没有读到';
  if (r.ok) renderOnline();
  else $('onlineList').innerHTML = `<div class="empty-box">没有读到谱面：${esc(r.error)}</div>`;
}

const thumbs = new Map();
function renderOnline() {
  if (!onlineItems.length) { $('onlineList').innerHTML = '<div class="empty-box">没有找到</div>'; return; }
  const titles = new Set(L.charts.map(s => s.title.trim().toLowerCase()));
  $('onlineList').replaceChildren(...onlineItems.map(item => {
    const row = document.createElement('div');
    row.className = 'list-row';
    const facts = [item.artist, item.designer, (item.levels || []).filter(Boolean).join(' / ')].filter(Boolean).join(' · ');
    row.innerHTML = `<div class="thumb">♪</div>
      <div class="row-info"><div class="row-title">${esc(item.title)}</div><div class="row-meta">${esc(facts)}</div></div>
      ${titles.has((item.title || '').trim().toLowerCase()) ? '<span class="ngo-tag ok">有同名的</span>' : '<span></span>'}
      <button class="ngo-btn primary">导入</button>`;
    const button = row.querySelector('button'), thumb = row.querySelector('.thumb');
    button.onclick = async () => {
      button.disabled = true;
      button.textContent = '导入中…';
      try {
        const r = await api.chartOnlineImport({ url: $('onlineApiUrl').value.trim(), id: item.id, title: item.title, artist: item.artist, designer: item.designer, imageUrl: item.imageUrl });
        showToast(r.ok ? r.message : r.error);
      } finally {
        button.disabled = false;
        button.textContent = '导入';
      }
    };
    const paint = uri => { if (uri) thumb.innerHTML = `<img src="${esc(uri)}" alt="">`; };
    if (thumbs.has(item.imageUrl)) paint(thumbs.get(item.imageUrl));
    else if (item.imageUrl) api.chartOnlineThumb(item.imageUrl).then(uri => { thumbs.set(item.imageUrl, uri); paint(uri); });
    return row;
  }));
}

$('btnOnlineSearch').onclick = () => loadOnline(0);
$('onlineQuery').onkeydown = e => { if (e.key === 'Enter') loadOnline(0); };
$('btnOnlinePrev').onclick = () => loadOnline(onlinePage - 1);
$('btnOnlineNext').onclick = () => loadOnline(onlinePage + 1);
$('btnOnlineApiApply').onclick = () => {
  const standard = $('onlineApiUrl').defaultValue, url = $('onlineApiUrl').value.trim() || standard;
  $('onlineApiUrl').value = url;
  if (url === standard) localStorage.removeItem('ame.onlineApi'); else localStorage.setItem('ame.onlineApi', url);
  loadOnline(0);
};
for (const button of $$('.sortbtn')) button.onclick = () => {
  onlineSort = Number(button.dataset.sort);
  for (const other of $$('.sortbtn')) other.setAttribute('aria-checked', String(other === button));
  loadOnline(0);
};
