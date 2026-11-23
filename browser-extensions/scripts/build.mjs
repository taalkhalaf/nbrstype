import { mkdirSync, readFileSync, writeFileSync, copyFileSync, cpSync, mkdtempSync } from 'node:fs';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { root, identity } from './identity.mjs';
const ids = identity();
const read = file => readFileSync(path.join(root, 'src', file), 'utf8');
const bundle = files => files.map(read).join('\n');
const common = {
  manifest_version: 3, name: 'nbrstype · Development', version: '0.1.0',
  description: 'Open the existing nbrstype Windows keyboard with a middle click in an eligible web field.',
  permissions: ['nativeMessaging', 'storage', 'scripting', 'activeTab'],
  optional_host_permissions: ['http://*/*', 'https://*/*'],
  action: { default_popup: 'ui/popup.html', default_title: 'nbrstype', default_icon: { 32: 'icons/32.png', 128: 'icons/128.png' } },
  options_ui: { page: 'ui/popup.html', open_in_tab: true }, icons: { 32: 'icons/32.png', 128: 'icons/128.png' },
  content_security_policy: { extension_pages: "script-src 'self'; object-src 'none'" }
};
for (const browser of ['chromium', 'firefox']) {
  const out = path.join(root, 'dist', browser);
  mkdirSync(path.join(out, 'ui'), { recursive: true }); mkdirSync(path.join(out, 'icons'), { recursive: true });
  const manifest = browser === 'chromium' ? { ...common, minimum_chrome_version: '120', key: ids.chromiumPublicKey, background: { service_worker: 'background.js' } } :
    { ...common, background: { scripts: ['background.js'] }, browser_specific_settings: { gecko: { id: ids.firefoxId, strict_min_version: '128.0', data_collection_permissions: { required: ['none'] } } } };
  writeFileSync(path.join(out, 'manifest.json'), JSON.stringify(manifest, null, 2) + '\n');
  writeFileSync(path.join(out, 'background.js'), bundle(['shared/protocol.js', 'shared/session.js', 'background.js']));
  writeFileSync(path.join(out, 'content.js'), bundle(['shared/protocol.js', 'shared/fields.js', 'content.js']));
  for (const file of ['popup.html', 'popup.css', 'popup.js']) copyFileSync(path.join(root, 'src/ui', file), path.join(out, 'ui', file));
  for (const size of [32, 128]) copyFileSync(path.join(root, `../src/NbrsType/Assets/brand-${size}.png`), path.join(out, 'icons', `${size}.png`));
  if (process.argv.includes('--package')) {
    const destination = path.join(root, '../artifacts/browser-extensions/0.1.0'); mkdirSync(destination, { recursive: true });
    const result = spawnSync('python', [path.join(root, 'scripts/package.py'), out, path.join(destination, `nbrstype-extension-0.1.0-${browser}-development.zip`)], { encoding: 'utf8' });
    if (result.status !== 0) throw new Error(result.stderr || 'Packaging failed');
  }
}
if (process.argv.includes('--package')) {
  mkdirSync(path.join(root, '.local'), { recursive: true });
  const staging = mkdtempSync(path.join(root, '.local/development-kit-'));
  const kitRoot = path.join(staging, 'browser-extensions'); mkdirSync(kitRoot, { recursive: true });
  for (const directory of ['src', 'scripts', 'tests', 'identity', 'dist']) {
    cpSync(path.join(root, directory), path.join(kitRoot, directory), { recursive: true });
  }
  for (const file of ['package.json', 'package-lock.json', '.gitignore', 'README.md', 'TEST_REPORT.md', 'WINDOWS_INTEGRATION_BLOCKERS.md', 'FUTURE_FEATURES.md'])
    copyFileSync(path.join(root, file), path.join(kitRoot, file));
  copyFileSync(path.join(root, '../BROWSER_INTEGRATION.md'), path.join(staging, 'BROWSER_INTEGRATION.md'));
  const assets = path.join(staging, 'src/NbrsType/Assets'); mkdirSync(assets, { recursive: true });
  for (const size of [32, 128]) copyFileSync(path.join(root, `../src/NbrsType/Assets/brand-${size}.png`), path.join(assets, `brand-${size}.png`));
  writeFileSync(path.join(staging, 'START-HERE.txt'), 'nbrstype Browser Extensions 0.1.0 DEVELOPMENT ONLY\n\nLoad browser-extensions/dist/chromium unpacked in Chrome/Edge/Brave.\nLoad browser-extensions/dist/firefox/manifest.json as a temporary Firefox add-on.\nRegister the actual corrected Windows app folder with browser-extensions/scripts/Register-NativeHost.ps1.\nRead browser-extensions/README.md and TEST_REPORT.md before claiming full compatibility.\nThe original Windows 0.5.1 payload needs the documented pipe fix. A separate windows-qa folder is supplied beside the archives in the workspace.\nNo store publishing or Firefox signature is included.\n');
  const destination = path.join(root, '../artifacts/browser-extensions/0.1.0/nbrstype-browser-extensions-0.1.0-development-kit.zip');
  const result = spawnSync('python', [path.join(root, 'scripts/package.py'), staging, destination], { encoding: 'utf8' });
  if (result.status !== 0) throw new Error(result.stderr || 'Development kit packaging failed');
}
console.log(`Built development 0.1.0 · Chromium ${ids.chromiumId} · Firefox ${ids.firefoxId}`);
