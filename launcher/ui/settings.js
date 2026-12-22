// 设置. A control shows what the launcher has stored; after a change it shows what the launcher answered.
let P = null;                        // play settings and cards
let account = null, accountEdited = false;
const revealed = new Set();          // cards whose number the player asked to see

async function showSettings() {
  renderSettings();
  const [play, pad] = await Promise.all([api.sinmodConfigGet(), api.controllerGet(), loadAccount()]);
  P = play;
  fillPlay();
  $('sSingle').checked = pad.singlePlayer;
}

// ---------------------------------------------------------------- what comes with every state: screen, sound, channels, plugins
function renderSettings() {
  const s = S.settings;
  fillSelect($('sMon'), [['auto', '自动（优先竖屏）'],
    ...S.displays.map(d => [String(d.n), `屏幕 ${d.n} · ${d.w}×${d.h}${d.hz ? ` ${d.hz} Hz` : ''}${d.primary ? ' · 主屏' : ''}`]),
    ...(s.monitor === 'missing' ? [['missing', '选过的那块没接上']] : [])], s.monitor);
  fillSelect($('sWin'), [['fill', '竖屏直出（推荐）'], ['window', '无边框窗口'], ['keep', '由游戏自己输出'],
    ...(s.window === 'custom' ? [['custom', '自定义（ame.json）']] : [])], s.window);
  $('sWinNote').textContent = s.windowNote;
  $('smSyncPortal').disabled = !s.early;
  $('sEarlyNote').textContent = s.early ? '声画更跟手，掉帧时更容易看出来。' : '只有竖屏直出时有用。';
  $('sExclusive').checked = s.exclusive;
  $('sSoundNote').textContent = s.soundNote + '。';
  $('sBoost').checked = s.boost;
  renderChannels();
  renderPlugins();
}

async function saveSettings(patch) {
  if (document.activeElement.tagName === 'SELECT') document.activeElement.blur();   // it is closed now
  try {
    await api.settingsSet(patch);
    if (S.running) showToast('已保存，下次启动游戏生效。');
  } catch (error) { showToast('没有保存：' + error.message); }
  renderSettings();
}

// ---------------------------------------------------------------- play
const PLAY_SWITCHES = {
  smUnlockAll: 'unlockAll', smInifTicket: 'inifTicket', smInfFreedom: 'infiniteFreedom', smShowDecimal: 'showDecimal', smSyncPortal: 'syncPortal',
  smStatusHudStart: 'statusHudStart', smTimingDisplay: 'timingDisplay', smCenterReticle: 'centerReticle', smDisableMask: 'disableMask',
};
// A running game takes these over by itself as soon as no song is playing.
const LIVE = ['statusHudStart', 'timingDisplay', 'centerReticle', 'disableMask'];

function fillPlay() {
  for (const id in PLAY_SWITCHES) $(id).checked = P[PLAY_SWITCHES[id]];
  if (document.activeElement !== $('smTouchOffsetMs')) $('smTouchOffsetMs').value = P.touchOffsetMs;
  for (const row of $$('[data-hud]')) {
    row.classList.toggle('off', !P.hudOn);
    row.querySelector('input').disabled = !P.hudOn;
  }
  $('hudOffNote').hidden = P.hudOn;
  $('alwaysNote').textContent = P.always;
  renderWallet();
}

async function savePlay(patch) {
  try {
    P = await api.sinmodConfigSet(patch);
    if (S.running) showToast(Object.keys(patch).every(key => LIVE.includes(key)) ? '已保存，回到菜单后生效。' : '已保存，下次启动游戏生效。');
  } catch (error) {
    showToast('没有保存：' + error.message);
    P = await api.sinmodConfigGet();
    refreshScores();
  }
  if (tab === 'settings') fillPlay();
}

// ---------------------------------------------------------------- channel and account
async function loadAccount() {
  const next = await api.accountGet();
  // What the player is typing stays, unless it was typed for another channel.
  if (account && account.channel !== next.channel) accountEdited = false;
  account = next;
  if (!accountEdited) for (const [id, value] of [['sServerIn', account.server], ['sAimeDb', account.aimeDb], ['sKey', account.keychip]]) $(id).value = value;
  noteAccount();
}

