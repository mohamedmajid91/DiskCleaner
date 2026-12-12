using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using DiskCleaner.Services;

namespace DiskCleaner.Core;

/// <param name="RegKeyPath">المسار الكامل لمفتاح الإزالة، مثل HKLM\Software\WOW6432Node\...\Uninstall\{id}</param>
/// <param name="PerUser">مثبّت للمستخدم الحالي بس (HKCU) بدل كل المستخدمين.</param>
public sealed record InstalledApp(
    string Name, string Publisher, string Version, string InstallLocation,
    string UninstallCmd, string QuietUninstallCmd, long SizeKb, string RegKeyPath,
    DateTime? InstallDate, string IconPath, bool PerUser, bool Is32Bit);

public enum LeftoverKind { File, Directory, Registry, RegistryValue }

/// <summary>وين انلگى العنصر (يبين بالقائمة حتى المستخدم يعرف شنو هو).</summary>
public enum LeftoverReason { InstallFolder, ProgramFolder, UserData, SharedData, Temp, Shortcut, Settings, Startup, UninstallEntry }

/// <param name="Recommended">أكيد يخص البرنامج: يتحدد مسبقاً. الباقي يبين للمراجعة بدون تحديد.</param>
/// <param name="ValueName">لعناصر التشغيل التلقائي: اسم القيمة داخل مفتاح Run.</param>
public sealed record Leftover(LeftoverKind Kind, string Path, long Size, bool Recommended, LeftoverReason Reason, string ValueName = "");

/// <param name="AtRestart">عناصر بيها ملفات مقفولة تنحذف بإعادة التشغيل الجاية.</param>
/// <param name="RegistryBackup">مجلد نسخ الرجستري (.reg)، أو فارغ إذا ما انحذف شي من الرجستري.</param>
public sealed record RemoveResult(int Removed, int AtRestart, int Failed, long FreedBytes, string RegistryBackup, int ClosedPrograms);

