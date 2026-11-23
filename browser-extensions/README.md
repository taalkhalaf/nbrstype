# nbrstype Browser Extensions — تطوير 0.1.0

إضافتان من مصدر مشترك: Chromium لـChrome/Edge/Brave، وFirefox بخلفية حدثية. تستخدمان لوحة Windows الحالية، ولا تحتويان لوحة أخرى أو مخزن عبارات أو محرك لغة. هذا تسليم تطوير محلي؛ لا توجد إضافة منشورة أو موقعة في متجر، ولا اعتماد شامل للمحررات أو المتصفحات.

## متطلبات الربط

- Windows ونسخة nbrstype الداعمة لعقد v2 في [BROWSER_INTEGRATION.md](../BROWSER_INTEGRATION.md).
- **مانع في حزم Windows 0.5.1 الأصلية:** اختلاف اسم Named Pipe بسبب الشرطة النهائية. صُحّح سطر واحد في المصدر، وأضيف اختبار انحدار. راجع [WINDOWS_INTEGRATION_BLOCKERS.md](WINDOWS_INTEGRATION_BLOCKERS.md). ناتج QA المصحح منفصل عن الحزم الرسمية.
- Node.js 22+ للبناء، PowerShell 7+ لسكربتات التسجيل، وPython 3 للتغليف فقط. `playwright-core` اعتماد تطوير لا يدخل الحزم ولا ينزّل متصفحات؛ يستعمل الاختبار نسخ المتصفحات المثبتة.

## البناء والحزم

من مجلد `browser-extensions`:

```powershell
npm ci
npm test
npm run build
npm run package
```

البناء نفسه بلا اعتماد على مكتبات تشغيل خارجية. ينتج `dist/chromium/` و`dist/firefox/`. ملفات ZIP وبصماتها في `../artifacts/browser-extensions/0.1.0/`. يفحص التغليف أسماء الملفات وكل بايت داخل الأرشيف مقابل مجلد البناء. لا تُرفق مفاتيح خاصة أو node_modules أو ملفات QA أو النصوص المكتوبة.

يحتوي `nbrstype-browser-extensions-0.1.0-development-kit.zip` الحزمتين والمصدر والاختبارات وسكربتات التسجيل والهوية العامة والعقد والتعليمات. توجد أيضًا `nbrstype-0.5.1-browser-qa-pipe-fix.zip` كتوزيعة Windows **QA فقط**: قورنت بالحزمة الأصلية وثبت أن الملف المختلف الوحيد هو `NbrsType.BrowserIntegration.dll` لتصحيح اسم القناة. لا تحتوي إعدادات/عبارات مستخدم أو تسجيلًا مثبتًا أو مثبّت Windows جديدًا، ولا تعد إصدارًا رسميًا. فكّها في مجلد مستقل ثم سجّل مسار ذلك المجلد.

## معرفات التطوير الحقيقية

مصدر الهوية `identity/development.json`:

| الحزمة | المعرف |
| --- | --- |
| Chromium، مثبت عبر DER public key في Manifest | `njibjolbekgminplhpmfgjnkodpappob` |
| Firefox، معرف Gecko مصرح به في Manifest | `{c5a9c1c5-bd07-4db2-a89c-c9153f0c263f}` |

وُلد زوج RSA فعلي؛ المفتاح العام محفوظ في المستودع، ومعرف Chromium مشتق من SHA-256 له. المفتاح الخاص محلي مهمل من Git وغير لازم لتحميل الحزمة غير المضغوطة. اختُبر أن المتصفح يعيد المعرف نفسه عند التحميل. معرف Firefox GUID محلي ثابت، وقَبِله Firefox في تثبيت مؤقت فعلي. هذه هويات تطوير، وليست معرفات متجر أو إثبات توقيع Mozilla. لا تستخدم قائمة السماح هذه للنشر النهائي، ولا تفترض أن معرف Edge Add-ons سيكون نفسه.

## التثبيت المحلي

### Chrome وEdge وBrave

