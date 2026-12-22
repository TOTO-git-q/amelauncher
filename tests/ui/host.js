// A launcher that is not there: answers the page's calls from made-up data and keeps a list of what was asked.
// Runs before the page's own scripts. Every answer has the shape MainForm sends.
(() => {
  const listeners = [];
  const calls = window.__calls = [];
  const send = data => setTimeout(() => listeners.forEach(fn => fn({ data: JSON.parse(JSON.stringify(data)) })), 0);
  const push = window.__push = (ch, value) => send({ ch, value });

  // ---- songs
  let seed = 7;
  const random = () => (seed = seed * 16807 % 2147483647) / 2147483647;
  const pick = list => list[Math.floor(random() * list.length)];
  const genres = ['POPS＆アニメ', 'niconico＆ボーカロイド', '東方Project', 'ゲーム＆バラエティ', 'maimai', 'オンゲキ＆CHUNITHM'];
  const versions = ['maimai', 'maimai PLUS', 'GreeN', 'ORANGE', 'PiNK', 'MURASAKi', 'MiLK', 'FiNALE', 'maimai DX', 'Splash', 'UNiVERSE', 'FESTiVAL', 'BUDDiES', 'PRiSM', 'CiRCLE', 'MAGiCAL'];
  const charts = [];
  for (let i = 0; i < 640; i++) {
    const utage = i > 620, custom = i >= 600 && !utage, version = Math.floor(random() * versions.length), top = 8 + random() * 7.1;
    const levels = utage ? [{ index: 0, constant: 13.7, text: '13.7', designer: 'タロー', notes: 900 }]
      : [0, 1, 2, 3, ...(random() > 0.85 ? [4] : [])].map(index => {
        const constant = Math.round((index === 4 ? Math.min(15, top + 0.4) : Math.max(2, top - (3 - index) * 2.6)) * 10) / 10;
        return { index, constant, text: String(constant), designer: index > 1 ? pick(['タロー', 'ハナコ', 'ジロー']) : '', notes: Math.round(constant * 70 + random() * 120) };
      });
    charts.push({
      musicId: utage ? 110000 + i : i % 3 ? 10000 + i : 100 + i, title: i === 5 ? '　' : `${pick(['星', '夜', '桜', '雨', '光', '風'])}の${pick(['メロディ', 'パレード', '約束', 'ステップ', '方程式', '交響曲'])} ${i}`,
      artist: pick(['テスト楽団', 'サンプルP', 'Example Sound Team', '']), designer: levels[levels.length - 1].designer, genre: utage ? '宴会場' : pick(genres), bpm: i % 41 ? Math.round(90 + random() * 160) : 0,
      maxConst: Math.max(...levels.map(l => l.constant)), maxNotes: Math.max(...levels.map(l => l.notes)), dx: i % 3 !== 0 && !utage, hasMovie: i === 12, longMusic: i === 13,
      base: !custom && i < 400, owned: custom, category: custom ? 'custom' : 'official', pack: custom ? 'A950' : i < 400 ? 'A000' : 'K010', packLabel: custom ? '我的谱库' : i < 400 ? '游戏本体' : '扩展包 K010',
      version: custom ? '自制' : versions[version], versionId: custom ? 99 : version, mtime: custom ? 1700000000000 + i * 1000 : 0, levels,
    });
  }
  const packs = [
    { name: 'A950', label: '我的谱库', base: false, owned: true, enabled: true, songs: 21, sampleSongs: charts.filter(s => s.owned).slice(0, 3).map(s => s.title) },
    { name: 'A000', label: '游戏本体', base: true, owned: false, enabled: true, songs: 400, sampleSongs: charts.slice(0, 3).map(s => s.title) },
    { name: 'K010', label: '游戏目录里的扩展包', base: false, owned: false, enabled: true, songs: 219, sampleSongs: charts.slice(400, 403).map(s => s.title) },
  ];
  const library = { ready: true, charts, packs, issues: [] };

  // ---- the player
  const scores = {};
  charts.forEach((s, i) => {
    if (i % 5 > 2 || s.category === 'custom') return;
    const levels = s.levels.filter(l => l.index >= 2 || s.musicId >= 100000).map(l => ({
      level: l.index, ach: Math.round((l.constant > 14 ? 96 + random() * 4.6 : 98 + random() * 3) * 10000) / 10000, combo: Math.floor(random() * 5), sync: Math.floor(random() * 6), dx: 1500, plays: 1 + Math.floor(random() * 5),
    }));
    levels.forEach(l => { l.ach = Math.min(101, l.ach); });
    scores[s.musicId] = { bestAch: Math.max(...levels.map(l => l.ach)), bestCombo: Math.max(...levels.map(l => l.combo)), bestSync: levels[0].sync, plays: levels.reduce((n, l) => n + l.plays, 0), levels };
  });
  const ranked = charts.filter(s => scores[s.musicId] && s.musicId < 100000).sort((a, b) => b.maxConst - a.maxConst);
  const player = {
    name: 'ＴＥＳＴ', rating: 15234, highestRating: 15300, playCount: 321, lastPlay: '2026-01-02T10:00:00Z', playedSongs: Object.keys(scores).length,
    sssPlusCount: Object.values(scores).filter(s => s.bestAch >= 100.5).length,
    b50: ranked.slice(0, 50).map((s, i) => ({ musicId: s.musicId, level: 3, ach: scores[s.musicId].bestAch, isNew: i >= 35 })), scores,
  };

  // ---- the launcher
  const card = '12345678901234567890', second = '21098765432109876543';
  const chip = (state, text) => ({ state, text });
  const state = window.__state = {
    setupDone: true, lostRoot: '', pending: null, needAccount: false, busy: null, running: false, started: false, stage: '运行中',
    game: { version: 'SDEZ 1.70', root: 'X:\\games\\maimai\\Package', optionPacks: 12 }, player,
    profiles: { activeId: 'online', items: [{ id: 'online', name: '联网 · play.example.net', custom: false }, { id: 'offline', name: '离线 · 成绩记在本机', custom: false }, { id: 'ch-1', name: '朋友的服 · friend.example', custom: true }] },
    checks: {
      controller: chip('ok', '手台已连接：Maimoller。'), touch: chip('ok', 'Maimoller 的触屏和按键走同一条 USB 线。'),
      network: chip('ok', 'play.example.net · 31 ms，刷卡服务器 · 35 ms。'), audio: chip('warn', '示例耳机 是蓝牙设备，声音会慢一截，打歌请换有线的。'), leftover: false,
    },
    plugins: [
      { id: 'ame-hud', name: 'AmeHud', version: 'v1.0.0 · 原生', description: '判定偏差条、结算分布、中心准心和 FAST / LATE。', enabled: true, hot: true, state: 'ready', note: '' },
      { id: 'hide-perfect-fx', name: 'HidePerfectFx', version: 'v1.2.0 · 原生', description: '去掉 PERFECT 的特效。', enabled: false, hot: true, state: 'off', note: '已停用' },
      { id: 'skin', name: '示例皮肤', version: 'v1.0.0 · 原生', description: '一个很长很长很长很长很长很长很长很长很长很长很长很长很长很长的说明。', enabled: true, hot: false, state: 'ready', note: '' },
      { id: '', name: 'mods\\broken：plugin.json 读不懂', version: '', description: '', enabled: false, hot: false, state: 'bad', note: '没有加载' },
    ],
    displays: [{ n: 1, w: 3840, h: 2160, hz: 144, primary: true }, { n: 2, w: 1080, h: 1920, hz: 60, primary: false }],
    settings: { monitor: '2', window: 'fill', windowNote: '会直接输出到屏幕 2（1080×1920，60 Hz）。', early: true, boost: true, exclusive: true, soundNote: '独占播放，双声道，请求 4 ms 缓冲' },
    about: { release: 'P8', built: '2026-01-02 03:04', kernel: 'ame_kernel 0123abcd', mcp: '"X:\\AmeLauncher.exe" --mcp' },
  };
  const play = window.__play = {
    unlockAll: true, inifTicket: true, infiniteFreedom: false, syncPortal: false, showDecimal: true, timingDisplay: true, centerReticle: true, disableMask: false, statusHudStart: true,
    hudOn: true, touchOffsetMs: 0, always: '一直开着：不闭店、跳过开机警告、选歌不倒计时、按住 3·4·5·6 重开、按住 2·3·6·7 跳过这首。两个按住的快捷要先在游戏里打开 TRACK SKIP。',
    cards: [{ name: 'Main', code: card, active: true }, { name: '备用', code: second, active: false }],
  };
  const row = (ach, dx, combo, sync) => ({ ach, dx, combo, sync });
  const book = window.__book = {
    card: 'Main', charts: 384, plays: 57, offlinePlays: 9, rating: 15234, ratingAt: '2026-01-02T10:00:00Z', ratingOffline: false, server: 'MuNET',
    clouds: [{ server: 'MuNET', at: '2026-01-02T10:00:00Z', charts: 381, fromGame: false, current: true }, { server: '朋友的服', at: '2025-12-20T10:00:00Z', charts: 14, fromGame: false, current: false }],
    waiting: [
      { musicId: ranked[0].musicId, level: 3, title: ranked[0].title, at: '2026-01-02T12:30:00Z', server: 'MuNET', state: 'next', canDisown: true, before: row(99.1234, 2011, 1, 0), after: row(100.5678, 2103, 3, 2), cloudKnown: true },
      { musicId: ranked[1].musicId, level: 4, title: ranked[1].title, at: '2026-01-02T12:20:00Z', server: 'MuNET', state: 'next', canDisown: false, before: null, after: row(97.0123, 1800, 0, 5), cloudKnown: true },
      { musicId: 110623, level: 0, title: charts[623].title, at: '', server: 'MuNET', state: 'refused', canDisown: false, before: null, after: row(150.5, 3000, 2, 0), cloudKnown: true },
      { musicId: ranked[2].musicId, level: 2, title: ranked[2].title, at: '2026-01-02T12:00:00Z', server: 'MuNET', state: 'sent', canDisown: false, before: row(100.1, 1700, 1, 0), after: row(100.1, 1732, 1, 0), cloudKnown: true },
    ],
    recent: [
      { musicId: ranked[0].musicId, level: 3, title: ranked[0].title, at: '2026-01-02T12:30:00Z', place: '离线', score: row(100.5678, 2103, 3, 0), best: true },
      { musicId: ranked[1].musicId, level: 4, title: ranked[1].title, at: '2026-01-02T12:20:00Z', place: 'MuNET', score: row(97.0123, 1800, 0, 5), best: false },
      { musicId: ranked[2].musicId, level: 2, title: ranked[2].title, at: '2026-01-02T12:00:00Z', place: 'MuNET，游客局', score: row(88.1, 1700, 0, 0), best: false },
    ],
    notMine: [{ musicId: ranked[5].musicId, level: 3, title: ranked[5].title }], unclaimed: 6,
    batches: [
      { file: 'a.jsonl', kind: 'csv', label: '水鱼 · 示例.csv', at: '2026-01-01T09:00:00Z', charts: 40 },
      { file: 'b.jsonl', kind: 'left', label: 'MuNET', at: '2025-12-31T09:00:00Z', charts: 2 },
      { file: 'c.jsonl', kind: 'claim', label: 'Main', at: '2025-12-30T09:00:00Z', charts: 3 },
    ],
    unreadable: 0, carryOver: true, offlineScores: true, autoSave: true,
  };
  let pad = {
    singlePlayer: true, judgeA: 0, judgeB: 0.5, ledOn: false, fnKeys: ['card.swipe', 'none', 'none'],
    fnActions: [{ id: 'none', label: '交给游戏' }, { id: 'card.swipe', label: '刷当前的卡（登录界面）' }, { id: 'card.next', label: '换下一张卡' }],
  };
  let tool = { path: null, name: null, running: false };
  const online = Array.from({ length: 20 }, (_, i) => ({ id: 'o' + i, title: i ? `在线曲 ${i}` : charts[0].title, artist: '某某', designer: '某谱师', uploader: 'u', levels: ['', '', '9', '12+', '14'], imageUrl: '' }));

  const state$ = change => { change(); push('state', state); };
  const answers = {
    state: () => { push('library', library); return state; },
    'account-get': () => ({ channel: '', server: 'play.example.net', aimeDb: 'aime.example.net', keychip: 'TEST-00000000000', keychipShared: false, old: state.needAccount ? { server: 'old.example', aimeDb: 'aime.old.example', keychip: 'TEST-11111111111', card } : null }),
    'account-set': () => ({ ok: true }), 'profile-save': () => ({ ok: true }), 'profile-delete': () => ({ ok: true }),
    'profile-select': id => { state$(() => { state.profiles.activeId = id; }); return { ok: true }; },
    'network-heal': () => state.checks.network, 'kill-stale-game': () => ({ killed: 1 }), 'random-card': () => second,
    'setup-run': () => state$(() => { state.pending = null; state.setupDone = state.needAccount = true; }),
    'setup-cancel': () => state$(() => { state.pending = null; state.needAccount = false; }),
    'setup-finish': () => { state$(() => { state.needAccount = false; }); return { ok: true }; },
    'sinmod-config-get': () => play, 'sinmod-config-set': patch => Object.assign(play, patch),
    'controller-get': () => pad,
    'controller-set': (key, value) => { if (key.startsWith('fn')) pad.fnKeys[key[2] - 1] = value; else pad[key] = value; return null; },
    'card-add': c => { play.cards.forEach(x => { x.active = false; }); play.cards.push({ name: c.name || 'Card', code: c.code, active: true }); return { ok: true, name: c.name, known: false }; },
    'card-use': code => { play.cards.forEach(x => { x.active = x.code === code; }); return null; },
    'card-delete': code => { play.cards = play.cards.filter(x => x.code !== code); return null; },
    'plugin-toggle': (id, on) => { state$(() => { state.plugins.find(p => p.id === id).enabled = on; }); if (id === 'ame-hud') play.hudOn = on; return { ok: true, message: on ? '已启用。' : '已停用。' }; },
    'plugin-sdk-protocol': () => ({ ok: true, text: 'protocol' }),
    'mcp-agents-list': () => ({ ok: true, url: state.about.mcp, snippet: '{}', agents: [
      { id: 'a', name: 'Agent A', path: 'X:\\a.json', detected: true, registered: false }, { id: 'b', name: 'Agent B', path: 'X:\\b.json', detected: true, registered: true }, { id: 'c', name: 'Agent C', path: 'X:\\c.json', detected: false, registered: false }] }),
    'mcp-agent-register': () => ({ ok: true }),
    'vendor-tool': () => tool, 'vendor-tool-pick': () => (tool = { path: 'X:\\tool.exe', name: 'tool.exe', running: false }), 'vendor-tool-update': () => tool,
    'vendor-tool-open': () => { tool.running = true; return null; }, 'vendor-tool-close': () => { tool.running = false; return tool; },
    'usb-suspend': () => ({ ac: 1, dc: 1 }), 'usb-suspend-disable': () => ({ ok: true }),
    'chart-online-list': q => q.query === '坏掉' ? { ok: false, error: '连不上谱源' } : { ok: true, apiUrl: q.url, items: q.query === '没有' ? [] : online },
    'chart-online-import': s => ({ ok: true, title: s.title, message: `「${s.title}」已经加进我的谱库。` }),
    scores: () => book, 'settings-set': patch => { state$(() => Object.assign(state.settings, patch)); return null; },
    start: () => state$(() => { state.running = state.started = true; }),
    stop: () => state$(() => { state.running = state.started = false; }),
    'expert-diagnose': () => { push('jine', { id: 'j', text: '✓ 游戏齐全。\n！ 示例耳机是蓝牙设备。\n✕ 插件 broken：读不懂', actions: [] }); return null; },
    'scores-claim': () => { push('jine', { id: 'k', text: '6 张谱面归到了「Main」名下。', actions: ['撤销'] }); return null; },
  };

  window.chrome = window.chrome || {};
  Object.defineProperty(window.chrome, 'webview', { value: {
    addEventListener: (_, fn) => listeners.push(fn),
    postMessage: ({ id, ch, args }) => {
      calls.push([ch, ...args]);
      try { send({ id, ok: true, value: answers[ch] ? answers[ch](...args) ?? null : null }); }
      catch (error) { send({ id, ok: false, error: String(error) }); }
    },
    postMessageWithAdditionalObjects: (message, files) => { calls.push([message.ch, ...message.args, files.length + ' files']); send({ id: message.id, ok: true, value: null }); },
  } });
})();