/// <summary>
/// إزالة كاملة: قائمة البرامج، تشغيل الإزالة الرسمية، ثم البحث عن كل ما تركه البرنامج
/// (مجلدات، اختصارات، إعدادات بالرجستري، تشغيل تلقائي) وحذفه نهائياً.
/// </summary>
public static partial class Uninstaller
{
    private const string UninstallPath   = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string UninstallPath32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
    private const StringComparison OIC = StringComparison.OrdinalIgnoreCase;

    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "the","and","for","inc","llc","ltd","corporation","corp","version","edition",
        "software","update","updater","microsoft","windows","google","common","program",
        "files","x86","x64","help","tools","setup","installer","service",
        "bit","amd64","win64","win32","64bit","32bit"
    };

    // مفاتيح مشتركة تحت Software: ما تنعرض ولا تنحذف أبداً مهما تطابق الاسم
    private static readonly HashSet<string> ProtectedRegKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Classes","Clients","Microsoft","Policies","RegisteredApplications","WOW6432Node","ODBC","Windows"
    };

    // مجلدات النظام والمستخدم: ما تنحذف هي ولا أي مجلد يحتويها
    private static readonly Lazy<string[]> ProtectedDirs = new(BuildProtectedDirs);

    private static readonly EnumerationOptions Flat = new()
    { RecurseSubdirectories = false, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
    private static readonly EnumerationOptions Deep = new()
    { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    private static readonly (RegistryHive Hive, RegistryView View, string Sub, string Label)[] SoftwareRoots =
    {
        (RegistryHive.CurrentUser,  RegistryView.Default,    @"Software",             "HKCU"),
        (RegistryHive.LocalMachine, RegistryView.Registry64, @"Software",             "HKLM"),
        (RegistryHive.LocalMachine, RegistryView.Registry64, @"Software\WOW6432Node", "HKLM"),
    };

    private static readonly (RegistryHive Hive, RegistryView View, string Sub, string Label)[] RunKeys =
    {
        (RegistryHive.CurrentUser,  RegistryView.Default,    @"Software\Microsoft\Windows\CurrentVersion\Run",             "HKCU"),
        (RegistryHive.LocalMachine, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\Run",             "HKLM"),
        (RegistryHive.LocalMachine, RegistryView.Registry64, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "HKLM"),
    };

    // ============================ قائمة البرامج ============================
    public static List<InstalledApp> ListInstalled()
    {
        var apps = new Dictionary<string, InstalledApp>(StringComparer.OrdinalIgnoreCase);
        ReadFrom(RegistryHive.LocalMachine, RegistryView.Registry64, @"HKLM\" + UninstallPath,   apps);
        ReadFrom(RegistryHive.LocalMachine, RegistryView.Registry32, @"HKLM\" + UninstallPath32, apps);
        ReadFrom(RegistryHive.CurrentUser,  RegistryView.Default,    @"HKCU\" + UninstallPath,   apps);
        return apps.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <param name="displayRoot">المسار الحقيقي لمفتاح Uninstall بهذا العرض (لـ 32-bit يكون تحت WOW6432Node).</param>
    private static void ReadFrom(RegistryHive hive, RegistryView view, string displayRoot, Dictionary<string, InstalledApp> apps)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var root = baseKey.OpenSubKey(UninstallPath);
            if (root == null) return;
            foreach (var sub in root.GetSubKeyNames())
            {
                try
                {
                    using var k = root.OpenSubKey(sub);
                    if (k == null) continue;
                    string name = k.GetValue("DisplayName") as string ?? "";
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if ((k.GetValue("SystemComponent") as int?) == 1) continue;
                    string uninst = k.GetValue("UninstallString") as string ?? "";
                    string quiet  = k.GetValue("QuietUninstallString") as string ?? "";
                    if (string.IsNullOrEmpty(uninst) && string.IsNullOrEmpty(quiet)) continue;
                    long sizeKb = (k.GetValue("EstimatedSize") as int?) ?? 0;
                    DateTime? date = k.GetValue("InstallDate") is string ds
                        && DateTime.TryParseExact(ds.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : null;
                    var app = new InstalledApp(
                        name,
                        k.GetValue("Publisher") as string ?? "",
                        k.GetValue("DisplayVersion") as string ?? "",
                        k.GetValue("InstallLocation") as string ?? "",
                        uninst, quiet, sizeKb, $@"{displayRoot}\{sub}",
                        date, k.GetValue("DisplayIcon") as string ?? "",
                        hive == RegistryHive.CurrentUser, hive == RegistryHive.LocalMachine && view == RegistryView.Registry32);
                    apps.TryAdd(name + "|" + app.Version, app);
                }
                catch { }
            }
        }
        catch (Exception ex) { Logger.Log($"Uninstall list {displayRoot} failed: {ex.Message}"); }
    }

    /// <summary>مجلد التثبيت بشكل نظيف (بدون تنصيص، والمتغيرات موسّعة)، أو null إذا ما محدد.</summary>
    public static string? InstallFolder(InstalledApp app)
    {
        string p = Environment.ExpandEnvironmentVariables(app.InstallLocation.Trim().Trim('"').Trim());
        if (p.Length == 0) return null;
        try { return SafePaths.Normalize(p); } catch { return null; }
    }

    /// <summary>مجلد التثبيت إذا موجود ويخص البرنامج وحده (مو مجلد عام مثل Program Files)، حتى ينقاس حجمه.</summary>
    public static string? OwnFolder(InstalledApp app)
    {
        var loc = InstallFolder(app);
        return loc != null && Directory.Exists(loc) && IsSafeDir(loc) && !SafePaths.IsForceDeleteBlocked(loc) ? loc : null;
    }

    // ============================ الإزالة الرسمية ============================
    public static void RunNativeUninstaller(InstalledApp app)
    {
        var cmd = !string.IsNullOrEmpty(app.QuietUninstallCmd) ? app.QuietUninstallCmd : app.UninstallCmd;
        if (string.IsNullOrEmpty(cmd)) return;
        // MsiExec /I يفتح نافذة "تعديل/إصلاح/إزالة"؛ /X يروح للإزالة مباشرة
        cmd = MsiInstall().Replace(cmd, "$1/X$2");
        var started = DateTime.Now;
        try
        {
            // /s + تنصيص خارجي: cmd يشيل التنصيص الخارجي بس ويحافظ على تنصيص الأمر الأصلي
            var psi = new ProcessStartInfo("cmd.exe", "/s /c \"" + cmd + "\"") { UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi);
            p?.WaitForExit();
            Logger.Log($"Native uninstall: {app.Name}");
        }
        catch (Exception ex) { Logger.Log($"Native uninstall failed for {app.Name}: {ex.Message}"); return; }

        // أدوات مثل NSIS و Inno Setup تنسخ نفسها لـ Temp وتطلع فوراً: ننتظر النسخة لحد ما تخلص
        var deadline = DateTime.Now.AddMinutes(30);
        while (DateTime.Now < deadline && IsStillInstalled(app) && SpawnedUninstallerRunning(started))
            Thread.Sleep(1000);
    }

    /// <summary>برنامج بدأ بعد أداة الإزالة ويشتغل من مجلد Temp (نسخة أداة الإزالة).</summary>
    private static bool SpawnedUninstallerRunning(DateTime since)
    {
        var temps = new[] { Path.GetTempPath(), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp") };
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.StartTime < since) continue;
                    string? path = p.MainModule?.FileName;
                    if (path != null && temps.Any(t => IsUnder(path, t))) return true;
                }
                catch { }
            }
        }
        return false;
    }

    /// <summary>العنصر بعده موجود؟ (بعد الحذف: اللي انحذف ينشال من القائمة، والباقي يبقى.)</summary>
    public static bool Exists(Leftover lo) => lo.Kind switch
    {
        LeftoverKind.Directory => Directory.Exists(lo.Path),
        LeftoverKind.File => File.Exists(lo.Path),
        LeftoverKind.Registry => RegKeyExists(lo.Path),
        _ => RunValueExists(lo.Path, lo.ValueName),
    };

    private static bool RunValueExists(string display, string valueName)
    {
        var run = RunKeys.FirstOrDefault(r => $@"{r.Label}\{r.Sub}".Equals(display, OIC));
        if (run.Sub == null) return false;
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(run.Hive, run.View);
            using var k = baseKey.OpenSubKey(run.Sub);
            return k?.GetValue(valueName) != null;
        }
        catch { return false; }
    }

    /// <summary>
    /// البرنامج بعده مثبّت؟ (مفتاح الإزالة موجود، ومجلد التثبيت فارغ بالسجل أو بعده موجود).
    /// يغطّي حالة إلغاء أداة الإزالة، والأدوات اللي تنسخ نفسها لـ Temp وتطلع قبل ما تخلص.
    /// </summary>
    public static bool IsStillInstalled(InstalledApp app)
    {
        if (!RegKeyExists(app.RegKeyPath)) return false;
        var loc = InstallFolder(app);
        return loc == null || Directory.Exists(loc);
    }

    // ============================ البحث عن البقايا ============================
    /// <summary>
    /// يدوّر على كل ما تركه البرنامج. يتحدد مسبقاً بس اللي أكيد يخصه: البرنامج انشال، وماكو برنامج ثاني
    /// مثبّت يحمل نفس الاسم (مثل نسختين من Python تتشارك مجلد الإعدادات). ملفات المستخدم (المستندات،
    /// الصور، التنزيلات) ما تنلمس أبداً: ما ندوّر بيها.
    /// </summary>
    public static List<Leftover> ScanLeftovers(InstalledApp app, IReadOnlyCollection<InstalledApp> installedApps)
    {
        var found = new List<Leftover>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var words = Words(app.Name);
        var pubWords = Words(app.Publisher);
        // اسم يرجع لاسم الشركة بس بعد شيل الكلمات العامة (مثل "Apple Software Update" ← apple):
        // مجلدات وإعدادات بهذا الاسم تخص كل برامج الشركة، فما ندوّر بالاسم أبداً
        if (words.Count > 0 && words.IsSubsetOf(pubWords) && RawWordCount(app.Name) > words.Count) words.Clear();
        var name = new NameSet(words, Nums(app.Name));
        var pub = new NameSet(pubWords, new());
        bool installed = IsStillInstalled(app);
        bool shared = words.Count > 0 && installedApps.Any(a =>
            !a.RegKeyPath.Equals(app.RegKeyPath, OIC) && Words(a.Name).IsSupersetOf(words));
        bool byName = !installed && !shared;
        string? loc = InstallFolder(app);

        // 1) مجلد التثبيت: يتحدد إذا اسمه يشترك بكلمة مع البرنامج (مو مجلد عام) والبرنامج انشال
        if (loc != null && Directory.Exists(loc))
            AddDir(loc, LeftoverReason.InstallFolder, Words(Path.GetFileName(loc)).Overlaps(words) && !installed);

        if (words.Count > 0)
        {
            // 2) مجلدات باسم البرنامج، أو باسم الناشر وداخلها البرنامج (مثل AppData\Local\Publisher\App)
            foreach (var (root, reason) in NameRoots())
                foreach (var d in SubDirs(root))
                {
                    string n = Path.GetFileName(d);
                    if (Match(n, name)) AddDir(d, reason, byName);
                    else if (pubWords.Count > 0 && Match(n, pub))
                        foreach (var d2 in SubDirs(d))
                            if (Match(Path.GetFileName(d2), name)) AddDir(d2, reason, byName);
                }

            // 3) إعدادات الرجستري: Software\App و Software\Publisher\App
            foreach (var r in SoftwareRoots) ScanRegRoot(r.Hive, r.View, r.Sub, r.Label, name, pub, byName, AddReg);
        }

        // 4) اختصارات قائمة ابدأ وسطح المكتب
        ScanShortcuts(loc, name, installed, byName, AddFile);

        // 5) التشغيل التلقائي مع ويندوز
        ScanStartup(loc, name, installed, byName, found, seen);

        // 6) مفتاح الإزالة نفسه (إذا أداة الإزالة نسته)
        if (RegKeyExists(app.RegKeyPath) && seen.Add(app.RegKeyPath))
            found.Add(new Leftover(LeftoverKind.Registry, app.RegKeyPath, 0, !installed, LeftoverReason.UninstallEntry));

        // عنصر داخل مجلد موجود بالقائمة ينحذف وياه، فما يتكرر
        var dirs = found.Where(f => f.Kind == LeftoverKind.Directory).Select(f => SafePaths.Normalize(f.Path)).ToList();
        found.RemoveAll(f => f.Kind is LeftoverKind.Directory or LeftoverKind.File
            && dirs.Any(d => !d.Equals(SafePaths.Normalize(f.Path), OIC) && SafePaths.IsUnder(SafePaths.Normalize(f.Path), d)));
        return found;

        void AddDir(string path, LeftoverReason reason, bool rec)
        {
            if (!IsSafeDir(path) || SafePaths.IsForceDeleteBlocked(path)) return;
            if (seen.Add(SafePaths.Normalize(path))) found.Add(new Leftover(LeftoverKind.Directory, path, DirSize(path), rec, reason));
        }
        void AddFile(string path, bool rec)
        {
            if (seen.Add(path)) found.Add(new Leftover(LeftoverKind.File, path, FileSize(path), rec, LeftoverReason.Shortcut));
        }
        void AddReg(string path, bool rec)
        {
            if (seen.Add(path)) found.Add(new Leftover(LeftoverKind.Registry, path, 0, rec, LeftoverReason.Settings));
        }
    }

    /// <summary>الأماكن اللي البرامج تخزن بيها ملفاتها. المستندات والصور والتنزيلات مو منها.</summary>
    private static IEnumerable<(string Root, LeftoverReason Reason)> NameRoots()
    {
        static string Sf(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        string local = Sf(Environment.SpecialFolder.LocalApplicationData);
        string profile = Sf(Environment.SpecialFolder.UserProfile);
        yield return (Sf(Environment.SpecialFolder.ProgramFiles), LeftoverReason.ProgramFolder);
        yield return (Sf(Environment.SpecialFolder.ProgramFilesX86), LeftoverReason.ProgramFolder);
        yield return (Sf(Environment.SpecialFolder.CommonProgramFiles), LeftoverReason.ProgramFolder);
        yield return (Sf(Environment.SpecialFolder.CommonProgramFilesX86), LeftoverReason.ProgramFolder);
        if (local.Length > 0) yield return (Path.Combine(local, "Programs"), LeftoverReason.ProgramFolder);
        yield return (Sf(Environment.SpecialFolder.CommonApplicationData), LeftoverReason.SharedData);
        yield return (local, LeftoverReason.UserData);
        yield return (Sf(Environment.SpecialFolder.ApplicationData), LeftoverReason.UserData);
        if (profile.Length > 0) yield return (Path.Combine(profile, "AppData", "LocalLow"), LeftoverReason.UserData);
        yield return (Path.GetTempPath(), LeftoverReason.Temp);
    }

    private static List<string> SubDirs(string root)
    {
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return new();
        try { return Directory.EnumerateDirectories(root, "*", Flat).ToList(); } catch { return new(); }
    }

    private static void ScanRegRoot(RegistryHive hive, RegistryView view, string sub, string label,
        NameSet name, NameSet pub, bool rec, Action<string, bool> add)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var root = baseKey.OpenSubKey(sub);
            if (root == null) return;
            foreach (var key in root.GetSubKeyNames())
            {
                if (ProtectedRegKeys.Contains(key)) continue;
                if (Match(key, name)) { add($@"{label}\{sub}\{key}", rec); continue; }
                if (pub.Words.Count == 0 || !Match(key, pub)) continue;
                using var pk = root.OpenSubKey(key);
                if (pk == null) continue;
                foreach (var n2 in pk.GetSubKeyNames())
                    if (Match(n2, name)) add($@"{label}\{sub}\{key}\{n2}", rec);
            }
        }
        catch { }
    }

    /// <summary>
    /// اختصار يشير لداخل مجلد البرنامج: أكيد يخصه. اختصار بنفس اسم البرنامج وهدفه ما موجود: مكسور ويخصه.
    /// اختصار بنفس الاسم يشير لشي موجود بمكان ثاني ما ينلمس.
    /// </summary>
    private static void ScanShortcuts(string? loc, NameSet name, bool installed, bool byName, Action<string, bool> add)
    {
        foreach (var (dir, deep) in ShortcutRoots())
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            List<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.lnk", deep ? Deep : Flat).ToList(); } catch { continue; }
            foreach (var f in files)
            {
                bool nameMatch = Match(Path.GetFileNameWithoutExtension(f), name);
                if (loc == null && !nameMatch) continue;
                string target = ShortcutTarget(f);
                if (loc != null && target.Length > 0 && IsUnder(target, loc)) add(f, !installed);
                else if (nameMatch && target.Length > 0 && !File.Exists(target) && !Directory.Exists(target)) add(f, byName);   // مكسور
                else if (nameMatch && target.Length == 0) add(f, false);   // هدف ما ينقرا (مثل اختصارات المثبّتات): للمراجعة بس
            }
        }
    }

    private static IEnumerable<(string Dir, bool Deep)> ShortcutRoots()
    {
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.Programs), true);
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), true);
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), false);
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), false);
    }

    private static void ScanStartup(string? loc, NameSet name, bool installed, bool byName, List<Leftover> found, HashSet<string> seen)
    {
        foreach (var (hive, view, sub, label) in RunKeys)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var k = baseKey.OpenSubKey(sub);
                if (k == null) continue;
                foreach (var value in k.GetValueNames())
                {
                    string exe = CommandExe(k.GetValue(value)?.ToString() ?? "");
                    bool inLoc = loc != null && exe.Length > 0 && IsUnder(exe, loc);
                    bool orphan = Match(value, name) && exe.Length > 0 && !File.Exists(exe);
                    if (!inLoc && !orphan) continue;
                    string display = $@"{label}\{sub}";
                    if (seen.Add(display + "|" + value))
                        found.Add(new Leftover(LeftoverKind.RegistryValue, display, 0, inLoc ? !installed : byName, LeftoverReason.Startup, value));
                }
            }
            catch { }
        }
    }

    /// <summary>مسار البرنامج من أمر تشغيل مثل "C:\x\app.exe" --min أو C:\x\app.exe /s</summary>
    private static string CommandExe(string command)
    {
        string c = Environment.ExpandEnvironmentVariables(command.Trim());
        if (c.StartsWith('"')) { int q = c.IndexOf('"', 1); return q > 1 ? c[1..q] : ""; }
        int e = c.IndexOf(".exe", OIC);
        return e > 0 ? c[..(e + 4)] : "";
    }

    // ============================ قراءة هدف الاختصار ============================
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCoClass { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
    }

    /// <summary>هدف ملف .lnk، أو فارغ (اختصارات Windows Installer المعلنة ما إلها هدف ملف).</summary>
    private static string ShortcutTarget(string lnk)
    {
        object? obj = null;
        try
        {
            obj = new ShellLinkCoClass();
            ((IPersistFile)obj).Load(lnk, 0);
            var sb = new StringBuilder(1024);
            ((IShellLinkW)obj).GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            return sb.ToString();
        }
        catch { return ""; }
        finally { if (obj != null) Marshal.ReleaseComObject(obj); }
    }

    // ============================ الحذف النهائي ============================
    /// <summary>
    /// يحذف العناصر نهائياً. المجلدات تنحذف بمحرّك الحذف بالقوة: يسكّر البرامج اللي بعدها شغّالة منها،
    /// ياخذ الملكية إذا لزم، واللي يبقى مقفول ينحذف بإعادة التشغيل. بعد كل مجلد أو اختصار تنشال المجلدات
    /// الأب إذا صارت فارغة. الرجستري ينحفظ بملف .reg صغير قبل حذفه (احتياط فقط).
    /// </summary>
    public static RemoveResult RemoveLeftovers(IReadOnlyList<Leftover> items, IProgress<Leftover>? progress = null)
    {
        string backup = Path.Combine(App.DataDir, "Backups", "Registry " + DateTime.Now.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture));
        int removed = 0, atRestart = 0, failed = 0, closed = 0; long freed = 0;
        var ordered = items.OrderBy(i => i.Kind switch
        {
            LeftoverKind.Directory => 0, LeftoverKind.File => 1, LeftoverKind.RegistryValue => 2, _ => 3
        }).ToList();
        foreach (var it in ordered)
        {
            progress?.Report(it);
            try
            {
                switch (it.Kind)
                {
                    case LeftoverKind.Directory:
                    {
                        if (!IsSafeDir(it.Path) || SafePaths.IsForceDeleteBlocked(it.Path))
                        { failed++; Logger.Log($"Leftover skipped (protected folder): {it.Path}"); break; }
                        if (!Directory.Exists(it.Path)) { removed++; break; }
                        var lockers = ForceDeleter.FindLockers(it.Path).Lockers;
                        if (lockers.Count > 0) closed += ForceDeleter.CloseLockers(lockers);
                        var r = ForceDeleter.ForceDelete(it.Path);
                        long left = Directory.Exists(it.Path) ? DirSize(it.Path) : 0;
                        freed += Math.Max(0, it.Size - left);
                        if (!Directory.Exists(it.Path)) removed++;
                        else if (r.ScheduledForReboot > 0) atRestart++;
                        else failed++;
                        RemoveEmptyParents(it.Path);
                        break;
                    }
                    case LeftoverKind.File:
                        if (!IsShortcutFile(it.Path)) { failed++; Logger.Log($"Leftover skipped (not a shortcut): {it.Path}"); break; }
                        if (File.Exists(it.Path)) { File.SetAttributes(it.Path, FileAttributes.Normal); File.Delete(it.Path); freed += it.Size; }
                        Logger.Log($"Leftover removed: shortcut {it.Path}");
                        removed++;
                        RemoveEmptyParents(it.Path);
                        break;
                    case LeftoverKind.Registry:
                        if (ExportAndDeleteReg(it.Path, backup)) { removed++; RemoveEmptyRegParent(it.Path); } else failed++;
                        break;
                    case LeftoverKind.RegistryValue:
                        if (ExportAndDeleteValue(it.Path, it.ValueName, backup)) removed++; else failed++;
                        break;
                }
            }
            catch (Exception ex) { failed++; Logger.Log($"Leftover remove failed {it.Path}: {ex.Message}"); }
        }
        bool hasBackup = Directory.Exists(backup) && Directory.EnumerateFileSystemEntries(backup).Any();
        Logger.Log($"Leftovers: removed {removed}, at restart {atRestart}, failed {failed}, freed {freed} bytes, closed {closed}");
        return new RemoveResult(removed, atRestart, failed, freed, hasBackup ? backup : "", closed);
    }

    /// <summary>يشيل المجلدات الأب اللي صارت فارغة (مثل Publisher بعد حذف Publisher\App)، لحد أول مجلد محمي.</summary>
    private static void RemoveEmptyParents(string path)
    {
        string? dir;
        try { dir = Path.GetDirectoryName(SafePaths.Normalize(path)); } catch { return; }
        while (!string.IsNullOrEmpty(dir) && IsSafeDir(dir) && !SafePaths.IsForceDeleteBlocked(dir) && Directory.Exists(dir))
        {
            try
            {
                if (Directory.EnumerateFileSystemEntries(dir).Any()) return;
                Directory.Delete(dir);
                Logger.Log($"Empty folder removed: {dir}");
            }
            catch { return; }
            dir = Path.GetDirectoryName(dir);
        }
    }

    private static bool IsShortcutFile(string path)
    {
        if (!path.EndsWith(".lnk", OIC)) return false;
        string full;
        try { full = SafePaths.Normalize(path); } catch { return false; }
        foreach (var (dir, _) in ShortcutRoots())
            if (!string.IsNullOrEmpty(dir) && SafePaths.IsUnder(full, SafePaths.Normalize(dir))) return true;
        return false;
    }

    /// <summary>يحذف المفتاح فقط بعد ما تنجح نسخته الاحتياطية (.reg).</summary>
    private static bool ExportAndDeleteReg(string display, string backup)
    {
        if (!IsDeletableRegPath(display, out var hive, out var sub))
        { Logger.Log($"Leftover skipped (protected registry key): {display}"); return false; }
        if (!RegKeyExists(display)) return true;

        Directory.CreateDirectory(backup);
        var regFile = Path.Combine(backup, SafeName(display) + ".reg");
        if (!ExportReg(display, regFile))
        { Logger.Log($"Registry backup failed, key kept: {display}"); return false; }

        using var baseKey = RegistryKey.OpenBaseKey(hive, hive == RegistryHive.CurrentUser ? RegistryView.Default : RegistryView.Registry64);
        baseKey.DeleteSubKeyTree(sub, throwOnMissingSubKey: false);
        Logger.Log($"Leftover removed: registry {display}");
        return true;
    }

    /// <summary>قيمة تشغيل تلقائي: يحفظ مفتاح Run كله بملف قبل ما يحذف القيمة. مسموح بمفاتيح Run الثلاثة بس.</summary>
    private static bool ExportAndDeleteValue(string display, string valueName, string backup)
    {
        var run = RunKeys.FirstOrDefault(r => $@"{r.Label}\{r.Sub}".Equals(display, OIC));
        if (run.Sub == null || string.IsNullOrEmpty(valueName)) return false;
        Directory.CreateDirectory(backup);
        if (!ExportReg(display, Path.Combine(backup, SafeName(display + "_" + valueName) + ".reg")))
        { Logger.Log($"Registry backup failed, value kept: {display} {valueName}"); return false; }
        using var baseKey = RegistryKey.OpenBaseKey(run.Hive, run.View);
        using var k = baseKey.OpenSubKey(run.Sub, writable: true);
        if (k == null) return false;
        k.DeleteValue(valueName, throwOnMissingValue: false);
        Logger.Log($"Leftover removed: startup {display} {valueName}");
        return true;
    }

    /// <summary>مفتاح الناشر (Software\Publisher) ينشال إذا صار فارغ تماماً بعد حذف مفتاح البرنامج.</summary>
    private static void RemoveEmptyRegParent(string display)
    {
        int i = display.LastIndexOf('\\');
        if (i <= 0) return;
        string parent = display[..i];
        if (!IsDeletableRegPath(parent, out var hive, out var sub)) return;
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, hive == RegistryHive.CurrentUser ? RegistryView.Default : RegistryView.Registry64);
            using (var k = baseKey.OpenSubKey(sub))
                if (k == null || k.SubKeyCount > 0 || k.ValueCount > 0) return;
            baseKey.DeleteSubKey(sub, throwOnMissingSubKey: false);
            Logger.Log($"Empty registry key removed: {parent}");
        }
        catch { }
    }

    private static bool ExportReg(string display, string file)
    {
        try
        {
            var psi = new ProcessStartInfo("reg.exe", $"export \"{display}\" \"{file}\" /y")
            { UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi);
            if (p == null) return false;
            if (!p.WaitForExit(60000)) { try { p.Kill(); } catch { } return false; }
            return p.ExitCode == 0 && File.Exists(file) && new FileInfo(file).Length > 0;
        }
        catch { return false; }
    }

    /// <summary>
    /// مفتاح قابل للحذف: تحت Software بعمق Software\X على الأقل، ومو من المفاتيح المشتركة
    /// (المستثنى الوحيد تحت Microsoft هو مفتاح الإزالة الخاص بالبرنامج).
    /// </summary>
    private static bool IsDeletableRegPath(string display, out RegistryHive hive, out string sub)
    {
        if (!SplitReg(display, out hive, out sub)) return false;
        var parts = sub.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !parts[0].Equals("Software", OIC)) return false;
        int nameIdx = parts[1].Equals("WOW6432Node", OIC) ? 2 : 1;
        if (parts.Length <= nameIdx) return false;
        if (!ProtectedRegKeys.Contains(parts[nameIdx])) return true;

        // تحت مفتاح محمي: نسمح فقط بمفتاح إزالة برنامج واحد (Uninstall\{id})
        string rel = string.Join('\\', parts.Skip(nameIdx));
        const string uninst = @"Microsoft\Windows\CurrentVersion\Uninstall\";
        return rel.StartsWith(uninst, OIC) && rel.Length > uninst.Length && !rel[uninst.Length..].Contains('\\');
    }

    private static bool SplitReg(string display, out RegistryHive hive, out string sub)
    {
        hive = RegistryHive.CurrentUser; sub = "";
        int i = display.IndexOf('\\');
        if (i <= 0) return false;
        string prefix = display[..i];
        if (prefix.Equals("HKCU", OIC)) hive = RegistryHive.CurrentUser;
        else if (prefix.Equals("HKLM", OIC)) hive = RegistryHive.LocalMachine;
        else return false;
        sub = display[(i + 1)..].Trim('\\');
        return sub.Length > 0;
    }

    private static bool RegKeyExists(string display)
    {
        if (!SplitReg(display, out var hive, out var sub)) return false;
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, hive == RegistryHive.CurrentUser ? RegistryView.Default : RegistryView.Registry64);
            using var k = baseKey.OpenSubKey(sub);
            return k != null;
        }
        catch { return false; }
    }

    // ============================ مجلدات محمية ============================
    private static string[] BuildProtectedDirs()
    {
        var list = new List<string>();
        void Add(string? p) { if (!string.IsNullOrWhiteSpace(p)) try { list.Add(SafePaths.Normalize(p)); } catch { } }
        foreach (var f in new[]
        {
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonProgramFiles, Environment.SpecialFolder.CommonProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.CommonDocuments,
            Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu,
            Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms,
            Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos,
        })
            Add(Environment.GetFolderPath(f));

        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(local)) { Add(Path.Combine(local, "Programs")); Add(Path.Combine(local, "Temp")); }
        Add(Path.GetTempPath());
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile))
        {
            Add(Path.GetDirectoryName(profile)); Add(Path.Combine(profile, "Downloads"));
            Add(Path.Combine(profile, "AppData")); Add(Path.Combine(profile, "AppData", "LocalLow"));
        }
        Add(Environment.GetEnvironmentVariable("OneDrive"));
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>مجلد يصير ينحذف: مو جذر قرص، مو داخل Windows، ومو مجلد نظام/مستخدم أو أب لواحد منها.</summary>
    private static bool IsSafeDir(string path)
    {
        string full;
        try { full = SafePaths.Normalize(path); } catch { return false; }
        string root = (Path.GetPathRoot(full) ?? "").TrimEnd('\\', '/');
        if (root.Length == 0 || full.Equals(root, OIC)) return false;
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrEmpty(win) && SafePaths.IsUnder(full, SafePaths.Normalize(win))) return false;
        foreach (var p in ProtectedDirs.Value)
            if (full.Equals(p, OIC) || p.StartsWith(full + "\\", OIC)) return false;
        return true;
    }

    // ============================ أدوات ============================
    /// <summary>كلمات الاسم المهمّة: حروف/أرقام، 3 أحرف فأكثر، بدون كلمات عامة أو أرقام إصدار.</summary>
    private static HashSet<string> Words(string name) =>
        NonAlnum().Split(name.ToLowerInvariant())
            .Where(t => t.Length >= 3 && !Stop.Contains(t) && !t.All(char.IsAsciiDigit))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    // كلمات إصدار ومعمارية: شيلها ما يغيّر معنى الاسم ("pgAdmin 4 version 9" يبقى pgAdmin)
    private static readonly HashSet<string> VersionWords = new(StringComparer.OrdinalIgnoreCase)
    { "version","edition","bit","x86","x64","amd64","win64","win32","64bit","32bit" };

    /// <summary>عدد كلمات الاسم قبل شيل الكلمات العامة (بدون كلمات الإصدار والمعمارية).</summary>
    private static int RawWordCount(string name) =>
        NonAlnum().Split(name.ToLowerInvariant()).Count(t => t.Length >= 3 && !t.All(char.IsAsciiDigit) && !VersionWords.Contains(t));

    /// <summary>
    /// تطابق محافظ: نفس مجموعة الكلمات بالضبط. (المطابقة الجزئية القديمة كانت تخلّي Node.js يطابق
    /// WOW6432Node، وPython يطابق كل نسخ بايثون، وVS Code يطابق Visual Studio.)
    /// </summary>
    private sealed record NameSet(HashSet<string> Words, HashSet<string> Nums);

    /// <summary>أرقام الاسم (مثل 18 و 22 بـ "Studio 18")، حتى "Studio 18" ما يطابق "Studio 22".</summary>
    private static HashSet<string> Nums(string name) =>
        NonAlnum().Split(name).Where(t => t.Length > 0 && t.All(char.IsAsciiDigit)).Select(t => t.TrimStart('0')).Where(t => t.Length > 0).ToHashSet();

    private static bool Match(string candidate, NameSet app)
    {
        if (app.Words.Count == 0) return false;
        var w = Words(candidate);
        if (w.Count == 0 || !w.SetEquals(app.Words)) return false;
        if (app.Nums.Count == 0) return true;
        var n = Nums(candidate);
        return n.Count == 0 || n.Overlaps(app.Nums);
    }

    private static bool IsUnder(string path, string folder)
    {
        try { return SafePaths.IsUnder(SafePaths.Normalize(path), SafePaths.Normalize(folder)); } catch { return false; }
    }

    /// <summary>حجم المجلد (يتخطّى الممنوع والروابط، والحجم يجي من نفس قراءة المجلد).</summary>
    public static long DirSize(string path)
    {
        long s = 0;
        try { foreach (var f in new DirectoryInfo(path).EnumerateFiles("*", Deep)) s += f.Length; }
        catch { }
        return s;
    }

    private static long FileSize(string path)
    {
        try { return new FileInfo(path).Length; } catch { return 0; }
    }

    private static string SafeName(string path)
    {
        var name = path.Replace('\\', '_').Replace(':', '_').Replace('/', '_');
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Length > 120 ? name[^120..] : name;
    }

    [GeneratedRegex(@"[^A-Za-z0-9]+")]
    private static partial Regex NonAlnum();

    // MsiExec.exe /I{GUID} أو "C:\...\msiexec.exe" /I {GUID}
    [GeneratedRegex(@"(msiexec(?:\.exe)?""?\s+)/I\s*(\{[0-9A-F-]+\})", RegexOptions.IgnoreCase)]
    private static partial Regex MsiInstall();
}