1. افتح `chrome://extensions` أو `edge://extensions` أو `brave://extensions` في المتصفح المقصود.
2. فعّل وضع المطوّر، ثم **Load unpacked / تحميل إضافة غير مضغوطة**.
3. اختر `dist/chromium`؛ تحقق أن المعرف يطابق الجدول أعلاه.
4. افتح واجهة nbrstype من شريط الإضافات، وامنح الموقع المطلوب صلاحية الوصول. يمكن السماح لكل مواقع HTTP/HTTPS صراحةً؛ لا وصول شامل افتراضي.

لا تثبت ZIP كـCRX ولا تعطل سياسات المتصفح. لا تعدّل ملفك الشخصي الرئيسي لأجل مشغلات الاختبار؛ تستخدم المشغلات ملفات تعريف خاصة تحت `.local`.

### Firefox

1. افتح `about:debugging#/runtime/this-firefox`.
2. اختر **Load Temporary Add-on** ثم `dist/firefox/manifest.json`.
3. امنح صلاحية الموقع من واجهة الإضافة.

التثبيت المؤقت ينتهي عند إعادة تشغيل Firefox. التوزيع الدائم في النسخة العادية يحتاج توقيع Mozilla عبر AMO؛ ملفات هذا التسليم غير موقعة ولا تدعي جاهزية توزيع دائم. لا تُعطّل التحقق من التوقيع.

## تسجيل المضيف وربطه بالتطبيق

المسار هو مجلد **التطبيق الذي ستشغّله فعلًا**، ويجب أن يحتوي `nbrstype.exe` و`nbrstype-browser-host.exe`. لا يكفي وجود EXE في مجلد آخر:

```powershell
./scripts/Register-NativeHost.ps1 -InstallDirectory 'D:\path\to\nbrstype' -WhatIf
./scripts/Register-NativeHost.ps1 -InstallDirectory 'D:\path\to\nbrstype'
```

ينشئ السكربت ملف مضيف Chromium بــ`allowed_origins` وملف Firefox بــ`allowed_extensions` بجانب EXE. يكتب مفاتيح HKCU الرسمية في عرضَي 32/64؛ لا يطلب مديرًا ولا يعدّل المثبّت. مفاتيح Chrome وEdge وMozilla منفصلة. يستخدم Brave مرشح اكتشاف مفتاح Chrome؛ راجع نتيجة الفحص الحقيقي في [TEST_REPORT.md](TEST_REPORT.md)، ولا تخلط نجاح Hello بنجاح الإدراج.

يرفض السكربت الاستيلاء على تسجيل يشير إلى تثبيت آخر. للتبديل، أزل التسجيل المملوك للمجلد القديم أولًا. عند الإزالة يحذف القيمة المطابقة فقط، ثم المفتاح إذا أصبح خاليًا، ويحتفظ بملفات المضيف للمراجعة:

```powershell
./scripts/Register-NativeHost.ps1 -InstallDirectory 'D:\path\to\nbrstype' -Unregister
```

أعد تشغيل nbrstype بعد التسجيل، ثم فعّل **تكامل المتصفحات** من إعداداته. شغّل التطبيق قبل الاختبار؛ المضيف لا يشغّله تلقائيًا. اضغط «فحص الاتصال الآن»: النجاح يعني استلام HelloResult حقيقي ثم إغلاق منفذ الفحص، وليس وجود جلسة حقل نشطة.

للبيئة التجريبية المرفقة يمكن تسجيل `../artifacts/browser-extensions/0.1.0/windows-qa` وتشغيلها ببيانات مستقلة عبر `scripts/Windows-QA.ps1 -Action Start`. يعيد `-Action Restore` نسخة المستخدم التي كانت تعمل قبل الاختبار، دون تعديل بياناتها. لا تشغّل أكثر من نسخة nbrstype؛ للتطبيق mutex واحد للمستخدم.

## الاستخدام والنطاق

