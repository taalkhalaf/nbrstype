(() => {
  'use strict';
  const api = globalThis.browser ?? globalThis.chrome, $ = id => document.getElementById(id);
  let currentOrigin = null;
  const messages = {
    NotConfigured: 'مضيف المتصفح غير مسجّل.', Unauthorized: 'لم يقبل المضيف هوية الإضافة أو المتصفح.',
    ApplicationUnavailable: 'تطبيق Windows غير متاح؛ شغّله وفعّل التكامل.', Disabled: 'التكامل معطّل في تطبيق Windows.',
    NoEligibleTarget: 'لم يتوفر حقل نشط صالح. اضغط الزر الأوسط داخل الحقل مجددًا.', Busy: 'توجد جلسة أخرى نشطة.',
    FieldInvalid: 'انتهت صلاحية الحقل. افتح جلسة جديدة من الحقل.', ConnectionClosed: 'انقطع الاتصال أو تعذر بدء المضيف.',
    UnsupportedVersion: 'إصدار التطبيق لا يوافق البروتوكول v2.', UnsupportedCapabilities: 'قدرات التطبيق غير متوافقة.',
    InvalidMessage: 'استجابة المضيف غير صالحة.', SitePermission: 'تعذر تفعيل أحد المواقع.'
  };
  function show(status) {
    $('status').textContent = status.active ? 'متصل · جلسة حقل نشطة' : status.state === 'checked' ?
      'نجح الاتصال والتفاوض الآن؛ أُغلق اتصال الفحص.' : status.state === 'verified' ? 'نجح تفاوض v2؛ جارٍ فتح الجلسة.' :
      messages[status.code] ?? 'لا توجد جلسة اتصال نشطة.';
  }
  async function sites() {
    const permissions = await api.permissions.getAll(); $('sites').replaceChildren();
    for (const origin of (permissions.origins ?? []).filter(value => /^https?:\/\//.test(value))) {
      const item = document.createElement('li'), label = document.createElement('span'), remove = document.createElement('button');
      label.textContent = origin; remove.textContent = 'إزالة'; remove.setAttribute('aria-label', 'إزالة ' + origin);
      remove.addEventListener('click', async () => { await api.permissions.remove({ origins: [origin] }); await sites(); });
      item.append(label, remove); $('sites').append(item);
    }
  }
  function grant(origins) {
    // Call request in the click's user-activation task, before any await.
    api.permissions.request({ origins }).then(async granted => {
      $('notice').textContent = granted ? 'تم السماح. عد إلى الصفحة واضغط الزر الأوسط داخل حقل مؤهل؛ أعد تحميلها إذا لزم.' : 'لم تُمنح صلاحية الموقع.';
      await sites();
    }).catch(() => { $('notice').textContent = 'تعذر منح الصلاحية لهذا الموقع.'; });
  }
  $('check').addEventListener('click', async () => {
    $('check').disabled = true; $('status').textContent = 'جارٍ الاتصال بتطبيق Windows…';
    try { show(await api.runtime.sendMessage({ type: 'CheckConnection' })); }
    catch { $('status').textContent = 'تعذر الاتصال بخلفية الإضافة.'; }
    finally { $('check').disabled = false; }
  });
  $('middle').addEventListener('change', () => api.storage.local.set({ middleEnabled: $('middle').checked }));
  $('grant-current').addEventListener('click', () => { if (currentOrigin) grant([currentOrigin]); });
  $('grant-all').addEventListener('click', () => grant(['http://*/*', 'https://*/*']));
  $('grant-site').addEventListener('click', () => {
    try { const url = new URL($('site').value); if (!['http:', 'https:'].includes(url.protocol)) throw new Error(); grant([url.protocol + '//' + url.hostname + '/*']); }
    catch { $('notice').textContent = 'أدخل عنوان موقع HTTP أو HTTPS صالحًا.'; }
  });
  Promise.all([api.storage.local.get({ middleEnabled: true }), api.runtime.sendMessage({ type: 'Status' }), sites(), api.tabs.query({ active: true, currentWindow: true })])
    .then(([settings, status, , tabs]) => {
      $('middle').checked = settings.middleEnabled; show(status);
      if (/^https?:\/\//.test(tabs[0]?.url ?? '')) { const url = new URL(tabs[0].url); currentOrigin = url.protocol + '//' + url.hostname + '/*'; $('current').textContent = url.hostname; $('grant-current').disabled = false; }
      else $('current').textContent = 'يمكن إضافة موقع أدناه. صفحات المتصفح الداخلية غير مدعومة.';
    }).catch(() => { $('notice').textContent = 'تعذر قراءة إعدادات الإضافة.'; });
})();
