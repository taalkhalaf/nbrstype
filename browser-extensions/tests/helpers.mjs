import vm from 'node:vm';
import { readFileSync } from 'node:fs';
import { webcrypto } from 'node:crypto';
export function load(...files) {
  const context = vm.createContext({ TextEncoder, crypto: webcrypto, Intl, setTimeout, clearTimeout, setInterval, clearInterval, URL });
  for (const file of files) vm.runInContext(readFileSync(new URL('../src/' + file, import.meta.url), 'utf8'), context, { filename: file });
  return context.Nbrs;
}
export const id = '11111111-1111-4111-8111-111111111111';
export const sessionId = '99999999-9999-4999-8999-999999999999';
export const pause = ms => new Promise(resolve => setTimeout(resolve, ms));
export class Event {
  listeners = [];
  addListener(fn) { this.listeners.push(fn); }
  emit(message) { for (const listener of this.listeners) listener(message); }
}
export class FakePort {
  onMessage = new Event(); onDisconnect = new Event(); sent = []; closed = false;
  constructor(capabilities) { this.capabilities = capabilities; }
  postMessage(message) {
    if (this.closed) throw new Error('closed');
    this.sent.push(message);
    const replies = {
      Hello: { type: 'HelloResult', success: true, code: 'Negotiated', selectedVersion: 2, capabilities: this.capabilities },
      OpenSession: { type: 'SessionResult', success: true, code: 'Opened', sessionId },
      Heartbeat: { type: 'HeartbeatResult', success: true, code: 'Alive', sessionId }
    };
    if (replies[message.type] && !this.silent) queueMicrotask(() => this.onMessage.emit({ version: 2, id: message.id, ...replies[message.type] }));
  }
  disconnect() { if (this.closed) return; this.closed = true; this.onDisconnect.emit(); }
  edit(sequence, operation = 'InsertText', text = 'test') { this.onMessage.emit({ version: 2, type: 'Edit', sessionId, sequence, operation, ...(operation === 'InsertText' ? { text } : {}) }); }
}
