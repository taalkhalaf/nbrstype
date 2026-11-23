// Real installed browser DOM/editing engines. Native transport is explicitly mocked in this suite.
import { chromium } from 'playwright-core';
import { readFileSync, mkdirSync, writeFileSync, existsSync } from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { root } from '../scripts/identity.mjs';
import { gestureTests } from './gestures.mjs';
const browsers = {
  chrome: 'C:/Program Files/Google/Chrome/Application/chrome.exe',
  edge: 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
  brave: 'C:/Program Files/BraveSoftware/Brave-Browser/Application/brave.exe'
};
const requested = process.argv.slice(2).filter(arg => !arg.startsWith('--'));
const report = [];
export async function domTests(page, evaluate = fn => page.evaluate(fn)) {
  const result = await evaluate(() => {
    const results = [], F = Nbrs.fields;
    const check = (name, predicate) => { if (!predicate) throw new Error(name); results.push(name); };
    const node = document.getElementById('multiline'); node.focus();
    const target = new F.FieldTarget(node);
    node.value = 'ABC'; node.setSelectionRange(1, 2);
    check('Arabic English Unicode selection replacement', target.apply({ operation: 'InsertText', text: 'ع😀é' }).success && node.value === 'Aع😀éC');
    check('native undo', document.execCommand('undo') && node.value === 'ABC');
    node.setSelectionRange(3, 3);
    check('multiline InsertText is one edit without submit', target.apply({ operation: 'InsertText', text: '\nEnglish\nعربي 😀' }).success && node.value === 'ABC\nEnglish\nعربي 😀' && !window.submissions);
    check('undo whole multiline operation', document.execCommand('undo') && node.value === 'ABC');
    node.value = 'A👨‍👩‍👧‍👦'; node.setSelectionRange(node.value.length, node.value.length);
    check('grapheme Backspace', target.apply({ operation: 'Backspace' }).success && node.value === 'A');
    check('Enter is a line break', target.apply({ operation: 'Enter' }).success && node.value === 'A\n' && !window.submissions);
    const input = document.getElementById('plain'); input.focus(); input.value = 'ABC'; input.setSelectionRange(1, 2);
    const single = new F.FieldTarget(input);
    check('input InsertText selection', single.apply({ operation: 'InsertText', text: 'ع😀' }).success && input.value === 'Aع😀C');
    const before = input.value;
    check('single line rejects multiline atomically', single.apply({ operation: 'InsertText', text: 'first\nsecond' }).code === 'UnsupportedOperation' && input.value === before);
    check('single line Enter never submits', single.apply({ operation: 'Enter' }).code === 'UnsupportedOperation' && input.value === before && !window.submissions);
    input.maxLength = 1;
    check('maxlength rejects without partial write', single.apply({ operation: 'InsertText', text: 'Long' }).code === 'Rejected' && input.value === before); input.removeAttribute('maxlength');
    for (const id of ['password', 'otp', 'payment', 'read-only', 'disabled', 'number', 'masked', 'login-user', 'rich', 'role-only']) check('excluded ' + id, !F.eligible(document.getElementById(id)));
    const search = document.getElementById('search'); search.focus();
    check('field switch invalidates original', !single.valid());
    input.focus(); input.type = 'password';
    check('type change to password invalidates', !single.valid()); input.type = 'text';
    input.focus(); input.remove(); check('removed element invalidates', !single.valid()); document.querySelector('#safe-form').prepend(input);
    const ce = document.getElementById('editable'), editable = new F.FieldTarget(ce);
    check('plain contenteditable eligible', editable.focusForGesture()); editable.select(1, 2);
    check('simple contenteditable insert selection', editable.apply({ operation: 'InsertText', text: 'ع😀' }).success && ce.textContent === 'Aع😀C');
    check('contenteditable native undo', document.execCommand('undo') && ce.textContent === 'ABC');
    editable.select(3, 3); check('contenteditable Backspace', editable.apply({ operation: 'Backspace' }).success && ce.textContent === 'AB');
    check('contenteditable multiline scope enforced', editable.apply({ operation: 'Enter' }).code === 'UnsupportedOperation');
    const shadow = document.querySelector('#shadow').shadowRoot.querySelector('input'); shadow.focus();
    check('open shadow focus and insertion', new F.FieldTarget(shadow).apply({ operation: 'InsertText', text: 'ظل' }).success && shadow.value === 'ظل');
    search.focus(); const guarded = new F.FieldTarget(search);
    search.addEventListener('beforeinput', () => document.getElementById('password').focus(), { once: true });
    check('synchronous beforeinput focus redirection cannot edit', guarded.apply({ operation: 'InsertText', text: 'blocked' }).code === 'FieldInvalid' && search.value === '' && document.getElementById('password').value === '');
    node.focus(); node.addEventListener('input', () => { node.value = 'changed by site'; }, { once: true });
    check('unknown site mutation never claims successful ack', target.apply({ operation: 'InsertText', text: 'X' }).unknown === true);
    return results;
  });
  return result;
}
if (process.argv[1] && path.resolve(process.argv[1]) === path.resolve(new URL(import.meta.url).pathname.replace(/^\/(\w:)/, '$1'))) {
  for (const [name, executablePath] of Object.entries(browsers)) {
    if (requested.length && !requested.includes(name)) continue;
    if (!existsSync(executablePath)) { report.push({ browser: name, available: false }); continue; }
    const browser = await chromium.launch({ executablePath, headless: !process.argv.includes('--headed') });
    try {
      const page = await browser.newPage();
      await page.setContent(readFileSync(path.join(root, 'tests/fixture.html'), 'utf8'));
      for (const script of ['shared/protocol.js', 'shared/fields.js']) await page.addScriptTag({ path: path.join(root, 'src', script) });
      const tests = await domTests(page);
      await page.setContent(readFileSync(path.join(root, 'tests/fixture.html'), 'utf8'));
      for (const script of ['shared/protocol.js', 'shared/fields.js']) await page.addScriptTag({ path: path.join(root, 'src', script) });
      tests.push(...await gestureTests({ evaluate: fn => page.evaluate(fn), inject: content => page.addScriptTag({ content }),
        click: (selector, button) => page.locator(selector).click({ button: button === 1 ? 'middle' : 'left', force: true }), wait: ms => page.waitForTimeout(ms), escape: () => page.keyboard.press('Escape') }));
      assert.ok(tests.length >= 25);
      const item = { browser: name, version: browser.version(), transport: 'mocked / DOM engine real', passed: tests.length, tests };
      report.push(item); console.log(`${name}: ${tests.length} DOM checks passed`);
    } finally { await browser.close(); }
  }
  mkdirSync(path.join(root, '.local'), { recursive: true });
  writeFileSync(path.join(root, '.local/dom-report.json'), JSON.stringify(report, null, 2));
}
