(() => {
  'use strict';
  const N = globalThis.Nbrs ??= {};
  const P = N.protocol;
  class NativeSession {
    constructor({ connect, check, bind, edit, ended = () => {}, status = () => {}, uuid = () => P.newId(), heartbeatMs = 5000, timeoutMs = 2500 }) {
      Object.assign(this, { connect, check, bind, edit, ended, status, uuid, heartbeatMs, timeoutMs });
      this.pending = new Map(); this.state = 'new'; this.chain = Promise.resolve(); this.last = null;
    }
    request(type, fields = {}) {
      const id = this.uuid();
      return new Promise((resolve, reject) => {
        const timer = setTimeout(() => { this.pending.delete(id); reject(new Error('ConnectionClosed')); }, this.timeoutMs);
        this.pending.set(id, { type, resolve, reject, timer });
        try { this.send(type, { id, ...fields }); } catch (e) { clearTimeout(timer); this.pending.delete(id); reject(e); }
      });
    }
    send(type, fields) {
      if (this.state === 'closed') throw new Error('ConnectionClosed');
      this.port.postMessage(P.control(type, fields));
    }
    async start(diagnostic = false) {
      try {
        this.state = 'negotiating'; this.port = this.connect();
        this.port.onMessage.addListener(message => {
          try {
            // Legacy startup refusal is a failure only, never a v1 session fallback.
            if (message?.version === 1 && this.state === 'negotiating') {
              P.exact(message, ['version', 'id', 'success', 'code']);
              if (message.id !== null || message.success !== false || !['NotConfigured', 'Unauthorized'].includes(message.code)) throw new Error('InvalidMessage');
              this.stop(message.code); return;
            }
            P.validate(message);
            // Resolve control replies immediately: awaiting OpenSession must not block its own reply.
            if (message.id && message.type !== 'Error') {
              const pending = this.pending.get(message.id);
              const expected = { Hello: 'HelloResult', Ping: 'Pong', OpenSession: 'SessionResult', Heartbeat: 'HeartbeatResult', CloseSession: 'SessionClosed' };
              if (!pending || expected[pending.type] !== message.type) throw new Error('InvalidMessage');
              if (['HeartbeatResult', 'SessionClosed'].includes(message.type) && message.sessionId !== this.sessionId) throw new Error('InvalidSession');
              clearTimeout(pending.timer); this.pending.delete(message.id); pending.resolve(message); return;
            }
            this.chain = this.chain.then(() => this.receive(message)).catch(() => this.stop('InvalidMessage'));
          } catch { this.stop('InvalidMessage'); }
        });
        this.port.onDisconnect.addListener(() => { void globalThis.chrome?.runtime?.lastError; this.stop('ConnectionClosed'); });
        const hello = await this.request('Hello', { versions: [2], capabilities: [...P.capabilities] });
        if (!hello.success) throw new Error(hello.code);
        this.capabilities = hello.capabilities;
        this.status('verified');
        if (diagnostic) { this.stop('Checked'); return true; }
        if (!await this.check() || this.state === 'closed') throw new Error('FieldInvalid');
        this.state = 'opening';
        const result = await this.request('OpenSession');
        if (!result.success) throw new Error(result.code);
        // This continuation runs before the next queued native Edit; binding is explicitly awaited there too.
        this.sessionId = result.sessionId;
        this.binding = Promise.resolve(this.bind(this.sessionId));
        if (!await this.binding || !await this.check() || this.state === 'closed') throw new Error('FieldInvalid');
        this.state = 'active'; this.status('active');
        this.timer = setInterval(() => { this.chain = this.chain.then(() => this.heartbeat()).catch(() => this.stop('ConnectionClosed')); }, this.heartbeatMs);
        return true;
      } catch (error) { this.stop(P.uuid(error?.message) ? 'InternalError' : error?.message); return false; }
    }
    async receive(message) {
      if (this.state === 'closed') return;
      if (message.type === 'SessionEnded') {
        if (message.sessionId !== this.sessionId) throw new Error('InvalidSession');
        this.stop(message.code); return;
      }
      if (message.type === 'Error') {
        if (message.code === 'DuplicateSequence' && !message.id && this.last) return;
        this.stop(message.code); return;
      }
      if (message.type !== 'Edit') throw new Error('InvalidMessage');
      if (this.binding) await this.binding;
      if (!['active', 'opening'].includes(this.state) || message.sessionId !== this.sessionId || !await this.check()) throw new Error('FieldInvalid');
      const cap = { InsertText: 'insert-text', Backspace: 'backspace', Enter: 'line-break' }[message.operation];
      if (!this.capabilities.includes(cap)) throw new Error('UnsupportedOperation');
      const lastSequence = this.last?.message.sequence ?? 0;
      if (message.sequence <= lastSequence) {
        if (message.sequence !== lastSequence || message.operation !== this.last.message.operation || message.text !== this.last.message.text) throw new Error('InvalidSequence');
        this.send('EditAck', this.last.ack); return;
      }
      if (message.sequence !== lastSequence + 1) throw new Error('InvalidSequence');
      const result = await this.edit(message);
      if (this.state === 'closed') return;
      if (!result || result.unknown) { this.stop('ConnectionClosed'); return; }
      const ack = { sessionId: this.sessionId, sequence: message.sequence, success: result.success, code: result.code };
      P.control('EditAck', ack);
      this.last = { message, ack }; // ephemeral; cleared on close, never logged or persisted
      this.send('EditAck', ack);
      if (!result.success) this.stop(result.code);
    }
    async heartbeat() {
      if (this.state !== 'active') return;
      if (!await this.check()) { this.stop('FieldInvalid'); return; }
      await this.request('Heartbeat', { sessionId: this.sessionId });
    }
    stop(code = 'ConnectionClosed') {
      if (this.state === 'closed') return;
      // Invalidate locally first. EOF is the contract's immediate cancellation mechanism.
      this.state = 'closed'; clearInterval(this.timer);
      for (const pending of this.pending.values()) { clearTimeout(pending.timer); pending.reject(new Error('ConnectionClosed')); }
      this.pending.clear();
      try { this.port?.disconnect(); } catch { /* already disconnected */ }
      this.last = null; this.sessionId = null;
      this.status(code === 'Checked' ? 'checked' : 'disconnected', code);
      this.ended(code);
    }
  }
  N.NativeSession = NativeSession;
})();
