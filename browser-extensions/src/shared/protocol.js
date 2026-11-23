(() => {
  'use strict';
  const N = globalThis.Nbrs ??= {};
  const capabilities = ['field-session', 'edit-ack', 'heartbeat', 'insert-text', 'backspace', 'line-break'];
  const required = capabilities.slice(0, 3);
  const codes = new Set(['Negotiated', 'Alive', 'Opened', 'AlreadyVisible', 'Closed', 'Applied', 'Rejected',
    'FieldInvalid', 'UnsupportedOperation', 'InvalidMessage', 'MessageTooLarge', 'TruncatedMessage', 'UnsupportedVersion',
    'UnsupportedCapabilities', 'UnknownMessage', 'HelloRequired', 'AlreadyNegotiated', 'Busy', 'NoEligibleTarget', 'SessionEnded',
    'InvalidSession', 'InvalidSequence', 'DuplicateSequence', 'SequenceExhausted', 'AckTimeout', 'IdleTimeout', 'ConnectionClosed',
    'NativeTargetChanged', 'UserSelectedWindows', 'Disabled', 'Unauthorized', 'NotConfigured', 'ApplicationUnavailable', 'InternalError', 'InvalidText']);
  const uuid = value => typeof value === 'string' && /^[\da-f]{8}-[\da-f]{4}-[\da-f]{4}-[\da-f]{4}-[\da-f]{12}$/i.test(value);
  const size = value => new TextEncoder().encode(JSON.stringify(value)).length;
  function newId() {
    if (typeof crypto.randomUUID === 'function') return crypto.randomUUID();
    // HTTP content worlds may lack randomUUID; getRandomValues still provides secure entropy.
    const bytes = crypto.getRandomValues(new Uint8Array(16)); bytes[6] = (bytes[6] & 15) | 64; bytes[8] = (bytes[8] & 63) | 128;
    const hex = [...bytes].map(byte => byte.toString(16).padStart(2, '0')).join('');
    return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
  }
  const exact = (message, fields) => {
    if (!message || typeof message !== 'object' || Array.isArray(message) ||
        Object.keys(message).length !== fields.length || fields.some(key => !Object.hasOwn(message, key))) throw new Error('InvalidMessage');
  };
  const textValid = value => typeof value === 'string' && value.length > 0 && !value.includes('\0') &&
    !/[\uD800-\uDBFF](?![\uDC00-\uDFFF])|(?<![\uD800-\uDBFF])[\uDC00-\uDFFF]/u.test(value) && new TextEncoder().encode(value).length <= 65536;
  function validate(message, incoming = true) {
    const common = ['version', 'type'];
    const shapes = incoming ? {
      HelloResult: ['id', 'success', 'code', 'selectedVersion', 'capabilities'], Pong: ['id'],
      SessionResult: ['id', 'success', 'code', ...(message?.success === true ? ['sessionId'] : [])],
      HeartbeatResult: ['id', 'sessionId', 'success', 'code'], SessionClosed: ['id', 'sessionId', 'success', 'code'],
      SessionEnded: ['sessionId', 'code'], Error: ['code', ...(Object.hasOwn(message ?? {}, 'id') ? ['id'] : [])],
      Edit: ['sessionId', 'sequence', 'operation', ...(message?.operation === 'InsertText' ? ['text'] : [])]
    } : {
      Hello: ['id', 'versions', 'capabilities'], Ping: ['id'], OpenSession: ['id'],
      Heartbeat: ['id', 'sessionId'], CloseSession: ['id', 'sessionId'], EditAck: ['sessionId', 'sequence', 'success', 'code']
    };
    const fields = shapes[message?.type];
    if (!fields) throw new Error('UnknownMessage');
    exact(message, [...common, ...fields]);
    if (message.version !== 2 || size(message) > (incoming ? 262144 : 4096)) throw new Error('InvalidMessage');
    for (const key of ['id', 'sessionId']) if (fields.includes(key) && !uuid(message[key])) throw new Error('InvalidMessage');
    if (fields.includes('sequence') && (!Number.isSafeInteger(message.sequence) || message.sequence < 1)) throw new Error('InvalidSequence');
    if (fields.includes('success') && typeof message.success !== 'boolean') throw new Error('InvalidMessage');
    if (fields.includes('code') && !codes.has(message.code)) throw new Error('InvalidMessage');
    if (fields.includes('capabilities') && (!Array.isArray(message.capabilities) || message.capabilities.length > 16 ||
        new Set(message.capabilities).size !== message.capabilities.length || message.capabilities.some(c => typeof c !== 'string' ||
        !/^[a-z\d-]{1,64}$/i.test(c) || (incoming && !capabilities.includes(c))))) throw new Error('InvalidMessage');
    if (message.type === 'Hello' && (!Array.isArray(message.versions) || !message.versions.length || message.versions.length > 4 ||
        new Set(message.versions).size !== message.versions.length || message.versions.some(v => !Number.isInteger(v) || v < 1 || v > 100))) throw new Error('InvalidMessage');
    if (message.type === 'HelloResult' && (message.selectedVersion !== (message.success ? 2 : 0) ||
        (message.success ? message.code !== 'Negotiated' || !required.every(c => message.capabilities.includes(c)) :
          !['UnsupportedVersion', 'UnsupportedCapabilities'].includes(message.code) || message.capabilities.length))) throw new Error('InvalidMessage');
    if (message.type === 'SessionResult' && !(message.success ? ['Opened', 'AlreadyVisible'] : ['NoEligibleTarget', 'Busy', 'Disabled']).includes(message.code)) throw new Error('InvalidMessage');
    if (['HeartbeatResult', 'SessionClosed'].includes(message.type) && (!message.success || message.code !== (message.type === 'SessionClosed' ? 'Closed' : 'Alive'))) throw new Error('InvalidMessage');
    if (['Error', 'SessionEnded'].includes(message.type) && ['Negotiated', 'Alive', 'Opened', 'AlreadyVisible', 'Applied'].includes(message.code)) throw new Error('InvalidMessage');
    if (message.type === 'EditAck' && (!['Applied', 'Rejected', 'FieldInvalid', 'UnsupportedOperation'].includes(message.code) || message.success !== (message.code === 'Applied'))) throw new Error('InvalidMessage');
    if (message.type === 'Edit' && (!['InsertText', 'Backspace', 'Enter'].includes(message.operation) ||
        (message.operation === 'InsertText' && !textValid(message.text)))) throw new Error('InvalidText');
    return message;
  }
  N.protocol = { capabilities, required, uuid, newId, size, exact, validate, textValid,
    control(type, fields = {}) { return validate({ version: 2, type, ...fields }, false); } };
})();
