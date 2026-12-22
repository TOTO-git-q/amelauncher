// 手台: what the controller sends, drawn on the disc, and its settings.
const ZONES = [['A', 8], ['B', 8], ['C', 2], ['D', 8], ['E', 8]].flatMap(([ring, n]) => Array.from({ length: n }, (_, i) => ring + (i + 1)));

// ---------------------------------------------------------------- the disc, drawn after the real panel
{
  const at = (r, deg) => [r * Math.sin(deg * Math.PI / 180), -r * Math.cos(deg * Math.PI / 180)];
  const arc = (r, from, to) => {
    const steps = Math.max(2, Math.ceil(Math.abs(to - from) / 3));
    return Array.from({ length: steps + 1 }, (_, i) => at(r, from + (to - from) * i / steps));
  };
  const shapes = {
    A: (d) => [...arc(0.985, d + 7.6, d + 37.4), at(0.79, d + 36), at(0.64, d + 31), ...arc(0.62, d + 29, d + 16), at(0.64, d + 14), at(0.79, d + 9)],
    B: (d) => [...arc(0.60, d + 10.5, d + 34.5), at(0.445, d + 35.5), ...arc(0.29, d + 40.5, d + 4.5), at(0.445, d + 9.5)],
    C: (d) => d === 0 ? [...arc(0.265, 2, 178), at(0.012, 90)] : [...arc(0.265, 182, 358), at(0.012, 270)],
    D: (d) => [...arc(0.985, d - 6.7, d + 6.7), at(0.79, d + 7.3), at(0.76, d), at(0.79, d - 7.3)],
    E: (d) => [at(0.46, d), at(0.595, d + 12), at(0.73, d), at(0.595, d - 12)],
  };
  const centre = points => [0, 1].map(axis => points.reduce((sum, p) => sum + p[axis], 0) / points.length);
  const part = (cls, attribute, points, [x, y], label, drop) =>
    `<g class="${cls}" ${attribute}><polygon points="${points.map(p => p.map(v => v.toFixed(3)).join(',')).join(' ')}"/><text x="${x.toFixed(3)}" y="${(y + drop).toFixed(3)}">${label}</text></g>`;
  $('disc').innerHTML = '<circle class="rim" cx="0" cy="0" r="1.02"/>' +
    ZONES.map(name => { const points = shapes[name[0]](45 * (name[1] - 1)); return part('zone', `data-zone="${name}"`, points, centre(points), name, 0.022); }).join('') +
    [1, 2, 3, 4, 5, 6, 7, 8].map(n => {
      const middle = 45 * n - 22.5;
      return part('btn', `data-button="${n}"`, [...arc(1.2, middle - 14, middle + 14), ...arc(1.045, middle + 14, middle - 14)], at(1.123, middle), n, 0.025);
    }).join('');
}

// ---------------------------------------------------------------- live test
let pressed = { buttons: [], zones: [], sys: [] }, testing = false, answers = true;

function startTest() {
  if (testing || S.running) return;   // the game has the controller while it runs
  testing = true;
  api.hidStart();
}

function stopTest() {
  if (!testing) return;
  testing = false;
  api.hidStop();
  pressed = { buttons: [], zones: [], sys: [] };
  paintInput();
}

function takeInput({ buttons, zones, sys }) {
  if (!testing) return;
  const now = { buttons, zones: zones.map(i => ZONES[i]), sys };
  if (answers) {
    for (const n of now.buttons) if (!pressed.buttons.includes(n)) tone({ type: 'triangle', from: 520 + (n - 1) * 42, to: (520 + (n - 1) * 42) * 0.45, volume: 0.14, length: 0.036 });
    for (const z of now.zones) if (!pressed.zones.includes(z))
      tone({ from: { A: 784, B: 880, C: 1046.5, D: 659.25, E: 587.33 }[z[0]] * (1 + (z[1] - 1) * 0.035), volume: 0.09, length: 0.065 });
  }
  pressed = now;
  paintInput();
}

function paintInput() {
  for (const g of $$('#disc .zone')) g.classList.toggle('on', pressed.zones.includes(g.dataset.zone));
  for (const g of $$('#disc .btn')) g.classList.toggle('on', pressed.buttons.includes(Number(g.dataset.button)));
  for (const key of $$('.fk')) key.classList.toggle('on', pressed.sys.includes(key.dataset.k));
  // The last touch stays readable after the finger is gone.
  const names = [...pressed.buttons.map(n => '按键 ' + n), ...pressed.zones, ...pressed.sys.map(k => document.querySelector(`.fk[data-k="${k}"]`).textContent)];
  if (names.length) $('ringMid').textContent = names.join('　');
}

