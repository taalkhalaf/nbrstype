import test from 'node:test';
import assert from 'node:assert/strict';
import { load, FakePort, pause, sessionId, id } from './helpers.mjs';
function fixture(overrides = {}) {
  const N = load('shared/protocol.js', 'shared/session.js'), port = new FakePort([...N.protocol.capabilities]);
  const calls = [], status = [];
  const session = new N.NativeSession({ connect: () => port, check: async () => true, bind: async () => true,
    edit: async message => { calls.push(message); return { success: true, code: 'Applied' }; }, status: (...args) => status.push(args), timeoutMs: 70, ...overrides });
  return { session, port, calls, status };
}
test('diagnostic Hello verifies Windows and closes without opening panel', async () => {
  const f = fixture(); assert.equal(await f.session.start(true), true);
  assert.deepEqual(f.port.sent.map(m => m.type), ['Hello']); assert.equal(f.port.closed, true);
});
test('legacy startup refusal is a failure, never a v1 fallback', async () => {
  const f = fixture(); f.port.silent = true; const opening = f.session.start();
  f.port.onMessage.emit({ version: 1, id: null, success: false, code: 'NotConfigured' });
  assert.equal(await opening, false); assert.equal(f.port.closed, true);
  assert.equal(f.status.at(-1)[1], 'NotConfigured');
  assert.equal(f.port.sent.length, 1);
});
test('early Edit waits for delayed binding of SessionResult', async () => {
  let bound = false;
  const f = fixture({ bind: async () => { await pause(10); bound = true; return true; },
    edit: async () => { assert.equal(bound, true); return { success: true, code: 'Applied' }; } });
  const start = f.session.start(); await pause(3); f.port.edit(1); await start; await f.session.chain;
  assert.equal(f.port.sent.at(-1).type, 'EditAck'); f.session.stop();
});
test('negotiates v2, binds session, applies and acks once', async () => {
  const f = fixture(); await f.session.start();
  f.port.edit(1, 'InsertText', 'عربي 😀\nEnglish'); await f.session.chain;
  assert.equal(f.calls.length, 1); const ack = f.port.sent.at(-1);
  assert.equal(ack.type, 'EditAck'); assert.equal(ack.sequence, 1); assert.equal(ack.code, 'Applied');
  assert.equal(f.port.sent[0].versions.join(), '2'); f.session.stop();
});
test('exact duplicate reacks cached result; changed payload closes without applying', async () => {
  const f = fixture(); await f.session.start();
  f.port.edit(1); await f.session.chain; f.port.edit(1); await f.session.chain;
  assert.equal(f.calls.length, 1); assert.equal(f.port.sent.filter(m => m.type === 'EditAck').length, 2);
  f.port.edit(1, 'InsertText', 'changed'); await f.session.chain;
  assert.equal(f.port.closed, true); assert.equal(f.calls.length, 1);
});
test('sequence gaps, stale sessions and unnegotiated operations fail closed', async () => {
  for (const change of ['gap', 'session', 'capability']) {
    const f = fixture(); await f.session.start();
    if (change === 'capability') f.session.capabilities = ['field-session', 'edit-ack', 'heartbeat'];
    if (change === 'session') f.port.onMessage.emit({ version: 2, type: 'Edit', sessionId: id, sequence: 1, operation: 'Backspace' });
    else f.port.edit(change === 'gap' ? 2 : 1);
    await f.session.chain; assert.equal(f.port.closed, true); assert.equal(f.calls.length, 0);
  }
});
test('field invalidation before edit prevents application and heartbeat', async () => {
  let valid = true; const f = fixture({ check: async () => valid }); await f.session.start(); valid = false;
  f.port.edit(1); await f.session.chain; assert.equal(f.calls.length, 0); assert.equal(f.port.closed, true);
});
test('negative known result acks failure then closes; unknown result never claims rejection', async () => {
  for (const result of [{ success: false, code: 'UnsupportedOperation' }, { unknown: true }]) {
    const f = fixture({ edit: async () => result }); await f.session.start(); f.port.edit(1); await f.session.chain;
    assert.equal(f.port.closed, true);
    assert.equal(f.port.sent.filter(m => m.type === 'EditAck').length, result.unknown ? 0 : 1);
  }
});
test('disconnect does not retry or ack an edit with unknown result', async () => {
  let resolve; const f = fixture({ edit: () => new Promise(r => { resolve = r; }) }); await f.session.start();
  f.port.edit(1); await pause(5); f.port.disconnect(); resolve({ success: true, code: 'Applied' }); await f.session.chain;
  assert.equal(f.port.sent.filter(m => m.type === 'EditAck').length, 0); assert.equal(f.port.sent.filter(m => m.type === 'OpenSession').length, 1);
});
test('late control response cannot reopen a cancelled gesture', async () => {
  const f = fixture(); f.port.silent = true; const opening = f.session.start(); await pause(5); f.session.stop();
  f.port.onMessage.emit({ version: 2, type: 'SessionResult', id, success: true, code: 'Opened', sessionId });
  assert.equal(await opening, false); assert.equal(f.session.state, 'closed'); assert.equal(f.calls.length, 0);
});
test('heartbeat checks field, uses matched id and session, stops when invalid', async () => {
  let valid = true; const f = fixture({ check: async () => valid }); await f.session.start();
  await f.session.heartbeat(); assert.equal(f.port.sent.at(-1).type, 'Heartbeat');
  valid = false; await f.session.heartbeat(); assert.equal(f.port.closed, true);
});
test('timeout ends startup without automatic connection or session retries', async () => {
  const f = fixture(); f.port.silent = true; assert.equal(await f.session.start(), false);
  assert.equal(f.port.sent.length, 1); assert.equal(f.port.closed, true);
});
test('SessionEnded, malformed frames and unrelated responses close immediately', async () => {
  for (const message of [{ version: 2, type: 'SessionEnded', sessionId, code: 'NativeTargetChanged' },
    { version: 2, type: 'Edit', sessionId, sequence: 1, operation: 'Backspace', text: 'forbidden' },
    { version: 2, type: 'Pong', id }]) {
    const f = fixture(); await f.session.start(); f.port.onMessage.emit(message); await f.session.chain;
    assert.equal(f.port.closed, true); assert.equal(f.calls.length, 0);
  }
});