function noteAccount() {
  $('sChannel').textContent = account.channel || '联网的主渠道';
  $('sSaveAcc').disabled = !accountEdited;
  $('sAccNote').textContent = accountEdited ? '改了还没保存' : account.keychipShared ? 'Keychip 用的是主渠道的' : '';
}

async function saveAccount() {
  const r = await api.accountSet({ server: $('sServerIn').value.trim(), aimeDb: $('sAimeDb').value.trim(), keychip: $('sKey').value.trim() });
  showToast(r.ok ? '已保存。' : r.error);
  if (!r.ok) return;
  accountEdited = false;
  await loadAccount();
}

function renderChannels() {
  const rows = S.profiles.items.filter(c => c.custom).map(c => {
    const active = c.id === S.profiles.activeId, row = document.createElement('div');
    row.className = 'wallet-row' + (active ? ' cur' : '');
    row.innerHTML = `<div class="wallet-info"><b>${esc(c.name)}</b></div><button class="ngo-btn"${active || S.running ? ' disabled' : ''}>${active ? '使用中' : '切换'}</button>
      <button class="ngo-btn danger"${S.running ? ' disabled' : ''}>删</button>`;
    const [use, remove] = row.querySelectorAll('button');
    use.onclick = () => changeChannel(api.profileSelect(c.id));
    remove.onclick = () => confirmBox(`删除渠道「${c.name}」？${active ? '会切回主渠道。' : ''}打过的成绩都还在。`, () => changeChannel(api.profileDelete(c.id)), '删除');
    return row;
  });
  $('channelList').replaceChildren(...rows);
}

async function changeChannel(answer) {
  const r = await answer;
  if (r.ok) await loadAccount(); else showToast(r.error);
  return r.ok;
}

async function addChannel() {
  const name = $('pName').value.trim();
  if (!await changeChannel(api.profileSave({ name, server: $('pServer').value.trim(), aimeDb: $('pAimeDb').value.trim(), keychip: $('pKey').value.trim() }))) return;
  for (const id of ['pName', 'pServer', 'pAimeDb', 'pKey']) $(id).value = '';
  showToast(`已添加「${name}」，现在用的就是它。`);
}

// ---------------------------------------------------------------- cards
function renderWallet() {
  if (!P.cards.length) { $('aimeWalletList').innerHTML = '<div class="muted">还没有卡，下面加一张。</div>'; return; }
  $('aimeWalletList').replaceChildren(...P.cards.map(card => {
    const row = document.createElement('div'), four = card.code.match(/.{4}/g), shown = revealed.has(card.code);
    row.className = 'wallet-row' + (card.active ? ' cur' : '');
    row.innerHTML = `<div class="wallet-info"><b>${esc(card.name)}</b><button class="wallet-code" title="${shown ? '遮住卡号' : '看完整卡号'}">${four.map((part, i) => shown || i === 0 || i === 4 ? part : '····').join(' ')}</button></div>
      <button class="ngo-btn"${card.active ? ' disabled' : ''}>${card.active ? '使用中' : '切换'}</button><button class="ngo-btn danger">删</button>`;
    const [number, use, remove] = row.querySelectorAll('button');
    number.onclick = () => { if (!revealed.delete(card.code)) revealed.add(card.code); renderWallet(); };
    use.onclick = () => changeWallet(api.cardUse(card.code));
    remove.onclick = () => confirmBox(`从卡包里删掉「${card.name}」？服务器上的存档还在，要再用得自己记住卡号。`, () => changeWallet(api.cardDelete(card.code)), '删除');
    return row;
  }));
}

async function changeWallet(answer) {
  const r = await answer;
  P = await api.sinmodConfigGet();
  renderWallet();
  if (S.running) showToast('已保存。游戏回到菜单后，刷卡就用现在这张。');
  return r;
}

