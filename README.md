<p align="center">
  <img src="docs/banner.png" alt="Disk & RAM Cleaner" width="100%">
</p>

<p align="center">
  <img src="https://img.shields.io/github/v/release/mohamedmajid91/DiskCleaner?label=version" alt="version">
  <img src="https://img.shields.io/github/downloads/mohamedmajid91/DiskCleaner/total?label=downloads" alt="downloads">
  <img src="https://img.shields.io/badge/platform-Windows%2010%2F11-blue" alt="platform">
  <img src="https://img.shields.io/badge/.NET-10-512BD4" alt="dotnet">
  <img src="https://img.shields.io/badge/license-MIT-green" alt="license">
</p>

<div dir="rtl">

# Disk & RAM Cleaner

برنامج لصيانة نظام ويندوز يدعم اللغتين العربية والإنجليزية. يتولى البرنامج تنظيف ملفات التخزين المؤقت وتحرير الذاكرة والبحث عن الملفات الكبيرة والمكررة، كما يتيح إدارة برامج بدء التشغيل والعمليات والخدمات، وإزالة البرامج مع بقاياها، وجدولة تنظيف أسبوعي تلقائي.

يأتي البرنامج في ملف تنفيذي واحد لا يحتاج إلى تثبيت.

المطور: Mohammed Majid

## المزايا

| القسم | الوصف |
|---|---|
| الرئيسية | عرض حالة القرص والذاكرة والمعالج، ورسم بياني مباشر لاستخدام المعالج، ومساحة كل قرص، وخيار التسريع |
| التنظيف | تحليل وحذف 15 فئة من ملفات التخزين المؤقت، من بينها جميع ملفات تعريف Chrome و Edge و Brave وتقارير الأعطال وذاكرة تحسين التسليم |
| تحرير الذاكرة | تحرير ذاكرة التخزين المؤقت، مع وضع تلقائي اختياري يعمل عند تجاوز الاستخدام 85% |
| الملفات الكبيرة | البحث عن أكبر الملفات في أي قرص مع عرض التقدم وإمكانية الإيقاف |
| الملفات المكررة | كشف الملفات المكررة بالمقارنة على ثلاث مراحل: الحجم ثم بصمة سريعة ثم بصمة SHA-256 كاملة |
| الحذف الإجباري | حذف الملفات والمجلدات المقفلة بإغلاق البرامج التي تستخدمها وأخذ ملكيتها، وما يتعذر حذفه يحذف عند إعادة التشغيل، مع حماية مجلدات النظام |
| إزالة البرامج | إزالة البرنامج وبقاياه في السجل والملفات مع إنشاء نسخة احتياطية مسبقة |
| بدء التشغيل | تفعيل وتعطيل البرامج التي تعمل مع بدء النظام مع إمكانية التراجع |
| العمليات | عرض العمليات الأعلى استهلاكا للمعالج والذاكرة، وإنهاؤها، وتغيير أولويتها، وعرض خطة الطاقة الحالية |
| الخدمات والمهام المجدولة | تشغيل الخدمات وإيقافها وتغيير نوع تشغيلها مع حماية الخدمات الأساسية، وإدارة المهام المجدولة |
| المستخدمون والمجموعات | إدارة الحسابات المحلية وعضوية المجموعات مع منع إقفال الحساب الحالي |
| الجدولة | تنظيف أسبوعي تلقائي عبر مجدول المهام دون إفراغ سلة المحذوفات |
| السجل | سجل عمليات التنظيف وإجمالي المساحة المحررة |

مزايا إضافية:
- التبديل الفوري بين العربية والإنجليزية مع انعكاس كامل للواجهة من اليمين إلى اليسار
- مظهر داكن في جميع الأقسام
- ترتيب الأعمدة، وقائمة سياقية لفتح موقع الملف أو نسخ مساره
- تشغيل نسخة واحدة فقط من البرنامج، وعند فتحه مرة أخرى تظهر النافذة المفتوحة
- أيقونة في منطقة الإشعارات
- إنشاء نقطة استعادة قبل التنظيف
- تحديث ذاتي لا يثبت إلا بعد التحقق من بصمة SHA-256
- تشغيل صامت من سطر الأوامر: `DiskCleaner.exe /clean /silent`

## الأمان

- لا يمس البرنامج الملفات الشخصية مثل التنزيلات والمستندات وسطح المكتب والصور والمفضلة وكلمات المرور
- تطابق بقايا البرامج بالاسم الكامل فقط، ولا يحدد مسبقا سوى مجلد البرنامج نفسه ومدخل إزالته
- تنقل المجلدات إلى مجلد عزل بدلا من حذفها، ولا يحذف أي مفتاح من السجل إلا بعد نجاح تصديره إلى ملف .reg
- يتجاوز فحص الملفات الكبيرة والمكررة مجلدات النظام، ويبقي حذف المكررات نسخة واحدة على الأقل
- عمليات النظام وخدماته الأساسية محمية، ولا يمكن حذف الحساب الحالي أو تعطيله أو حذف آخر حساب مسؤول
- لا يفرغ التنظيف التلقائي أو الصامت سلة المحذوفات

## طريقة التشغيل

1. تنزيل الملف `DiskCleaner.exe` من [أحدث إصدار](../../releases/latest)
2. تشغيل الملف والموافقة على طلب صلاحيات المسؤول
3. عند ظهور نافذة SmartScreen يختار المستخدم More info ثم Run anyway، لأن البرنامج غير موقع رقميا

لا يتطلب البرنامج تثبيت .NET، فجميع المكونات مضمنة في الملف.

### التحقق من سلامة الملف

يقارن ناتج الأمر التالي بمحتوى الملف `DiskCleaner.exe.sha256`:

</div>

```powershell
(Get-FileHash .\DiskCleaner.exe -Algorithm SHA256).Hash
```

<div dir="rtl">

## البناء من المصدر

يتطلب البناء وجود .NET 10 SDK:

</div>

```powershell
dotnet publish src/DiskCleaner.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

<div dir="rtl">

كما يمكن نشر إصدار جديد بدفع وسم يبدأ بالحرف v، فيتولى GitHub Actions بناءه ونشره تلقائيا.

### هيكل المشروع

</div>

```
src/
  Core/       Cleaner, DuplicateFinder, ForceDeleter, LargeFilesFinder, NativeMemory,
              PowerPlan, ProcessMonitor, SafePaths, ScheduledTasks, Scheduler,
              ServiceManager, StartupManager, SystemInfo, Uninstaller, UserManager
  Services/   AppSettings, AtomicFile, History, Localization, Logger, Updater
  UI/         MainForm, Theme, InputDialog
  Program.cs, Cli.cs, App.cs
old/          The original PowerShell version
```

---

## English

Disk & RAM Cleaner is a Windows maintenance tool available in Arabic and English. It cleans cache files, frees memory, finds large and duplicate files, manages startup programs, processes, services, scheduled tasks and local users, uninstalls programs together with their leftovers, deletes locked files, and runs a weekly automatic cleanup. It ships as a single self-contained executable and requires no installation.

Personal files are never touched. Uninstall leftovers are moved to quarantine and registry keys are exported before deletion. Core Windows processes, services and the signed-in account are protected, and updates are installed only after their SHA-256 hash is verified.

Download the latest version from the [releases page](../../releases/latest). Building from source requires the .NET 10 SDK and the command shown above.

## License

MIT. See [LICENSE](LICENSE).
