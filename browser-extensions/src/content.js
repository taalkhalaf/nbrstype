(() => {
  'use strict';
  const N = globalThis.Nbrs, api = globalThis.browser ?? globalThis.chrome;
  // Registered scripts are injected into existing documents as well; keep one listener set per document.
  if (globalThis.__nbrstypeContent) return;
  globalThis.__nbrstypeContent = true;
  const documentToken = N.protocol.newId();
  let enabled = false, siteAllowed = false, current = null, captured = null;
  function refreshPolicy() {
    api.runtime.sendMessage({ type: 'FieldPolicy' }).then(result => {
      N.protocol.exact(result, ['allowed']); siteAllowed = result.allowed === true; if (!siteAllowed) end();
    }).catch(() => { siteAllowed = false; end(); });
  }
  refreshPolicy();
  api.runtime.onMessage.addListener((message, sender) => {
    if (sender.id === api.runtime.id && message?.type === 'PolicyChanged' && Object.keys(message).length === 1) refreshPolicy();
  });
  api.storage.local.get({ middleEnabled: true }).then(value => { enabled = value.middleEnabled; }).catch(() => { enabled = false; });
  api.storage.onChanged.addListener((changes, area) => {
    if (area === 'local' && changes.middleEnabled) { enabled = changes.middleEnabled.newValue === true; if (!enabled) end(); }
  });
  function end() {
    const old = current; current = null;
    if (!old) return;
    old.observer.disconnect(); clearInterval(old.watchdog);
    old.target.snapshot = null; old.last = null;
    try { old.port.disconnect(); } catch { /* endpoint already closed */ }
  }
  function valid(state) { return current === state && enabled && siteAllowed && state.target.valid(); }
  function revalidate() { if (current && !current.target.editing && !valid(current)) end(); }
  function begin(node) {
    end();
    const target = new N.fields.FieldTarget(node);
    if (!target.focusForGesture()) return;
    const port = api.runtime.connect({ name: 'nbrstype-field-v2' });
    const state = { target, port, sessionId: null, last: null, gestureToken: N.protocol.newId() };
    state.observer = new MutationObserver(records => {
      if (current !== state) return;
      const removedTarget = removed => {
        for (let ancestor = node; ancestor; ancestor = ancestor.parentNode ?? ancestor.host) if (ancestor === removed) return true;
        return false;
      };
      // Reattaching a removed node or toggling password back to text in the same task does not renew a lease.
      if (records.some(record => record.type === 'attributes' && record.target === node &&
          ['type', 'autocomplete', 'readonly', 'disabled'].includes(record.attributeName) ||
          record.type === 'childList' && [...record.removedNodes].some(removedTarget))) { end(); return; }
      revalidate();
    });
    current = state;
    state.observer.observe(document, { subtree: true, childList: true, attributes: true });
    const root = node.getRootNode();
    if (root !== document) state.observer.observe(root, { subtree: true, childList: true, attributes: true });
    state.watchdog = setInterval(revalidate, 200);
    port.onDisconnect.addListener(() => { void globalThis.chrome?.runtime?.lastError; if (current === state) end(); });
    port.onMessage.addListener(message => {
      try {
        if (!message || !N.protocol.uuid(message.requestId)) throw new Error();
        let result;
        if (message.type === 'Check') {
          N.protocol.exact(message, ['type', 'requestId']);
          result = { valid: valid(state) && target.remember() };
        } else if (message.type === 'Bind') {
          N.protocol.exact(message, ['type', 'requestId', 'sessionId']);
          if (!N.protocol.uuid(message.sessionId) || state.sessionId || !valid(state)) throw new Error();
          state.sessionId = message.sessionId; result = { valid: true };
        } else if (message.type === 'Apply') {
          N.protocol.exact(message, ['type', 'requestId', 'edit']);
          const edit = N.protocol.validate(message.edit);
          if (edit.type !== 'Edit' || edit.sessionId !== state.sessionId || !valid(state)) throw new Error();
          const previous = state.last?.edit.sequence ?? 0;
          if (edit.sequence === previous && edit.operation === state.last.edit.operation && edit.text === state.last.edit.text) result = state.last.result;
          else {
            if (edit.sequence !== previous + 1) throw new Error();
            result = target.apply(edit);
            if (result.unknown) { end(); return; }
            state.last = { edit, result };
          }
        } else throw new Error();
        if (current !== state) return;
        port.postMessage({ type: 'Reply', requestId: message.requestId, result });
        if (message.type === 'Apply' && result.success === false) end();
      } catch { if (current === state) end(); }
    });
    port.postMessage({ type: 'Begin', documentToken, gestureToken: state.gestureToken });
  }
  function down(event) {
    if (event.button !== 1) return;
    // Cancelling pointerdown suppresses compatibility mousedown in Chromium/Firefox.
    // Start here and consume a following compatibility event without starting twice.
    if (event.type === 'mousedown' && captured && performance.now() - captured.time < 1000 &&
        event.composedPath().includes(captured.node)) { event.preventDefault(); return; }
    captured = null;
    if (!enabled || !siteAllowed || !event.isTrusted || event.altKey || event.ctrlKey || event.shiftKey || event.metaKey) return;
    const node = N.fields.targetFromPath(event.composedPath());
    if (!node) return;
    event.preventDefault();
    captured = { node, time: performance.now() };
    begin(node);
  }
  document.addEventListener('pointerdown', down, { capture: true, passive: false });
  document.addEventListener('mousedown', down, { capture: true, passive: false });
  document.addEventListener('auxclick', event => {
    if (event.isTrusted && event.button === 1 && captured && performance.now() - captured.time < 2000 &&
        event.composedPath().includes(captured.node)) event.preventDefault();
    captured = null;
  }, { capture: true, passive: false });
  document.addEventListener('focusout', revalidate, true);
  document.addEventListener('focusin', revalidate, true);
  document.addEventListener('selectionchange', () => { if (current && !current.target.editing) { revalidate(); current?.target.remember(); } }, true);
  document.addEventListener('visibilitychange', revalidate, true);
  globalThis.addEventListener('blur', revalidate, true);
  globalThis.addEventListener('pagehide', end, true);
})();