- اضغط الزر الأوسط داخل `input type=text/search` أو `textarea` مؤهل. تُفتح لوحة Windows الموجودة، وتظل الكتابة عبر جلسة الحقل.
- يحتفظ الضغط الأوسط بالتحديد القائم داخل الحقل. إن لم يكن نشطًا، يُركّز بناءً على الإيماءة فقط. لا تعيد الإضافة التركيز بعد مغادرة الحقل.
- `InsertText` يستبدل التحديد مرة واحدة. في textarea تدعم العملية نفسها الأسطر المتعددة، مع تطبيع CRLF/CR إلى LF وفق HTML. لا تتولد ضغطات Enter ولا submit. Enter نفسه فاصل سطر في textarea فقط.
- Backspace يحذف التحديد أو الوحدة الكتابية السابقة عبر `Intl.Segmenter`. تدعم العربية والرموز المركبة وemoji وZWJ.
- `contenteditable` المدعوم محدود بجذر بسيط أحادي السطر، أبناؤه عقد نص فقط؛ يدعم الإدراج والحذف والتحديد والتراجع المثبت بالاختبار. لا Enter ولا عبارة متعددة الأسطر فيه، ولا ادعاء بدعم ProseMirror/Monaco/CodeMirror/Slate/Lexical أو محررات rich text.
- يستخدم الإدراج محرك تحرير المتصفح `execCommand` مع فحص قيمة النتيجة والتحديد. الواجهة متقادمة؛ لا يوجد fallback إلى الحافظة أو تعيين value صامت، ولا ادعاء بأن كل موقع أو React editor سيقبل العملية. إذا عدّل الموقع النص أثناء الحدث أو تعذرت معرفة النتيجة تُغلق الجلسة بلا إقرار نجاح أو إعادة تلقائية.
- تُستبعد كلمات المرور وOTP والدفع والحقول المعطلة/المخفية/readonly والمقنعة، ونماذج الدخول المعروفة. التصنيف من السمات والسياق قبل قراءة القيم؛ لا يمكن كشف كل سر غير موسوم. يمكن إزالة صلاحية الموقع بالكامل.
- يبقى العنصر الذي عُرف كحقل كلمة مرور مستبعدًا في المستند حتى لو أُظهر كنص وأزيلت تسميته. تغير نوع الحقل أثناء الجلسة أو إزالته وإعادته يتطلب إيماءة جديدة، ولا يعيد صلاحية الجلسة القديمة.
- يدعم Shadow DOM المفتوح للحقول النصية. الإطارات ذات URL HTTP/HTTPS وصلاحية نطاقها قابلة للحقن؛ `about:blank/srcdoc` والإطارات opaque/Shadow DOM المغلق خارج الاعتماد الحالي. لا محتوى في شريط العنوان أو صفحات المتصفح المحمية أو PDF/canvas editors.
- خارج الحقول المؤهلة لا تمنع الإضافة الضغط الأوسط أو التمرير/فتح الروابط. قد تستهلك الإيماءة داخل حقل مؤهل إذا كان التطبيق مغلقًا؛ الفشل لا يعيد تشغيل السلوك الافتراضي أو الإيماءة تلقائيًا.

## حماية الجلسة والخصوصية

مرجع DOM والتحديد وهوية المستند والإطار والتبويب تبقى محلية. يعاد فحص الحقل قبل كل عملية وHeartbeat، مع فحص التبويب/النافذة في الخلفية ثم فحص DOM المتزامن قبل التعديل. قطع منفذ المحتوى أو Native Messaging أو blur/removal/type change/navigation/tab/window change يبطل الجلسة. لا استعادة تركيز ولا جلسة قديمة تستأنف.

التسلسل يبدأ 1؛ يعاد إقرار آخر Edit مطابق من الذاكرة فقط دون تطبيقه، ويغلق رقم ذو فجوة أو محتوى مختلف. عند نتيجة مجهولة يُقطع النقل دون إقرار رفض مؤكد. لا v1 fallback أو SendInput أو لصق عام. لا ترسل الإضافة قيم الحقول أو URL أو HTML أو رسائل خطأ حرة إلى Windows. النص الجديد الذي اختاره المستخدم من اللوحة يأتي من Windows ويعالج مؤقتًا في الذاكرة فقط. لا سجلات نصوص أو مخزن محفوظات أو طلبات شبكة في المنتج أو جسر `window.postMessage` للموقع.

