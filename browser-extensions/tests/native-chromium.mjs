// Real extension + native host + Windows app test. No native transport mock.
// The QA-only manifest grants loopback host access; shipped development manifests retain optional permissions.
import { chromium } from 'playwright-core';
import { createServer } from 'node:http';
import { cpSync, mkdirSync, readFileSync, writeFileSync, existsSync, unlinkSync } from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { root, identity } from '../scripts/identity.mjs';
const name = process.argv[2] ?? 'chrome';
const executables = { chrome: 'C:/Program Files/Google/Chrome/Application/chrome.exe', edge: 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', brave: 'C:/Program Files/BraveSoftware/Brave-Browser/Application/brave.exe' };
const ids = identity(), qa = path.join(root, '.local/native', name + (process.argv.includes('--open-only') ? '-open' : '')); mkdirSync(qa, { recursive: true });
const foregroundSignal = path.join(qa, 'foreground.signal');
if (existsSync(foregroundSignal)) unlinkSync(foregroundSignal);
cpSync(path.join(root, 'dist/chromium'), path.join(qa, 'extension'), { recursive: true });
const manifestPath = path.join(qa, 'extension/manifest.json'), manifest = JSON.parse(readFileSync(manifestPath));
manifest.host_permissions = ['http://127.0.0.1/*']; writeFileSync(manifestPath, JSON.stringify(manifest));
const fixture = readFileSync(path.join(root, 'tests/fixture.html'));
const server = createServer((request, response) => { response.setHeader('Content-Type', 'text/html; charset=utf-8'); response.end(fixture); });
await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
let context;
const report = { browser: name, transport: 'real Native Messaging / Windows 0.5.1 QA with documented pipe identity fix', qaManifest: 'loopback permission granted for automated testing', checks: [] };
try {
  context = await chromium.launchPersistentContext(path.join(qa, 'profile'), { executablePath: executables[name], headless: false,
    ignoreDefaultArgs: ['--disable-extensions'],
    args: ['--enable-unsafe-extension-debugging', '--no-first-run', '--no-default-browser-check'], viewport: { width: 1200, height: 800 } });
  const browserCDP = await context.browser().newBrowserCDPSession();
  const loaded = await browserCDP.send('Extensions.loadUnpacked', { path: path.join(qa, 'extension') });
  assert.equal(loaded.id, ids.chromiumId); report.checks.push('browser verified stable development ID');
  const ui = await context.newPage(); await ui.goto(`chrome-extension://${loaded.id}/ui/popup.html`);
  await ui.locator('#check').click();
  await ui.waitForFunction(() => !document.getElementById('check').disabled);
  const connection = await ui.locator('#status').innerText();
  if (!connection.includes('نجح الاتصال')) {
    const worker = context.serviceWorkers()[0];
    const details = worker ? await worker.evaluate(() => new Promise(resolve => {
      const port = chrome.runtime.connectNative('com.nbrstype.keyboard');
      port.onMessage.addListener(message => { resolve({ type: message.type, code: message.code, version: message.version }); port.disconnect(); });
      port.onDisconnect.addListener(() => resolve({ error: chrome.runtime.lastError?.message ?? 'EOF' }));
      port.postMessage({ version: 2, type: 'Hello', id: crypto.randomUUID(), versions: [2], capabilities: ['field-session', 'edit-ack', 'heartbeat', 'insert-text', 'backspace', 'line-break'] });
    })) : { error: 'no worker' };
    throw new Error('Native Hello failed: ' + connection + ' ' + JSON.stringify(details));
  }
  report.checks.push('real HelloResult with v2 capabilities, diagnostic closes without panel');
  await ui.screenshot({ path: path.join(qa, 'popup.png'), fullPage: true });
  const page = await context.newPage(); await page.goto(`http://127.0.0.1:${server.address().port}/`); await page.bringToFront();
  await page.evaluate(name => { document.title = 'nbrstype ' + name + ' native QA'; }, name);
  console.log(name + ': waiting for the QA browser window to have foreground focus');
  if (process.argv.includes('--foreground-gate')) {
    writeFileSync(path.join(qa, 'ready.json'), JSON.stringify({ state: 'awaiting-native-foreground', browser: name }));
    const until = Date.now() + 120000;
    while (!existsSync(foregroundSignal) && Date.now() < until) await page.waitForTimeout(100);
    if (!existsSync(foregroundSignal)) throw new Error('Native foreground gate timed out');
  }
  await page.waitForFunction(() => document.hasFocus(), null, { timeout: 120000 });
  await page.locator('#multiline').click();
  await page.waitForTimeout(700);
  await page.evaluate(() => { window.qaEvents = []; document.addEventListener('mousedown', event => window.qaEvents.push({ button: event.button, trusted: event.isTrusted, prevented: event.defaultPrevented })); });
  await context.serviceWorkers()[0].evaluate(() => {
    globalThis.qaPorts = [];
    chrome.runtime.onConnect.addListener(port => {
      if (port.name !== 'nbrstype-field-v2') return;
      const item = { ownId: port.sender?.id === chrome.runtime.id, tab: !!port.sender?.tab, frameId: port.sender?.frameId,
        lifecycle: port.sender?.documentLifecycle, http: /^https?:/.test(port.sender?.url ?? ''), frames: [] };
      globalThis.qaPorts.push(item); port.onMessage.addListener(message => item.frames.push(message.type));
    });
  });
  await page.locator('#multiline').click({ button: 'middle' });
  const active = () => ui.evaluate(() => (globalThis.browser ?? chrome).runtime.sendMessage({ type: 'Status' }));
  let state;
  for (let i = 0; i < 35; i++) { state = await active(); if (state.active && state.state === 'active') break; await page.waitForTimeout(100); }
  if (!state?.active || state.state !== 'active') {
    const worker = context.serviceWorkers()[0];
    const details = await worker.evaluate(async () => {
      const [tab] = await chrome.tabs.query({ active: true, lastFocusedWindow: true });
      const scripts = await chrome.scripting.getRegisteredContentScripts();
      const probe = await chrome.scripting.executeScript({ target: { tabId: tab.id }, func: () => ({
        installed: !!globalThis.__nbrstypeContent, fields: !!globalThis.Nbrs?.fields,
        eligible: globalThis.Nbrs?.fields?.eligible(document.querySelector('#multiline')),
        focus: document.hasFocus(), active: document.activeElement?.id,
        visibility: document.visibilityState
      }) });
      return { scripts: scripts.length, probe: probe.map(item => item.result), setting: await chrome.storage.local.get({ middleEnabled: true }), ports: globalThis.qaPorts };
    });
    const events = await page.evaluate(() => window.qaEvents);
    throw new Error('OpenSession failed: ' + JSON.stringify({ state, details, events }));
  }
  report.checks.push('trusted middle click opens actual Windows panel and binds original DOM field');
  if (process.argv.includes('--open-only')) {
    await page.waitForTimeout(6200);
    const heartbeatStatus = await active();
    assert.equal(heartbeatStatus.state, 'active');
    report.checks.push('native session remains active across a real heartbeat');
    report.panelEdit = 'not exercised: native automation activates the keyboard window; manual non-activating click required';
  } else {
    console.log(name + ': real native session active. Click a key or QA multiline snippet on the existing Windows panel.');
    writeFileSync(path.join(qa, 'ready.json'), JSON.stringify({ state: 'awaiting-panel-edit', browser: name, pid: process.pid }));
    await page.waitForFunction(() => document.getElementById('multiline').value.length > 0, null, { timeout: 180000 });
    report.checks.push('real Windows panel Edit applied to original textarea');
  }
  assert.equal(await page.evaluate(() => window.submissions), 0);
  const firstLength = await page.locator('#multiline').inputValue().then(text => text.length);
  await page.locator('#password').click();
  await page.waitForFunction(() => document.activeElement.id === 'password');
  for (let i = 0; i < 20; i++) { state = await active(); if (!state.active) break; await page.waitForTimeout(100); }
  assert.equal(state.active, false);
  assert.equal(await page.locator('#password').inputValue(), '');
  report.checks.push('switch to password disconnects session without restoring focus or writing');
  assert.equal(await page.locator('#multiline').inputValue().then(text => text.length), firstLength);
  report.version = context.browser().version(); report.success = true;
  console.log(name + (process.argv.includes('--open-only') ? ': native opening/heartbeat/invalidation passed; panel edit not exercised' : ': native end-to-end passed'));
} catch (error) { report.success = false; report.failure = error.message; console.error(error.message); process.exitCode = 1; }
finally { writeFileSync(path.join(qa, 'report.json'), JSON.stringify(report, null, 2)); await context?.close(); await new Promise(resolve => server.close(resolve)); }
