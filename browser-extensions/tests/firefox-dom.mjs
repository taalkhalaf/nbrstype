import { readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { FirefoxDriver } from './firefox-driver.mjs';
import { domTests } from './browser.mjs';
import { root } from '../scripts/identity.mjs';
import { gestureTests } from './gestures.mjs';
const driver = await new FirefoxDriver().start({ headed: process.argv.includes('--headed') });
try {
  console.log('Firefox session', driver.capabilities.capabilities?.browserVersion);
  const opened = await driver.command('WebDriver:NewWindow', { type: 'tab' });
  await driver.command('WebDriver:SwitchToWindow', { handle: opened.handle, focus: true });
  const fixture = readFileSync(path.join(root, 'tests/fixture.html'), 'utf8');
  await driver.command('WebDriver:Navigate', { url: 'data:text/html;charset=utf-8,' + encodeURIComponent(fixture) });
  for (const file of ['shared/protocol.js', 'shared/fields.js']) await driver.evaluate(readFileSync(path.join(root, 'src', file), 'utf8'));
  const tests = await domTests(null, fn => driver.evaluate(fn));
  await driver.command('WebDriver:Navigate', { url: 'data:text/html;charset=utf-8,' + encodeURIComponent(fixture) });
  for (const file of ['shared/protocol.js', 'shared/fields.js']) await driver.evaluate(readFileSync(path.join(root, 'src', file), 'utf8'));
  tests.push(...await gestureTests({ evaluate: fn => driver.evaluate(fn), inject: content => driver.evaluate(content),
    click: (selector, button) => driver.click(selector, button), wait: ms => new Promise(resolve => setTimeout(resolve, ms)),
    escape: () => driver.command('WebDriver:PerformActions', { actions: [{ type: 'key', id: 'escape', actions: [{ type: 'keyDown', value: '\uE00C' }, { type: 'keyUp', value: '\uE00C' }] }] }) }));
  const report = { browser: 'firefox', capabilities: driver.capabilities, transport: 'mocked / DOM engine real', passed: tests.length, tests };
  writeFileSync(path.join(root, '.local/firefox-dom-report.json'), JSON.stringify(report, null, 2));
  console.log(`firefox: ${tests.length} DOM checks passed`);
} finally { await driver.close(); }
