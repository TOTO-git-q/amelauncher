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
        else reply.reject(new Error(data.error || 'RPC failed'));
        return;
      }
      if (data.ch) {
        for (const listener of listeners.get(data.ch) || []) {
          try { listener(data.value); } catch (_) {}
        }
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
        if (files && files.length && webview.postMessageWithAdditionalObjects) {
          webview.postMessageWithAdditionalObjects(message, files);
        } else {
          webview.postMessage(message);
        }
      } catch (error) {
        pending.delete(id);
        reject(error);
      }
    });
  }

  const call = (ch, ...args) => request(ch, args);
  const ngo = {
    state: () => call('state'),
    uiError: msg => call('ui-error', msg),
    drop: (files, hint) => request('drop', hint ? [hint] : [], files ? Array.from(files) : null),
    pick: kind => call('pick', kind),
    setupRun: o => call('setup-run', o),
    setupFinish: o => call('setup-finish', o),
    setupCancel: () => call('setup-cancel'),
    setupSkip: () => call('setup-skip'),
    deernetKeychip: () => call('deernet-keychip'),
    modAdd: () => call('mod-add'),
    pluginToggle: (id, on) => call('plugin-toggle', id, on),
    pluginSdkProtocol: () => call('plugin-sdk-protocol'),
    profileSelect: id => call('profile-select', id),
    profileSave: o => call('profile-save', o),
    networkHeal: () => call('network-heal'),
    killStaleGame: () => call('kill-stale-game'),
    chartDelete: (id, packPath) => call('chart-delete', id, packPath || ''),
    chartAdd: () => call('chart-add'),
    chartOnlineList: o => call('chart-online-list', o),
    chartOnlineThumb: url => call('chart-online-thumb', url),
    chartOnlineImport: o => call('chart-online-import', o),
    accountGet: () => call('account-get'),
    accountSet: o => call('account-set', o),
    randomCard: () => call('random-card'),
    start: () => call('start'),
    stop: () => call('stop'),
    focus: () => call('focus'),
    cardSwipe: () => call('card-swipe'),
    packToggle: (n, on) => call('pack-toggle', n, on),
    packDelete: n => call('pack-delete', n),
    settingsSet: o => call('settings-set', o),
    report: () => call('report'),
    resetDisplay: () => call('reset-display'),
    flashDisplay: m => call('flash-display', m),
    controllerGet: () => call('controller-get'),
    touchSerialStart: port => call('touch-serial-start', port),
    touchSerialStop: () => call('touch-serial-stop'),
    hidStart: () => call('hid-start'),
    hidStop: () => call('hid-stop'),
    vendorTool: kind => call('vendor-tool', kind),
    vendorToolPick: kind => call('vendor-tool-pick', kind),
    vendorToolOpen: kind => call('vendor-tool-open', kind),
    vendorToolClose: kind => call('vendor-tool-close', kind),
    vendorToolUpdate: kind => call('vendor-tool-update', kind),
    vendorToolFolder: kind => call('vendor-tool-folder', kind),
    usbSuspend: () => call('usb-suspend'),
    usbSuspendDisable: () => call('usb-suspend-disable'),
    openPowerOptions: () => call('open-power-options'),
    openSoundSettings: () => call('open-sound-settings'),
    controllerSet: (k, v) => call('controller-set', k, v),
    openFolder: kind => call('open-folder', kind || 'game'),
    openLogs: () => call('open-logs'),
    openDeerNetRegister: () => call('open-deernet-register'),
    jineAction: (id, index) => call('jine-action', id, index),
    sinmodConfigGet: () => call('sinmod-config-get'),
    sinmodConfigSet: patch => call('sinmod-config-set', patch),
    expertDiagnose: () => call('expert-diagnose'),
    mcpAgentsList: () => call('mcp-agents-list'),
    mcpAgentRegister: id => call('mcp-agent-register', id),
    win: w => call('win', w),
    on: (ch, fn) => {
      if (!listeners.has(ch)) listeners.set(ch, []);
      listeners.get(ch).push(fn);
    },
  };

  Object.defineProperty(window, 'ngo', { value: Object.freeze(ngo) });
})();
