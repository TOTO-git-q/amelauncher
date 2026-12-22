// 成绩: what this computer and the server know about the active card, what still has to go up, and tables in and out.
let scoreTimer = 0, scoreAsked = 0;

function refreshScores() {
  clearTimeout(scoreTimer);
  scoreTimer = setTimeout(async () => {
    const asked = ++scoreAsked, book = await api.scores();
    if (asked === scoreAsked) takeScores(book);
  }, 150);
}

function takeScores(book) {
  clearTimeout(scoreTimer);
  scoreAsked++;
  D = book;
  if (!S || inSetup()) return;
  renderHint();
  if (tab === 'charts' && chartSub === 'scores') renderScores();
}

const WAITING = {
  next: ['下次登录补传', ''],
  sent: ['已上传，下次登录核对', 'ok'],
  refused: ['服务器没有收，不再重发', 'bad'],
  off: ['补传关着，只留在本机', 'warn'],
};
const BATCHES = {
  csv: ['notepad', label => `导入的表：${label}`],
  claim: ['user', label => `没写名字的成绩，归到了「${label}」`],
  cache: ['folder', label => `取自${label}`],
  stats: ['folder', () => '装账本之前的统计'],
  left: ['network', label => `${label} 不再返回的成绩，本机留着`],
};

const percent = ach => ach.toFixed(4) + '%';

// Only what gets better is shown as a change.
function changeOf({ before, after }) {
  const was = before || { ach: 0, dx: 0, combo: 0, sync: 0 };
  const badge = (names, a, b) => a === b || !names[b] ? '' : `<span class="combo-tag">${names[a] ? names[a] + ' → ' : ''}${names[b]}</span>`;
  return (after.ach > was.ach ? `${before ? `<s>${percent(was.ach)}</s> → ` : ''}<b>${percent(after.ach)}</b>` : `<span>${percent(after.ach)}</span>`) +
    badge(COMBO, was.combo, after.combo) + badge(SYNC, was.sync, after.sync) + (before && after.dx > was.dx ? `<span class="combo-tag">DX +${after.dx - was.dx}</span>` : '');
}

function resultOf({ score, best }) {
  const marks = [COMBO[score.combo], SYNC[score.sync]].filter(Boolean).map(mark => `<span class="combo-tag">${mark}</span>`).join('');
  return `${best ? `<b>${percent(score.ach)}</b>` : `<span>${percent(score.ach)}</span>`}${marks}<span class="desk-dx">DX ${score.dx}</span>`;
}

const levelTag = (music, level) => `<span class="lv-tag l${music >= 100000 ? 5 : level}">${levelName(music, level)}</span>`;

