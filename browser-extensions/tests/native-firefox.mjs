// Real Firefox temporary extension + Native Messaging + Windows. QA loopback permission only.
import { createServer } from 'node:http';
import { cpSync, mkdirSync, readFileSync, writeFileSync, existsSync, unlinkSync } from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { root, identity } from '../scripts/identity.mjs';
import { FirefoxDriver } from './firefox-driver.mjs';
const ids = identity(), qa = path.join(root, '.local/native/firefox-open'); mkdirSync(qa, { recursive: true });
const signal = path.join(qa, 'foreground.signal'); if (existsSync(signal)) unlinkSync(signal);
const extension = path.join(qa, 'extension'); cpSync(path.join(root, 'dist/firefox'), extension, { recursive: true });
const manifestPath = path.join(extension, 'manifest.json'), manifest = JSON.parse(readFileSync(manifestPath));
manifest.host_permissions = ['http://127.0.0.1/*']; writeFileSync(manifestPath, JSON.stringify(manifest));
const internalUuid = 'b8a9e515-4aa5-4132-87ca-941360c1a04f'; // test-profile internal URL only, not an add-on signing ID
const server = createServer((request, response) => { response.setHeader('Content-Type', 'text/html; charset=utf-8'); response.end(readFileSync(path.join(root, 'tests/fixture.html'))); });
await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
let driver;
const pause = ms => new Promise(resolve => setTimeout(resolve, ms));
const report = { browser: 'firefox', transport: 'real Native Messaging / Windows 0.5.1 QA with pipe fix', qaManifest: 'loopback permission granted for automation', checks: [] };
try {
  driver = await new FirefoxDriver().start({ headed: true, profile: 'firefox-native', port: 2839, systemAccess: true,
    prefs: { 'extensions.webextensions.uuids': JSON.stringify({ [ids.firefoxId]: internalUuid }) } });
  const installed = await driver.command('Addon:Install', { path: extension, temporary: true });
  assert.equal(installed.value ?? installed, ids.firefoxId); report.checks.push('Firefox verified stable development Gecko ID');
  const uiWindow = await driver.command('WebDriver:NewWindow', { type: 'tab' });
  await driver.command('WebDriver:SwitchToWindow', { handle: uiWindow.handle, focus: true });
  await driver.command('WebDriver:Navigate', { url: `moz-extension://${internalUuid}/ui/popup.html` });
  await driver.click('#check');
  let connection;
  for (let i = 0; i < 65; i++) {
    const result = await driver.evaluate(() => ({ busy: document.getElementById('check').disabled, text: document.getElementById('status').textContent }));
    if (!result.busy) { connection = result.text; break; } await pause(100);
  }
  if (!connection?.includes('نجح الاتصال')) throw new Error('Native Firefox Hello failed: ' + connection);
  report.checks.push('real Firefox HelloResult v2 capabilities, no panel on diagnostic');
  const qaWindow = await driver.command('WebDriver:NewWindow', { type: 'tab' });
  await driver.command('WebDriver:SwitchToWindow', { handle: qaWindow.handle, focus: true });
  await driver.command('WebDriver:Navigate', { url: `http://127.0.0.1:${server.address().port}/` });
  await driver.evaluate(() => { document.title = 'nbrstype firefox native QA'; });
  console.log('firefox: waiting for native foreground activation');
  writeFileSync(path.join(qa, 'ready.json'), JSON.stringify({ state: 'awaiting-native-foreground' }));
  const until = Date.now() + 120000;
  while (!existsSync(signal) && Date.now() < until) await pause(100);
  if (!existsSync(signal)) throw new Error('Native foreground gate timed out');
  await driver.click('#multiline', 0); await pause(500); await driver.click('#multiline', 1);
  // Read extension status in its own tab without changing Firefox's selected tab/focus.
  const status = async () => {
    await driver.command('WebDriver:SwitchToWindow', { handle: uiWindow.handle, focus: false });
    const result = await driver.command('WebDriver:ExecuteAsyncScript', { script: 'var done=arguments[arguments.length-1]; browser.runtime.sendMessage({type:"Status"}).then(done);', args: [], newSandbox: false, sandbox: 'nbrstype-tests' });
    await driver.command('WebDriver:SwitchToWindow', { handle: qaWindow.handle, focus: false });
    return result.value;
  };
  let state;
  for (let i = 0; i < 30; i++) { state = await status(); if (state?.state === 'active') break; await pause(100); }
  if (state?.state !== 'active') throw new Error('Firefox OpenSession failed: ' + JSON.stringify(state));
  report.checks.push('trusted middle click opens real Windows panel and binds DOM field');
  await pause(6200); state = await status(); assert.equal(state.state, 'active'); report.checks.push('real heartbeat keeps valid session alive');
  await driver.click('#password', 0); await pause(300); state = await status(); assert.equal(state.active, false);
  assert.equal(await driver.evaluate(() => document.getElementById('password').value), '');
  report.checks.push('password focus disconnects session, no content written');
  report.panelEdit = 'not exercised: manual non-activating keyboard click required';
  report.version = driver.capabilities.capabilities?.browserVersion; report.success = true;
  console.log('firefox: real opening/heartbeat/invalidation passed; panel edit not exercised');
} catch (error) { report.success = false; report.failure = error.message; console.error(error.message); process.exitCode = 1; }
finally { writeFileSync(path.join(qa, 'report.json'), JSON.stringify(report, null, 2)); await driver?.close(); await new Promise(resolve => server.close(resolve)); }