async function addCard() {
  const r = await api.cardAdd({ name: $('aimeNewName').value.trim(), code: $('aimeNewCode').value.trim() });
  if (!r.ok) { showToast(r.error); return; }
  await changeWallet(r);
  $('aimeNewName').value = $('aimeNewCode').value = '';
  showToast(r.known ? `这张卡已经在卡包里，现在用的是「${r.name}」。` : `加好了，现在用的是「${r.name}」。`);
}

// ---------------------------------------------------------------- plugins
const PLUGIN_TAGS = { on: 'ok', bad: 'bad', wait: 'warn' };

function renderPlugins() {
  if (!S.plugins.length) { $('pluginlist').innerHTML = '<div class="muted">还没有插件。</div>'; return; }
  $('pluginlist').replaceChildren(...S.plugins.map(p => {
    const row = document.createElement('div'), locked = !p.hot && S.running;
    row.className = 'compact-row plugin' + (p.enabled || !p.id ? '' : ' off');
    row.innerHTML = `<div class="grow"><div class="cr-title">${esc(p.name)}<small>${esc(p.version)}</small></div>${p.description ? `<small class="plugin-about" title="${esc(p.description)}">${esc(p.description)}</small>` : ''}</div>
      ${p.note ? `<span class="ngo-tag ${PLUGIN_TAGS[p.state] || ''}">${esc(p.note)}</span>` : ''}
      ${p.id ? `<input type="checkbox" class="ngo-switch" aria-label="启用 ${esc(p.name)}"${p.enabled ? ' checked' : ''}${locked ? ' disabled title="退出游戏后才能改"' : ''}>` : ''}`;
    const box = row.querySelector('input');
    if (box) box.onchange = async () => {
      box.disabled = true;
      const r = await api.pluginToggle(p.id, box.checked).catch(error => ({ message: '没有保存：' + error.message }));
      showToast(r.message);
      await showSettings();   // a refused switch goes back, and AmeHud has switches of its own on this page
    };
    return row;
  }));
}

// ---------------------------------------------------------------- buttons
for (const id in PLAY_SWITCHES) $(id).onchange = () => savePlay({ [PLAY_SWITCHES[id]]: $(id).checked });
$('smTouchOffsetMs').onchange = () => { $('smTouchOffsetMs').blur(); savePlay({ touchOffsetMs: Number($('smTouchOffsetMs').value) || 0 }); };

$('sMon').onchange = () => saveSettings({ monitor: $('sMon').value });
$('sWin').onchange = () => saveSettings({ window: $('sWin').value });
$('sExclusive').onchange = () => saveSettings({ exclusive: $('sExclusive').checked });
$('sBoost').onchange = () => saveSettings({ boost: $('sBoost').checked });
$('sSingle').onchange = async () => {
  await saveController('singlePlayer', $('sSingle').checked);
  $('sSingle').checked = C.singlePlayer;
};
$('sFlashMon').onclick = () => api.flashDisplay($('sMon').value);
$('sResetDisp').onclick = () => api.resetDisplay();

for (const id of ['sServerIn', 'sAimeDb', 'sKey']) $(id).oninput = () => { accountEdited = true; noteAccount(); };
$('sSaveAcc').onclick = saveAccount;
$('pAdd').onclick = addChannel;
$('btnAimeRand').onclick = async () => { $('aimeNewCode').value = await api.randomCard(); };
$('btnAimeAdd').onclick = addCard;

$('btnAddMod').onclick = () => api.modAdd();
$('btnCopyPluginSdk').onclick = async () => copyText((await api.pluginSdkProtocol()).text, '已复制插件协议。');
$('btnQuickDiag').onclick = async () => {
  $('btnQuickDiag').disabled = true;
  showToast('正在检查…', [], true);
  await api.expertDiagnose().finally(() => { $('btnQuickDiag').disabled = false; });
};
$('btnReport').onclick = () => api.report();
$('btnSwitchDir').onclick = () => api.pick('dir');
$('btnImportFiles').onclick = () => api.pick('other');
$('btnOpenAgent').onclick = openAgents;
$('btnLogs').onclick = () => api.openFolder('logs');
