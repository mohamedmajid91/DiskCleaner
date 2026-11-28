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

# 🧹 Disk & RAM Cleaner

A safe, bilingual (Arabic / English) Windows maintenance suite: clean disk caches, free RAM, find large & duplicate files, manage startup & processes, deep-uninstall programs, and schedule automatic cleanups. Single self-contained file — no installation.

أداة صيانة ويندوز آمنة وثنائية اللغة (عربي / إنجليزي): تنظيف كاش القرص، تحرير الرام، إيجاد الملفات الكبيرة والمكرّرة، إدارة بدء التشغيل والعمليات، إزالة عميقة للبرامج، وتنظيف مجدول. ملف واحد مستقل — بدون تنصيب.

**Author / المطوّر:** Mohammed Majid

> **v2.0** is a full rewrite in **C# / .NET 10** with a clean modular architecture. The original PowerShell version is kept in [`old/`](old).

---

## ✨ Features / المزايا

| Tab / التبويب | English | العربية |
|---|---|---|
| **Dashboard** | Disk/RAM/CPU at a glance, live CPU graph, every drive's usage, Boost | نظرة سريعة على القرص والرام والمعالج، رسم حي، مساحة كل قرص، تسريع |
| **Clean** | Analyze & remove 15 cache categories (all Chrome/Edge/Brave profiles, crash dumps, Delivery Optimization...) | تحليل وحذف 15 فئة كاش (كل بروفايلات Chrome/Edge/Brave، تقارير الكراش، Delivery Optimization...) |
| **Free RAM** | Release RAM cache (+ optional auto mode only when usage passes 85%) | تحرير كاش الرام (+ تلقائي اختياري لمن الاستخدام يتجاوز 85%) |
| **Large files** | Find the biggest files on any drive, with live progress and a Stop button | أكبر الملفات في أي قرص، مع تقدّم مباشر وزر إيقاف |
| **Duplicates** | Fast duplicate detection: size → quick hash → full SHA-256 | كشف سريع للمكرّرات: الحجم ← بصمة سريعة ← SHA-256 كاملة |
| **Force delete** | Delete locked files/folders: closes the programs using them, takes ownership, deletes the rest at restart (Windows folders protected) | حذف الملفات/المجلدات المقفولة: يسكّر البرامج اللي تستخدمها، ياخذ الملكية، والباقي بإعادة التشغيل (مجلدات ويندوز محمية) |
| **Uninstall** | Deep uninstall + leftover cleanup (registry & files) with backup | إزالة عميقة + حذف البقايا مع نسخ احتياطي |
| **Startup** | Enable/disable startup programs (reversible) | تفعيل/تعطيل برامج الإقلاع |
| **Processes** | Top CPU/memory users, end task, priority, power plan | أكثر العمليات استهلاكاً، إنهاء، أولوية، خطة الطاقة |
| **Services / Scheduled tasks** | Start/stop/startup type (core services protected) · third-party tasks | الخدمات (الأساسية محمية) · المهام المجدولة |
| **Users & Groups** | Local accounts and group membership (guards against locking yourself out) | الحسابات المحلية والمجموعات (يمنع قفل حسابك) |
| **Schedule** | Automatic weekly cleanup (Task Scheduler) — never empties the Recycle Bin | تنظيف أسبوعي تلقائي — ما يفرّغ سلة المحذوفات أبداً |
| **History** | Cleanup log + total space freed | سجل + إجمالي المساحة الموفّرة |

Also: live **Arabic ⇄ English** toggle (fully mirrored right-to-left layout), dark theme throughout, sortable columns, right-click *Open file location / Copy path*, single instance (opening it again brings the running window forward), system tray, crash-safe settings, activity log, restore points (reports when Windows skips one), **SHA-256-verified self-update**, and a **silent CLI**: `DiskCleaner.exe /clean /silent` (the silent/scheduled cleanup never empties the Recycle Bin).

### Safe by design / آمن بالتصميم
- Never touches personal files (Downloads, Documents, Desktop, Pictures, bookmarks, passwords).
- Deep-uninstall leftovers are matched conservatively (exact name match only); only the program's own install folder and uninstall entry are pre-selected. Folders are moved to a **quarantine** folder, and a registry key is deleted only after its **.reg export succeeds**. System and user folders and shared registry keys are never touched.
- Large-files and duplicates scans skip Windows, Program Files and other system folders; deleting duplicates always keeps at least one copy.
- Core Windows processes and services are protected from end task / suspend / stop / disable, and you can't delete, disable or demote the account you're signed in with or the last administrator.
- Self-update downloads next to the exe and is installed only if its SHA-256 matches `DiskCleaner.exe.sha256` from the same release.

- لا يلمس الملفات الشخصية. بقايا الإزالة تُطابق بحذر (تطابق اسم كامل فقط)، ومجلد البرنامج ومفتاح إزالته فقط محددين مسبقاً. المجلدات تنتقل للحجر، ومفتاح الرجستري ما ينحذف إلا بعد نجاح نسخه الاحتياطي (.reg).
- فحص الملفات الكبيرة والمكرّرة يتخطّى مجلدات النظام، وحذف المكرّرات يبقي نسخة وحدة على الأقل.
- عمليات وخدمات ويندوز الأساسية محمية، وما تگدر تحذف أو تعطّل حسابك الحالي أو آخر مدير.
- التحديث الذاتي ما يتثبّت إلا إذا تطابقت بصمته SHA-256.

---

## 🚀 Usage / التشغيل
1. Download `DiskCleaner.exe` from the [latest release](../../releases/latest).
2. Double-click and approve the admin (UAC) prompt.
3. If SmartScreen appears → **More info → Run anyway** (the app is unsigned).

The download is a **self-contained** single file — no .NET install required.

### Verify / التحقق
```powershell
(Get-FileHash .\DiskCleaner.exe -Algorithm SHA256).Hash   # قارنها بـ DiskCleaner.exe.sha256
```

---

## 🛠️ Build from source / البناء من المصدر
Requires **.NET 10 SDK**.
```powershell
dotnet publish src/DiskCleaner.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```
Or push a `v*` tag — GitHub Actions builds and publishes the release automatically.

### Project layout / هيكل المشروع
```
src/
├── Core/        Cleaner, NativeMemory, SystemInfo, LargeFilesFinder,
│                DuplicateFinder, Uninstaller, StartupManager, ProcessMonitor, Scheduler
├── Services/    Logger, AppSettings, Localization, History
├── UI/          MainForm (+ partials), Theme
└── Program.cs, Cli.cs, App.cs
```

---

## 📄 License / الرخصة
MIT — see [LICENSE](LICENSE).