## الاختبارات وإعادة إنتاجها

```powershell
npm test
npm run test:browser
node tests/firefox-dom.mjs
node tests/native-diagnostics.mjs
node tests/native-chromium.mjs chrome --foreground-gate --open-only
node tests/native-chromium.mjs edge --foreground-gate --open-only
node tests/native-chromium.mjs brave --foreground-gate --open-only
node tests/native-firefox.mjs
```

تحتاج فحوص Native إلى تسجيل صحيح وتطبيق مفعّل. بوابة التركيز في المشغلات توقف الاختبار قبل الإيماءة حتى تُنشّط نافذة QA الحقيقية ثم ينشأ ملف `.local/native/<browser>-open/foreground.signal`. لا تتجاوز حماية HWND لإجبار النجاح. يتوقف مشغّل Firefox عند بوابة مماثلة؛ يحتاج Firefox 158 خيار WebDriver الموثق للوصول إلى صفحات الإضافة داخل ملف QA فقط. لا يغيّر توقيع الإضافات أو ملف المستخدم.

للفحص اليدوي من لوحة Windows نفسها، شغّل مشغّل Chromium دون `--open-only`؛ تكون إشارة التركيز في مجلد `<browser>` بدل `<browser>-open`. اضغط يدويًا حرفًا أو «QA multiline» من لوحة Windows دون تنشيطها، ودع المشغّل يتحقق من وصول النص إلى textarea ثم إبطال الجلسة عند الانتقال إلى كلمة مرور. يحفظ التقرير أسماء الفحوص فقط دون النص.

خادم HTTP المؤقت في مشغلات native يخدم fixture محليًا فقط ويُغلق بعدها؛ ليس قناة اتصال للتطبيق، ولا يدخل أي حزمة. بعض اختبارات DOM تحاكي منافذ الإضافة صراحةً؛ النتائج الحقيقية والمحاكاة مفصولة في TEST_REPORT.

## البنية والمرحلة التالية

`src/shared/protocol.js`: العقد والتحقق؛ `session.js`: دورة Native؛ `fields.js`: أهلية الحقل ومحوّل التحرير. `content.js` يملك المرجع والإيماءة؛ `background.js` يملك المصدر والاتصال والسياسات؛ `src/ui` واجهة صغيرة بنفس الأيقونة الحالية. ملفات Manifest تولّد لكل متصفح، دون نسخ محرك Windows.

قائمة الزر الأيمن، حفظ المحدد في Windows، استدعاء عبارة محفوظة مباشرة، تصحيح التخطيط، تحسين المسافات/الأسطر وتحويل الأرقام **غير منفذة** ولا أزرار لها. يمكن إعادة استخدام محوّل الحقل لاحقًا، لكن حفظ نص محدد يتطلب توسيع عقد متفقًا عليه يسمح صراحةً برسالة نص واردة، واستدعاء عبارة يحتاج معرف عبارة/عملية جديدة في Windows. لا تُرسل رسائل تخمينية عبر v2 ولا تنشأ قاعدة بيانات موازية.

تفاصيل المسؤوليات والطلبات التي تحتاج اتفاقًا قبل التنفيذ في [FUTURE_FEATURES.md](FUTURE_FEATURES.md).

مراجع: [Chromium manifest key](https://developer.chrome.com/docs/extensions/reference/manifest/key)، [Native Messaging](https://developer.chrome.com/docs/extensions/develop/concepts/native-messaging)، [Firefox Native Messaging](https://developer.mozilla.org/en-US/docs/Mozilla/Add-ons/WebExtensions/Native_messaging)، [Firefox signing](https://extensionworkshop.com/documentation/publish/signing-and-distribution-overview/)، [execCommand وحدود التراجع](https://developer.mozilla.org/en-US/docs/Web/API/Document/execCommand).