// ---------------------------------------------------------------- the page
let ctlSub = 'test', C = null;

async function showController(which = ctlSub) {
  ctlSub = which;
  $('tabTest').setAttribute('aria-checked', String(which === 'test'));
  $('tabCalib').setAttribute('aria-checked', String(which === 'calib'));
  $('ctlTest').hidden = which !== 'test';
  $('ctlCalib').hidden = which !== 'calib';
  if (which === 'test') startTest(); else stopTest();
  renderController();
  if (which !== 'calib') return;
  C = await api.controllerGet();
  fillController();
  showDriverTool(await api.vendorTool());
  showUsb(await api.usbSuspend());
}

function renderController() {
  if (S.running) stopTest(); else if (ctlSub === 'test') startTest();
  $('cNote').textContent = !S.running ? '' : ctlSub === 'test' ? '游戏开着的时候手台归游戏，退出后再测。' : '改动在下次启动游戏时生效。';
  $('srcs').innerHTML = ['controller', 'touch'].map(k => `<span class="ngo-tag src ${S.checks[k].state}">${esc(S.checks[k].text)}</span>`).join('');
  $('aAudioDev').textContent = S.checks.audio.text;
}

function fillController() {
  $('aJudgeA').value = C.judgeA;
  $('aJudgeB').value = C.judgeB;
  $('aLedOn').checked = C.ledOn;
  $('aFn').replaceChildren(...C.fnKeys.map((action, i) => {
    const label = document.createElement('label');
    label.innerHTML = `<span>FN${i + 1}</span><select class="ngo-select"></select>`;
    const select = label.querySelector('select');
    fillSelect(select, C.fnActions.map(a => [a.id, a.label]), action);
    select.onchange = () => saveController('fn' + (i + 1), select.value);
    return label;
  }));
}

async function saveController(key, value) {
  try {
    await api.controllerSet(key, value);
    if (S.running) showToast('已保存，下次启动游戏生效。');
  } catch (error) { showToast('没有保存：' + error.message); }
  C = await api.controllerGet();
  if (tab === 'controller') fillController();
}

function showDriverTool(tool) {
  $('cToolName').textContent = tool.name || '还没选。它自己的灵敏度、固件这些在那里调。';
  $('cToolRunBadge').hidden = $('cToolClose').hidden = !tool.running;
  $('cTool').hidden = !tool.path || tool.running;
  $('cToolDir').hidden = !tool.path;
}

function showUsb(usb) {
  const saving = usb && (usb.ac !== 0 || usb.dc !== 0);
  $('aUsb').textContent = !usb ? '查不到 USB 省电的状态。' : saving ? 'USB 省电开着，手台可能会断触。' : 'USB 省电已关。';
  $('aUsbFix').hidden = !saving;
}

$('tabTest').onclick = () => showController('test');
$('tabCalib').onclick = () => showController('calib');
$('btnClearTest').onclick = () => { $('ringMid').textContent = '按一下手台的按键或触屏试试'; };
$('btnTestSound').onclick = () => {
  answers = !answers;
  $('btnTestSound').setAttribute('aria-pressed', String(answers));
  $('btnTestSound').classList.toggle('primary', answers);
  $('btnTestSound').textContent = answers ? '按下时出声' : '按下时不出声';
};
for (const [id, key] of [['aJudgeA', 'judgeA'], ['aJudgeB', 'judgeB']]) $(id).onchange = () => saveController(key, Number($(id).value) || 0);
$('aLedOn').onchange = () => saveController('ledOn', $('aLedOn').checked);
$('cTool').onclick = async () => { await api.vendorToolOpen(); showDriverTool(await api.vendorTool()); };
$('cToolClose').onclick = async () => showDriverTool(await api.vendorToolClose());
$('cToolDir').onclick = () => api.vendorToolFolder();
$('cToolPick').onclick = async () => showDriverTool(await api.vendorToolPick());
$('cDriverDrop').onclick = async () => showDriverTool(await api.vendorToolUpdate());
$('aUsbFix').onclick = async () => {
  const r = await api.usbSuspendDisable();
  showToast(r.ok ? 'USB 省电关掉了。' : r.error || '没能关掉，请在电源选项里手动改。');
  showUsb(await api.usbSuspend());
};
$('aUsbBtn').onclick = () => api.openPowerOptions();
$('aSoundBtn').onclick = () => api.openSoundSettings();
