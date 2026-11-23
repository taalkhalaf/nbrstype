(() => {
  'use strict';
  const N = globalThis.Nbrs, api = globalThis.browser ?? globalThis.chrome;
  const host = 'com.nbrstype.keyboard', scriptId = 'nbrstype-fields';
  let active = null, connecting = false, status = { state: 'disconnected', code: '', checkedAt: null };
  let scriptSync = Promise.resolve();
  const setStatus = (state, code = '') => { status = { state, code, checkedAt: ['verified', 'active', 'checked'].includes(state) ? Date.now() : status.checkedAt }; };
  function stop() { active?.session?.stop('FieldInvalid'); }
  function queueScripts() { scriptSync = scriptSync.then(syncScripts, syncScripts).catch(() => setStatus('disconnected', 'SitePermission')); }
  async function syncScripts() {
    const permissions = await api.permissions.getAll();
    const matches = (permissions.origins ?? []).filter(origin => /^https?:\/\//.test(origin));
    const registered = await api.scripting.getRegisteredContentScripts({ ids: [scriptId] });
    if (registered.length) await api.scripting.unregisterContentScripts({ ids: [scriptId] });
    const js = ['content.js'];
    if (matches.length) await api.scripting.registerContentScripts([{ id: scriptId, js, matches, allFrames: true, runAt: 'document_start', persistAcrossSessions: true }]);
    for (const tab of await api.tabs.query({})) {
      // API enforces granted host permissions separately for each frame.
      if (matches.length) try { await api.scripting.executeScript({ target: { tabId: tab.id, allFrames: true }, files: js }); } catch { /* protected or not granted */ }
      try { await api.tabs.sendMessage(tab.id, { type: 'PolicyChanged' }); } catch { /* no content endpoint */ }
    }
  }
  api.runtime.onInstalled.addListener(queueScripts);
  api.runtime.onStartup.addListener(queueScripts);
  api.permissions.onAdded.addListener(queueScripts);
  api.permissions.onRemoved.addListener(() => { stop(); queueScripts(); });
  api.storage.onChanged.addListener((changes, area) => { if (area === 'local' && changes.middleEnabled?.newValue === false) stop(); });
  api.tabs.onActivated.addListener(info => { if (active && info.tabId !== active.sender.tab.id) stop(); });
  api.tabs.onRemoved.addListener(tabId => { if (active?.sender.tab.id === tabId) stop(); });
  api.tabs.onUpdated.addListener((tabId, change) => { if (active?.sender.tab.id === tabId && (change.status === 'loading' || change.url)) stop(); });
  api.windows.onFocusChanged.addListener(id => { if (active && id !== active.sender.tab.windowId) stop(); });
  api.runtime.onConnect.addListener(port => {
    const sender = port.sender;
    if (port.name !== 'nbrstype-field-v2' || sender?.id !== api.runtime.id || !sender.tab ||
        !Number.isInteger(sender.frameId) || sender.documentLifecycle && sender.documentLifecycle !== 'active' ||
        !/^https?:\/\//.test(sender.url ?? '')) { port.disconnect(); return; }
    let started = false, disconnected = false;
    const pending = new Map();
    const request = (type, extra = {}) => new Promise((resolve, reject) => {
      if (disconnected) { reject(new Error('FieldInvalid')); return; }
      const requestId = crypto.randomUUID();
      const timer = setTimeout(() => { pending.delete(requestId); reject(new Error('FieldInvalid')); }, 1200);
      pending.set(requestId, { resolve, reject, timer });
      try { port.postMessage({ type, requestId, ...extra }); } catch { clearTimeout(timer); pending.delete(requestId); reject(new Error('FieldInvalid')); }
    });
    const contextValid = async () => {
      if (disconnected || active?.port !== port) return false;
      const setting = await api.storage.local.get({ middleEnabled: true });
      const [tab, window] = await Promise.all([api.tabs.get(sender.tab.id), api.windows.get(sender.tab.windowId)]);
      if (!setting.middleEnabled || !tab.active || !window.focused || tab.windowId !== sender.tab.windowId ||
          !await api.permissions.contains({ origins: [new URL(sender.url).protocol + '//' + new URL(sender.url).hostname + '/*'] })) return false;
      const reply = await request('Check');
      N.protocol.exact(reply, ['valid']);
      return reply.valid === true && !disconnected && active?.port === port;
    };
    port.onDisconnect.addListener(() => {
      void globalThis.chrome?.runtime?.lastError;
      disconnected = true;
      for (const entry of pending.values()) { clearTimeout(entry.timer); entry.reject(new Error('FieldInvalid')); }
      pending.clear();
      if (active?.port === port) active.session.stop('FieldInvalid');
    });
    port.onMessage.addListener(message => {
      try {
        if (message?.type === 'Reply') {
          N.protocol.exact(message, ['type', 'requestId', 'result']);
          const entry = pending.get(message.requestId);
          if (!entry) throw new Error();
          clearTimeout(entry.timer); pending.delete(message.requestId); entry.resolve(message.result); return;
        }
        N.protocol.exact(message, ['type', 'documentToken', 'gestureToken']);
        if (message.type !== 'Begin' || started || !N.protocol.uuid(message.documentToken) || !N.protocol.uuid(message.gestureToken) || active || connecting) throw new Error();
        started = true;
        const session = new N.NativeSession({
          connect: () => api.runtime.connectNative(host), check: contextValid,
          bind: async sessionId => { const result = await request('Bind', { sessionId }); N.protocol.exact(result, ['valid']); return result.valid === true; },
          edit: async edit => {
            if (!await contextValid()) return { success: false, code: 'FieldInvalid' };
            return request('Apply', { edit });
          }, status: setStatus,
          ended: () => { if (active?.port === port) active = null; try { port.disconnect(); } catch { /* closed */ } }
        });
        active = { port, session, sender, documentToken: message.documentToken };
        // Verify the live content endpoint before launching a native process.
        contextValid().then(valid => valid ? session.start() : session.stop('FieldInvalid')).catch(() => session.stop('FieldInvalid'));
      } catch { port.disconnect(); }
    });
  });
  // UI messages come only from our popup/options documents, never a webpage/content script.
  api.runtime.onMessage.addListener((message, sender, respond) => {
    if (message?.type === 'FieldPolicy' && Object.keys(message).length === 1 && sender.id === api.runtime.id && sender.tab && /^https?:\/\//.test(sender.url ?? '')) {
      const url = new URL(sender.url);
      api.permissions.contains({ origins: [url.protocol + '//' + url.hostname + '/*'] })
        .then(allowed => respond({ allowed })).catch(() => respond({ allowed: false }));
      return true;
    }
    if (sender.id !== api.runtime.id || sender.url?.split('?')[0] !== api.runtime.getURL('ui/popup.html')) return false;
    if (message?.type === 'Status' && Object.keys(message).length === 1) { respond({ ...status, active: !!active }); return false; }
    if (message?.type === 'CheckConnection' && Object.keys(message).length === 1) {
      if (active || connecting) { respond({ ...status, active: !!active }); return false; }
      connecting = true;
      const session = new N.NativeSession({ connect: () => api.runtime.connectNative(host), status: setStatus });
      session.start(true).then(() => respond({ ...status, active: false })).finally(() => { connecting = false; });
      return true;
    }
    return false;
  });
})();
