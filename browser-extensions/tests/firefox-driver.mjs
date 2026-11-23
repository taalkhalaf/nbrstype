// Test-only Marionette client; never shipped inside an extension or used as an application bridge.
import net from 'node:net';
import { spawn } from 'node:child_process';
import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { root } from '../scripts/identity.mjs';
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
export class FirefoxDriver {
  counter = 0; buffer = Buffer.alloc(0); pending = null;
  async start({ headed = false, profile = 'firefox-dom', port = 2838, prefs = {}, systemAccess = false } = {}) {
    const directory = path.join(root, '.local/profiles', profile); mkdirSync(directory, { recursive: true });
    writeFileSync(path.join(directory, 'user.js'), [
      `user_pref("marionette.port", ${port});`, 'user_pref("browser.shell.checkDefaultBrowser", false);',
      'user_pref("browser.startup.homepage_override.mstone", "ignore");', 'user_pref("browser.aboutwelcome.enabled", false);',
      ...Object.entries(prefs).map(([key, value]) => `user_pref(${JSON.stringify(key)}, ${JSON.stringify(value)});`)
    ].join('\n'));
    this.process = spawn('C:/Program Files/Mozilla Firefox/firefox.exe', ['-no-remote', '-profile', directory, '--marionette', ...(systemAccess ? ['--remote-allow-system-access'] : []), ...(headed ? [] : ['-headless'])], { stdio: 'ignore', windowsHide: !headed });
    this.process.on('error', error => { this.launchError = error; });
    for (let attempt = 0; attempt < 60; attempt++) {
      if (this.launchError) throw this.launchError;
      try {
        this.socket = await new Promise((resolve, reject) => { const socket = net.connect(port, '127.0.0.1'); socket.once('connect', () => resolve(socket)); socket.once('error', reject); });
        break;
      } catch { await delay(200); }
    }
    if (!this.socket) throw new Error('Marionette unavailable');
    const greeting = new Promise(resolve => { this.greeting = resolve; });
    this.socket.on('data', bytes => {
      this.buffer = Buffer.concat([this.buffer, bytes]);
      while (true) {
        const colon = this.buffer.indexOf(58); if (colon < 0) return;
        const length = Number(this.buffer.subarray(0, colon).toString());
        if (!Number.isInteger(length) || length < 1 || length > 4 * 1024 * 1024) throw new Error('Invalid Marionette frame');
        if (this.buffer.length < colon + 1 + length) return;
        const message = JSON.parse(this.buffer.subarray(colon + 1, colon + 1 + length)); this.buffer = this.buffer.subarray(colon + 1 + length);
        if (!Array.isArray(message)) { this.greeting?.(message); continue; }
        const pending = this.pending; this.pending = null;
        if (!pending || message[0] !== 1 || message[1] !== pending.id) throw new Error('Unexpected Marionette response');
        clearTimeout(pending.timer);
        if (message[2]) pending.reject(new Error(pending.name + ': ' + message[2].message)); else pending.resolve(message[3]);
      }
    });
    this.socket.on('error', error => { if (this.pending) { clearTimeout(this.pending.timer); this.pending.reject(error); this.pending = null; } });
    await greeting;
    this.capabilities = await this.command('WebDriver:NewSession', { capabilities: { alwaysMatch: { acceptInsecureCerts: false } } });
    return this;
  }
  command(name, parameters = {}) {
    if (this.pending) throw new Error('Marionette commands must be sequential');
    return new Promise((resolve, reject) => {
      const id = ++this.counter;
      const timer = setTimeout(() => { this.pending = null; reject(new Error('Marionette command timed out: ' + name)); }, 20000);
      this.pending = { id, name, resolve, reject, timer };
      const body = Buffer.from(JSON.stringify([0, id, name, parameters]));
      this.socket.write(Buffer.concat([Buffer.from(body.length + ':'), body]));
    });
  }
  async evaluate(fn, arg) {
    const script = typeof fn === 'function' ? `return (${fn.toString()})(arguments[0]);` : fn;
    const result = await this.command('WebDriver:ExecuteScript', { script, args: [arg ?? null], newSandbox: false, sandbox: 'nbrstype-tests' });
    return result.value;
  }
  async click(selector, button = 0) {
    await this.evaluate(selector => document.querySelector(selector).scrollIntoView({ block: 'center' }), selector);
    const element = await this.command('WebDriver:FindElement', { using: 'css selector', value: selector });
    await this.command('WebDriver:PerformActions', { actions: [{ type: 'pointer', id: 'qa-mouse', parameters: { pointerType: 'mouse' }, actions: [
      { type: 'pointerMove', duration: 0, origin: element.value ?? element, x: 0, y: 0 }, { type: 'pointerDown', button }, { type: 'pointerUp', button }
    ] }] });
  }
  async close() {
    try { await this.command('Marionette:Quit', { flags: ['eAttemptQuit'] }); } catch { /* may close before reply */ }
    this.socket?.destroy();
    if (this.process && this.process.exitCode === null) this.process.kill();
  }
}