function renderScores() {
  const side = document.querySelector('.desk-side'), main = $('deskMain');
  side.hidden = !D || !D.card;
  if (!D) { main.innerHTML = '<div class="ngo-skeleton"></div>'.repeat(6); return; }
  for (const id of ['btnScoreImport', 'btnScoreExport']) $(id).disabled = !D.card || !L.ready;
  if (!D.card) {
    main.innerHTML = '<div class="ngo-empty desk-empty"><img src="kit/img/user.png" alt=""><div>成绩记在卡名下，卡包里还没有卡。</div><button class="ngo-btn primary">去加一张</button></div>';
    main.querySelector('button').onclick = () => switchTab('settings');
    return;
  }

  const cloud = D.clouds.find(c => c.current), count = state => D.waiting.filter(w => w.state === state).length;
  $('deskCard').textContent = D.card;
  paintRating($('deskRating'), D.rating);
  $('deskRatingNote').textContent = D.ratingAt ? `${when(D.ratingAt)} ${D.ratingOffline ? '离线时算的' : '登录时的'}` : '还没登录过，不知道 Rating';
  const facts = [['这台电脑', `打过 ${D.plays} 局${D.offlinePlays ? `，离线 ${D.offlinePlays} 局` : ''}`],
    ...D.clouds.filter(c => !c.current).map(c => [c.server, `${c.charts} 张，${when(c.at)}`])];
  $('deskFacts').innerHTML = facts.map(([name, value]) => `<dt>${esc(name)}</dt><dd>${esc(value)}</dd>`).join('');
  for (const id in SCORE_SWITCHES) $(id).checked = D[SCORE_SWITCHES[id]];

  const next = count('next'), sent = count('sent');
  const word = !cloud ? '还没登录过这台服务器' : next ? `${next} 条等下次登录补传` : sent ? `${sent} 条已上传，等核对` : count('off') ? '补传关着' : '没有要补传的';
  const shore = (icon, name, charts, note) => `<div class="shore"><img src="kit/img/${icon}.png" alt=""><div><b>${charts}</b><span>${esc(name)}</span><small>${esc(note)}</small></div></div>`;
  const parts = [`<div class="bridge">${shore('thispc', '这台电脑', D.charts, '张谱面')}
    <div class="cable${next && D.carryOver ? ' moving' : cloud ? '' : ' cut'}"><span>${word}</span><i></i></div>
    ${cloud ? shore('network', cloud.server, cloud.charts, `张谱面，${when(cloud.at)}`) : shore('network', D.server, '—', '联网登录一次就知道')}</div>`];

  if (D.waiting.length) parts.push('<div class="desk-rows">' + D.waiting.map((w, i) => {
    const [text, tone] = WAITING[w.state];
    return `<div class="desk-row">${levelTag(w.musicId, w.level)}
      <div class="row-info"><div class="row-title">${esc(w.title)}</div><div class="row-meta">${esc([when(w.at), w.cloudKnown ? w.before ? '' : '服务器上还没有' : '还没和服务器核对'].filter(Boolean).join(' · '))}</div></div>
      <div class="desk-change">${changeOf(w)}</div><span class="ngo-tag ${tone}">${text}</span>
      ${w.canDisown ? `<button class="ngo-btn text" data-disown="${i}">不是我打的</button>` : ''}</div>`;
  }).join('') + '</div>');

  if (D.unclaimed) parts.push(`<div class="desk-note"><img src="kit/img/user.png" alt=""><span class="grow">有 ${D.unclaimed} 张谱面的好成绩没写是谁打的，来自游客局或以前的统计。</span>
    <button class="ngo-btn primary" id="btnClaim">是我打的</button></div>`);
  if (D.unreadable) parts.push(`<div class="desk-note bad"><img src="kit/img/warning.png" alt=""><span class="grow">账本里有 ${D.unreadable} 处读不出来，其余照常用。</span></div>`);

  if (D.recent.length) parts.push(`<div class="sec-label">最近打的<small>绿色是这张谱面的最好成绩</small></div><div class="desk-rows">` + D.recent.map(p => `
    <div class="desk-row">${levelTag(p.musicId, p.level)}
      <div class="row-info"><div class="row-title">${esc(p.title)}</div><div class="row-meta">${esc(`${when(p.at)} · ${p.place}`)}</div></div>
      <div class="desk-change">${resultOf(p)}</div></div>`).join('') + '</div>');

  if (D.batches.length) parts.push('<div class="sec-label">并进来的</div><div class="desk-rows">' + D.batches.map((b, i) => {
    const [icon, text] = BATCHES[b.kind];
    return `<div class="desk-row"><img src="kit/img/${icon}.png" alt=""><div class="row-info"><div class="row-title">${esc(text(b.label))}</div><div class="row-meta">${b.charts} 张谱面 · ${when(b.at)}</div></div>
      <button class="ngo-btn" data-undo="${i}">撤销</button></div>`;
  }).join('') + '</div>');
  if (D.notMine.length) parts.push('<div class="sec-label">不是我打的</div><div class="desk-rows">' + D.notMine.map((n, i) =>
    `<div class="desk-row">${levelTag(n.musicId, n.level)}<div class="row-info"><div class="row-title">${esc(n.title)}</div></div><button class="ngo-btn" data-own="${i}">恢复</button></div>`).join('') + '</div>');

  main.innerHTML = parts.join('');
  for (const b of $$('[data-disown]', main)) b.onclick = () => { const w = D.waiting[b.dataset.disown]; api.scoresNotMine(w.musicId, w.level, true); };
  for (const b of $$('[data-own]', main)) b.onclick = () => { const n = D.notMine[b.dataset.own]; api.scoresNotMine(n.musicId, n.level, false); };
  for (const b of $$('[data-undo]', main)) b.onclick = () => {
    const batch = D.batches[b.dataset.undo];
    confirmBox(`撤销「${BATCHES[batch.kind][1](batch.label)}」？这 ${batch.charts} 张谱面不再算进最好成绩。`, () => api.scoresUndo(batch.file), '撤销');
  };
  if (D.unclaimed) $('btnClaim').onclick = () => api.scoresClaim();
}

const SCORE_SWITCHES = { scAutoSave: 'autoSave', scCarryOver: 'carryOver', scOffline: 'offlineScores' };
for (const [id, key] of [['scAutoSave', 'scoreAutoSave'], ['scCarryOver', 'scoreCarryOver'], ['scOffline', 'offlineScores']])
  $(id).onchange = () => savePlay({ [key]: $(id).checked });
$('btnScoreFolder').onclick = () => api.scoresFolder();
$('btnScoreImport').onclick = () => api.scoresImport();
$('btnScoreExport').onclick = async () => {
  $('btnScoreExport').disabled = true;
  await api.scoresExport().finally(() => { $('btnScoreExport').disabled = false; });
};
