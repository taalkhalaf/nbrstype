(() => {
  'use strict';
  const N = globalThis.Nbrs ??= {};
  const segmenter = new Intl.Segmenter(undefined, { granularity: 'grapheme' });
  const knownPasswords = new WeakSet();
  const sensitive = /(?:password|passwd|passcode|pin|otp|one.?time|verification|security.?code|credit|card.?number|cvv|cvc|iban|ssn|كلمة.?المرور|رمز.?التحقق|بطاقة|رقم.?سري)/i;
  const metadata = node => ['name', 'id', 'autocomplete', 'aria-label', 'placeholder'].map(k => node.getAttribute(k) ?? '').join(' ');
  function eligible(node) {
    if (!node || node.nodeType !== 1 || !node.isConnected || node.closest('[inert], [hidden], [aria-disabled="true"], [aria-readonly="true"]')) return false;
    if (node.tagName === 'INPUT' && node.type === 'password') knownPasswords.add(node);
    if (knownPasswords.has(node)) return false;
    if (node.matches(':disabled') || node.readOnly || sensitive.test(metadata(node)) ||
        /(?:^|\s)(?:current-password|new-password|one-time-code|cc-\S+|transaction-\S+)(?:\s|$)/i.test(node.autocomplete ?? '')) return false;
    const form = node.form ?? node.closest('form');
    if (form && (form.querySelector('input[type="password"], [autocomplete="one-time-code"], [autocomplete^="cc-"]') || sensitive.test(metadata(form)))) return false;
    if (node.closest('.ProseMirror, .monaco-editor, .cm-editor, [data-slate-editor], [data-lexical-editor]')) return false;
    const style = node.ownerDocument.defaultView.getComputedStyle(node);
    if (style.visibility !== 'visible' || style.display === 'none' || style.webkitTextSecurity && style.webkitTextSecurity !== 'none' || !node.getClientRects().length) return false;
    if (node.tagName === 'INPUT') return ['text', 'search'].includes(node.type);
    if (node.tagName === 'TEXTAREA') return true;
    // 0.1.0 deliberately supports only text-node, single-line editable roots.
    return node.isContentEditable && ['true', '', 'plaintext-only'].includes(node.getAttribute('contenteditable')) &&
      !node.parentElement?.isContentEditable && [...node.childNodes].every(child => child.nodeType === 3);
  }
  function targetFromPath(path) {
    for (const node of path) {
      if (node?.nodeType !== 1) continue;
      if (node.matches('a[href], button, select, [contenteditable="false"]')) return null;
      if (node.matches('input, textarea, [contenteditable]')) return eligible(node) ? node : null;
    }
    return null;
  }
  function activeElement(document) {
    let active = document.activeElement;
    while (active?.shadowRoot?.activeElement) active = active.shadowRoot.activeElement;
    return active;
  }
  function previousGrapheme(text, offset) {
    let previous = 0;
    for (const part of segmenter.segment(text)) { if (part.index >= offset) break; previous = part.index; }
    return previous;
  }
  class FieldTarget {
    constructor(node) { this.node = node; this.document = node.ownerDocument; this.editing = false; this.snapshot = null; }
    get control() { return this.node.tagName === 'INPUT' || this.node.tagName === 'TEXTAREA'; }
    valid() {
      return this.document === this.node.ownerDocument && this.document.hasFocus() && this.document.visibilityState === 'visible' &&
        eligible(this.node) && activeElement(this.document) === this.node && this.selection() !== null;
    }
    selection() {
      if (this.control) return typeof this.node.selectionStart === 'number' ? { start: this.node.selectionStart, end: this.node.selectionEnd, direction: this.node.selectionDirection } : null;
      const selection = this.node.getRootNode().getSelection?.() ?? this.document.getSelection();
      if (!selection || selection.rangeCount !== 1) return null;
      const range = selection.getRangeAt(0);
      if (!this.node.contains(range.startContainer) || !this.node.contains(range.endContainer)) return null;
      const prefix = this.document.createRange(); prefix.selectNodeContents(this.node); prefix.setEnd(range.startContainer, range.startOffset);
      const end = this.document.createRange(); end.selectNodeContents(this.node); end.setEnd(range.endContainer, range.endOffset);
      return { start: prefix.toString().length, end: end.toString().length, range: range.cloneRange() };
    }
    remember() { if (!this.valid()) return false; this.snapshot = this.selection(); return true; }
    focusForGesture() {
      if (!eligible(this.node)) return false;
      this.node.focus({ preventScroll: true });
      if (!this.control && !this.selection()) {
        const range = this.document.createRange(); range.selectNodeContents(this.node); range.collapse(false);
        const selection = this.document.getSelection(); selection.removeAllRanges(); selection.addRange(range);
      }
      return this.remember();
    }
    select(start, end) {
      if (this.control) { this.node.setSelectionRange(start, end); return; }
      const locate = offset => {
        for (const child of this.node.childNodes) { if (offset <= child.length) return [child, offset]; offset -= child.length; }
        return [this.node, this.node.childNodes.length];
      };
      const range = this.document.createRange(); range.setStart(...locate(start)); range.setEnd(...locate(end));
      const selection = this.document.getSelection(); selection.removeAllRanges(); selection.addRange(range);
    }
    apply(edit) {
      if (!this.valid()) return { success: false, code: 'FieldInvalid' };
      const node = this.node, selection = this.selection();
      let text = edit.operation === 'Enter' ? '\n' : edit.operation === 'InsertText' ? edit.text : '';
      if ((node.tagName === 'INPUT' || !this.control) && /[\r\n]/.test(text)) return { success: false, code: 'UnsupportedOperation' };
      // Textarea follows HTML newline normalization; never synthesize Enter keys.
      text = text.replace(/\r\n?/g, '\n');
      const before = this.control ? node.value : node.textContent;
      let start = selection.start, end = selection.end;
      if (edit.operation === 'Backspace' && start === end) start = previousGrapheme(before, start);
      const expected = before.slice(0, start) + text + before.slice(end);
      if (this.control && node.maxLength >= 0 && expected.length > node.maxLength) return { success: false, code: 'Rejected' };
      if (expected === before && start === end && !text) return { success: true, code: 'Applied' };
      const inputType = edit.operation === 'Backspace' ? 'deleteContentBackward' : edit.operation === 'Enter' ? 'insertLineBreak' : 'insertText';
      const event = new InputEvent('beforeinput', { bubbles: true, composed: true, cancelable: true, inputType, data: text || null });
      if (!node.dispatchEvent(event)) {
        return (this.control ? node.value : node.textContent) === before ? { success: false, code: 'Rejected' } : { unknown: true };
      }
      if (!this.valid()) return { success: false, code: 'FieldInvalid' };
      const current = this.selection();
      if ((this.control ? node.value : node.textContent) !== before || current.start !== selection.start || current.end !== selection.end) return { unknown: true };
      this.editing = true;
      try {
        this.select(start, end);
        // Browser editing engine keeps its native undo history. No value assignment or clipboard fallback.
        this.document.execCommand(edit.operation === 'Backspace' ? 'delete' : 'insertText', false, text);
        const after = this.control ? node.value : node.textContent;
        if (after !== expected || !this.valid()) return { unknown: true };
        this.snapshot = this.selection();
        return { success: true, code: 'Applied' };
      } catch { return { unknown: true }; }
      finally { this.editing = false; }
    }
  }
  N.fields = { eligible, targetFromPath, activeElement, previousGrapheme, FieldTarget };
})();
