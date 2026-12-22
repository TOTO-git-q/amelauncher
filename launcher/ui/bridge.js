// The page's only way to the launcher. Every channel here has a case in MainForm.DispatchRpc, and every
// channel the launcher pushes has an api.on in the page; tests/UiContractChecks.py compares all three.
(() => {
  if (window !== window.top) return;
  const webview = window.chrome && window.chrome.webview;
  const pending = new Map();
  const listeners = new Map();
  let sequence = 0;

  if (webview) {
    webview.addEventListener('message', ({ data }) => {
      if (!data) return;
      if (Object.prototype.hasOwnProperty.call(data, 'id')) {
        const reply = pending.get(data.id);
        if (!reply) return;
        pending.delete(data.id);
        if (data.ok) reply.resolve(data.value);
        else reply.reject(new Error(data.error || '没有完成'));
        return;
      }
      for (const listener of listeners.get(data.ch) || []) {
        try { listener(data.value); }
        catch (error) { call('ui-error', `${data.ch}: ${error.stack || error}`); }
      }
    });
  }

  function request(ch, args, files) {
    if (!webview) return Promise.resolve(null);
    return new Promise((resolve, reject) => {
      const id = ++sequence;
      pending.set(id, { resolve, reject });
      try {
        const message = { id, ch, args };
        if (files && files.length) webview.postMessageWithAdditionalObjects(message, files);
        else webview.postMessage(message);
      } catch (error) {
        pending.delete(id);
        reject(error);
      }
    });
  }

  const call = (ch, ...args) => request(ch, args);
  const ngo = {
    // window, messages
    state: () => call('state'),
    uiError: text => call('ui-error', text),
    jineAction: (id, index) => call('jine-action', id, index),
    win: what => call('win', what),
    openFolder: kind => call('open-folder', kind || 'game'),
    pick: kind => call('pick', kind),
    drop: (files, hint) => request('drop', hint ? [hint] : [], files ? Array.from(files) : null),

    // first start
    setupRun: () => call('setup-run'),
    setupCancel: () => call('setup-cancel'),
    setupFinish: account => call('setup-finish', account),

    // the game
    start: () => call('start'),
    stop: () => call('stop'),
    focus: () => call('focus'),
    cardSwipe: () => call('card-swipe'),
    killStaleGame: () => call('kill-stale-game'),
    report: () => call('report'),
    expertDiagnose: () => call('expert-diagnose'),

    // channels, account, cards
    profileSelect: id => call('profile-select', id),
    profileSave: channel => call('profile-save', channel),
    profileDelete: id => call('profile-delete', id),
    networkHeal: () => call('network-heal'),
    accountGet: () => call('account-get'),
    accountSet: account => call('account-set', account),
    randomCard: () => call('random-card'),
    cardAdd: card => call('card-add', card),
    cardUse: code => call('card-use', code),
    cardDelete: code => call('card-delete', code),

    // songs
    chartAdd: () => call('chart-add'),
    chartDelete: id => call('chart-delete', id),
    packToggle: (name, on) => call('pack-toggle', name, on),
    chartOnlineList: query => call('chart-online-list', query),
    chartOnlineThumb: url => call('chart-online-thumb', url),
    chartOnlineImport: song => call('chart-online-import', song),

    // scores
    scores: () => call('scores'),
    scoresFolder: () => call('scores-folder'),
    scoresExport: () => call('scores-export'),
    scoresImport: () => call('scores-import'),
    scoresClaim: () => call('scores-claim'),
    scoresUndo: file => call('scores-undo', file),
    scoresNotMine: (music, level, on) => call('scores-not-mine', music, level, on),

    // controller
    controllerGet: () => call('controller-get'),
    controllerSet: (key, value) => call('controller-set', key, value),
    hidStart: () => call('hid-start'),
    hidStop: () => call('hid-stop'),
    vendorTool: () => call('vendor-tool'),
    vendorToolPick: () => call('vendor-tool-pick'),
    vendorToolOpen: () => call('vendor-tool-open'),
    vendorToolClose: () => call('vendor-tool-close'),
    vendorToolUpdate: () => call('vendor-tool-update'),
    vendorToolFolder: () => call('vendor-tool-folder'),
    usbSuspend: () => call('usb-suspend'),
    usbSuspendDisable: () => call('usb-suspend-disable'),
    openPowerOptions: () => call('open-power-options'),
    openSoundSettings: () => call('open-sound-settings'),

    // settings, plugins
    settingsSet: patch => call('settings-set', patch),
    flashDisplay: screen => call('flash-display', screen),
    resetDisplay: () => call('reset-display'),
    sinmodConfigGet: () => call('sinmod-config-get'),
    sinmodConfigSet: patch => call('sinmod-config-set', patch),
    modAdd: () => call('mod-add'),
    pluginToggle: (id, on) => call('plugin-toggle', id, on),
    pluginSdkProtocol: () => call('plugin-sdk-protocol'),
    mcpAgentsList: () => call('mcp-agents-list'),
    mcpAgentRegister: id => call('mcp-agent-register', id),

    on: (ch, fn) => {
      if (!listeners.has(ch)) listeners.set(ch, []);
      listeners.get(ch).push(fn);
    },
  };

  Object.defineProperty(window, 'ngo', { value: Object.freeze(ngo) });
})();
