import test from 'node:test';
import assert from 'node:assert/strict';
import { load, id, sessionId } from './helpers.mjs';
const P = load('shared/protocol.js').protocol;
const edit = { version: 2, type: 'Edit', sessionId, sequence: 1, operation: 'InsertText', text: 'أهلًا / Hello 😀\nثان' };
test('accepts exact v2 frames in both directions', () => {
  assert.equal(P.validate(edit), edit);
  assert.equal(P.control('Hello', { id, versions: [2], capabilities: P.capabilities }).version, 2);
  assert.equal(P.control('EditAck', { sessionId, sequence: 1, success: true, code: 'Applied' }).code, 'Applied');
});
test('rejects extensions of the wire contract, nulls, unknown messages and v1', () => {
  for (const message of [{ ...edit, url: 'https://example.com' }, { ...edit, sessionId: null }, { ...edit, version: 1 }, { ...edit, type: 'Execute' }, { ...edit, operation: 'Enter' }]) assert.throws(() => P.validate(message));
  assert.throws(() => P.control('EditAck', { sessionId, sequence: 1, success: true, code: 'Rejected' }));
  assert.throws(() => P.control('Heartbeat', { id, sessionId, text: 'secret' }));
});
test('validates negotiation and results semantically', () => {
  const hello = { version: 2, type: 'HelloResult', id, success: true, code: 'Negotiated', selectedVersion: 2, capabilities: [...P.capabilities] };
  P.validate(hello);
  for (const message of [{ ...hello, selectedVersion: 1 }, { ...hello, capabilities: [] }, { ...hello, capabilities: [...P.capabilities, 'invented'] }, { ...hello, success: false }]) assert.throws(() => P.validate(message));
  assert.throws(() => P.validate({ version: 2, type: 'SessionResult', id, success: false, code: 'Busy', sessionId }));
  assert.throws(() => P.validate({ version: 2, type: 'HeartbeatResult', id, sessionId, success: true, code: 'Opened' }));
});
test('UTF-8 bounds, NUL and malformed UTF-16 are enforced', () => {
  for (const text of ['', '\0', '\ud800', '\udc00', '😀'.repeat(16385)]) assert.throws(() => P.validate({ ...edit, text }));
  P.validate({ ...edit, text: '😀'.repeat(16384) });
  assert.throws(() => P.validate({ ...edit, text: '\u0001'.repeat(65536) }));
});
test('safe integer sequences and legal acknowledgements only', () => {
  for (const sequence of [0, -1, 1.5, 9007199254740992, '1', null]) assert.throws(() => P.validate({ ...edit, sequence }));
  for (const code of ['Rejected', 'FieldInvalid', 'UnsupportedOperation']) P.control('EditAck', { sessionId, sequence: 1, success: false, code });
});
test('Unicode grapheme backspace includes combining marks, emoji and ZWJ', () => {
  const { previousGrapheme } = load('shared/fields.js').fields;
  for (const grapheme of ['عَ', '😀', '👨‍👩‍👧‍👦', '🇸🇦', 'e\u0301']) assert.equal(previousGrapheme('A' + grapheme, 1 + grapheme.length), 1);
});
