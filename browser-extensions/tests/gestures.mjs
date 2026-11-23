import { readFileSync } from 'node:fs';
import path from 'node:path';
import { root } from '../scripts/identity.mjs';
export async function gestureTests({ evaluate, inject, click, wait, escape }) {
  await evaluate(() => {
    globalThis.qaPorts = []; globalThis.qaPointer = [];
    const event = () => ({ listeners: [], addListener(fn) { this.listeners.push(fn); }, emit(...args) { for (const fn of this.listeners) fn(...args); } });
    globalThis.browser = {
      storage: { local: { get: async () => ({ middleEnabled: true }) }, onChanged: event() },
      runtime: { id: 'qa-own-extension', onMessage: event(), sendMessage: async () => ({ allowed: true }), connect() {
        const port = { onMessage: event(), onDisconnect: event(), messages: [], closed: false,
          postMessage(message) { this.messages.push(message); }, disconnect() { if (!this.closed) { this.closed = true; this.onDisconnect.emit(); } } };
        qaPorts.push(port); return port;
      } }
    };
    for (const type of ['pointerdown', 'mousedown', 'auxclick']) document.addEventListener(type, event => qaPointer.push({ type, target: event.target.id, prevented: event.defaultPrevented }));
  });
  await inject(readFileSync(path.join(root, 'src/content.js'), 'utf8'));
  await wait(150);
  await click('#multiline', 1);
  await wait(100);
  const first = await evaluate(() => ({ count: qaPorts.length, begins: qaPorts[0]?.messages.filter(m => m.type === 'Begin').length, pointer: qaPointer.filter(m => m.target === 'multiline') }));
  if (first.count !== 1 || first.begins !== 1 || !first.pointer.some(event => event.type === 'pointerdown' && event.prevented)) throw new Error('Trusted pointerdown must start exactly one field session');
  const tests = ['trusted middle pointerdown starts exactly one session and prevents autoscroll'];
  const duplicate = await evaluate(() => {
    const port = qaPorts[0], sessionId = '99999999-9999-4999-8999-999999999999';
    port.onMessage.emit({ type: 'Bind', requestId: Nbrs.protocol.newId(), sessionId });
    const edit = { version: 2, type: 'Edit', sessionId, sequence: 1, operation: 'InsertText', text: 'عربي 😀' };
    for (let i = 0; i < 2; i++) port.onMessage.emit({ type: 'Apply', requestId: Nbrs.protocol.newId(), edit });
    return { value: document.getElementById('multiline').value, replies: port.messages.filter(m => m.type === 'Reply').length };
  });
  if (duplicate.value !== 'عربي 😀' || duplicate.replies !== 3) throw new Error('Content layer repeated an Edit or failed to ack');
  tests.push('content port applies once and reacks exact duplicate without text duplication');
  const gap = await evaluate(() => {
    qaPorts[0].onMessage.emit({ type: 'Apply', requestId: Nbrs.protocol.newId(), edit: { version: 2, type: 'Edit', sessionId: '99999999-9999-4999-8999-999999999999', sequence: 3, operation: 'Backspace' } });
    return qaPorts[0].closed && document.getElementById('multiline').value === 'عربي 😀';
  });
  if (!gap) throw new Error('Sequence gap must close without editing'); tests.push('content sequence gap closes without applying');
  await click('#multiline', 1); await wait(50); await click('#password', 0);
  if (!await evaluate(() => qaPorts.at(-1).closed && document.getElementById('password').value === '')) throw new Error('Password focus must immediately disconnect');
  tests.push('password focus invalidates content session immediately');
  await click('#plain', 1); await wait(50);
  await evaluate(() => { const input = document.getElementById('plain'); input.type = 'password'; input.type = 'text'; });
  await wait(50);
  if (!await evaluate(() => qaPorts.at(-1).closed)) throw new Error('Transient sensitive type change left the lease active');
  tests.push('password-to-text toggle in one task still revokes the session');
  const initial = await evaluate(() => qaPorts.length);
  for (const selector of ['#password', '#otp', '#payment', '#read-only', '#disabled', '#rich', '#role-only']) { await click(selector, 1); await escape(); }
  if (await evaluate(() => qaPorts.length) !== initial) throw new Error('Sensitive or unsupported field opened a session');
  tests.push('sensitive, readonly, disabled, role-only and rich fields never open');
  await evaluate(() => { const input = document.getElementById('password'); input.type = 'text'; input.id = 'revealed'; input.removeAttribute('aria-label'); });
  await click('#revealed', 1); await escape();
  if (await evaluate(() => qaPorts.length) !== initial) throw new Error('Previously identified password became eligible when revealed');
  tests.push('known password remains excluded after being revealed and relabelled');
  await click('#link', 1);
  if (!await evaluate(() => qaPointer.filter(event => event.target === 'link').length > 0 && qaPointer.filter(event => event.target === 'link').every(event => !event.prevented))) throw new Error('Middle-click link default was prevented');
  tests.push('middle-click link retains its default opening behavior');
  await click('#outside', 1);
  if (!await evaluate(() => qaPointer.filter(event => event.target === 'outside').every(event => !event.prevented))) throw new Error('Outside middle-click default was prevented');
  tests.push('outside middle-click events retain defaults');
  await evaluate(() => document.getElementById('multiline').dispatchEvent(new PointerEvent('pointerdown', { button: 1, bubbles: true })));
  if (await evaluate(() => qaPorts.length) !== initial) throw new Error('Untrusted gesture opened a session');
  tests.push('untrusted mouse event cannot start a session');
  await evaluate(() => {
    browser.runtime.sendMessage = async () => ({ allowed: false });
    browser.runtime.onMessage.emit({ type: 'PolicyChanged' }, { id: browser.runtime.id });
  });
  await wait(50); await click('#multiline', 1);
  if (await evaluate(() => qaPorts.length) !== initial) throw new Error('Revoked site permission still opened a session');
  tests.push('revoked site permission disables interception in an already injected document');
  return tests;
}
