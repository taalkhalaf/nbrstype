// Headless, real installed browsers and production native transport. No webpage or UI input.
import { chromium } from 'playwright-core';
import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { root, identity } from '../scripts/identity.mjs';
const paths = { chrome: 'C:/Program Files/Google/Chrome/Application/chrome.exe', edge: 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', brave: 'C:/Program Files/BraveSoftware/Brave-Browser/Application/brave.exe' };
const selected = process.argv.slice(2), results = [], ids = identity();
for (const [name, executablePath] of Object.entries(paths)) {
  if (selected.length && !selected.includes(name)) continue;
  const context = await chromium.launchPersistentContext(path.join(root, '.local/diagnostics', name), { executablePath, headless: true,
    ignoreDefaultArgs: ['--disable-extensions'], args: ['--enable-unsafe-extension-debugging', '--no-first-run', '--no-default-browser-check'] });
  try {
    const cdp = await context.browser().newBrowserCDPSession();
    const installed = await cdp.send('Extensions.loadUnpacked', { path: path.join(root, 'dist/chromium') });
    assert.equal(installed.id, ids.chromiumId);
    const worker = context.serviceWorkers()[0] ?? await context.waitForEvent('serviceworker');
    const result = await worker.evaluate(async () => {
      const statuses = [];
      const session = new Nbrs.NativeSession({ connect: () => chrome.runtime.connectNative('com.nbrstype.keyboard'), status: (state, code) => statuses.push({ state, code }) });
      const success = await session.start(true);
      return { success, state: session.state, statuses };
    });
    results.push({ browser: name, version: context.browser().version(), realNativeTransport: true, panelOpened: false, ...result });
    assert.equal(result.success, true, name + ' Hello failed');
    console.log(name + ': real native HelloResult negotiated and diagnostic port closed');
  } finally { await context.close(); }
}
mkdirSync(path.join(root, '.local'), { recursive: true });
writeFileSync(path.join(root, '.local/native-diagnostics.json'), JSON.stringify(results, null, 2));
