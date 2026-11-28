using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using DiskCleaner.Services;

namespace DiskCleaner.Core;

/// <param name="RegKeyPath">المسار الكامل لمفتاح الإزالة، مثل HKLM\Software\WOW6432Node\...\Uninstall\{id}</param>
public sealed record InstalledApp(
    string Name, string Publisher, string Version, string InstallLocation,
    string UninstallCmd, string QuietUninstallCmd, long SizeKb, string RegKeyPath);

public enum LeftoverKind { File, Directory, Registry }

/// <param name="Recommended">آمن للحذف ويُحدَّد مسبقاً بالواجهة؛ الباقي للمراجعة اليدوية فقط.</param>
public sealed record Leftover(LeftoverKind Kind, string Path, long Size, bool Recommended);

/// <summary>إزالة عميقة: قائمة البرامج، تشغيل الإزالة الرسمية، وفحص/حذف البقايا مع نسخ احتياطي.</summary>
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
                    var app = new InstalledApp(
                        name,
                        k.GetValue("Publisher") as string ?? "",
                        k.GetValue("DisplayVersion") as string ?? "",
                        k.GetValue("InstallLocation") as string ?? "",
                        uninst, quiet, sizeKb, $@"{displayRoot}\{sub}");
                    apps.TryAdd(name + "|" + app.Version, app);
                }
                catch { }
            }
        }
        catch (Exception ex) { Logger.Log($"Uninstall list {displayRoot} failed: {ex.Message}"); }
    }

    // ============================ الإزالة الرسمية ============================
    public static void RunNativeUninstaller(InstalledApp app)
    {
        var cmd = !string.IsNullOrEmpty(app.QuietUninstallCmd) ? app.QuietUninstallCmd : app.UninstallCmd;
        if (string.IsNullOrEmpty(cmd)) return;
        try
        {
            // /s + تنصيص خارجي: cmd يشيل التنصيص الخارجي بس ويحافظ على تنصيص الأمر الأصلي
            var psi = new ProcessStartInfo("cmd.exe", "/s /c \"" + cmd + "\"") { UseShellExecute = false };
            using var p = Process.Start(psi);
            p?.WaitForExit();
            Logger.Log($"Native uninstall: {app.Name}");
        }
        catch (Exception ex) { Logger.Log($"Native uninstall failed for {app.Name}: {ex.Message}"); }
    }

    /// <summary>
    /// البرنامج بعده مثبّت؟ (مفتاح الإزالة موجود، ومجلد التثبيت فارغ بالسجل أو بعده موجود).
    /// يغطّي حالة إلغاء أداة الإزالة، والأدوات اللي تنسخ نفسها لـ Temp وتطلع قبل ما تخلص.
    /// </summary>
    public static bool IsStillInstalled(InstalledApp app)
    {
        if (!RegKeyExists(app.RegKeyPath)) return false;
        return string.IsNullOrWhiteSpace(app.InstallLocation) || Directory.Exists(app.InstallLocation);
    }

    // ============================ فحص البقايا ============================
    public static List<Leftover> ScanLeftovers(InstalledApp app)
    {
        var found = new List<Leftover>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var words = Words(app.Name);
        bool installed = IsStillInstalled(app);

        // 1) مجلد التثبيت: يُحدَّد مسبقاً فقط إذا اسمه يشترك بكلمة مع البرنامج والبرنامج انشال فعلاً
        if (!string.IsNullOrWhiteSpace(app.InstallLocation) && Directory.Exists(app.InstallLocation) && IsSafeDir(app.InstallLocation))
        {
            bool related = Words(Path.GetFileName(app.InstallLocation.TrimEnd('\\', '/'))).Overlaps(words);
            AddDir(app.InstallLocation, recommended: related && !installed);
        }

        if (words.Count > 0)
        {
            // 2) مجلدات اسمها يطابق اسم البرنامج بالضبط (نفس الكلمات) — للمراجعة، مو محدّدة مسبقاً
            string[] roots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            };
            foreach (var r in roots)
            {
                if (string.IsNullOrEmpty(r) || !Directory.Exists(r)) continue;
                try
                {
                    foreach (var d in Directory.EnumerateDirectories(r))
                        if (Match(Path.GetFileName(d), words) && IsSafeDir(d)) AddDir(d, recommended: false);
                }
                catch { }
            }

            // 3) بقايا الرجستري (المستوى الأول من Software فقط — محافظ)
            ScanRegRoot(RegistryHive.CurrentUser,  RegistryView.Default,    @"Software",             "HKCU", words, found, seen);
            ScanRegRoot(RegistryHive.LocalMachine, RegistryView.Registry64, @"Software",             "HKLM", words, found, seen);
            ScanRegRoot(RegistryHive.LocalMachine, RegistryView.Registry64, @"Software\WOW6432Node", "HKLM", words, found, seen);
        }

        // 4) مفتاح الإزالة الخاص بالبرنامج — فقط إذا بعده موجود (أداة الإزالة نسته)
        if (RegKeyExists(app.RegKeyPath) && seen.Add(app.RegKeyPath))
            found.Add(new Leftover(LeftoverKind.Registry, app.RegKeyPath, 0, !installed));

        return found;

        void AddDir(string path, bool recommended)
        {
            if (seen.Add(path)) found.Add(new Leftover(LeftoverKind.Directory, path, DirSize(path), recommended));
        }
    }

    private static void ScanRegRoot(RegistryHive hive, RegistryView view, string sub, string label,
        HashSet<string> words, List<Leftover> found, HashSet<string> seen)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var root = baseKey.OpenSubKey(sub);
            if (root == null) return;
            foreach (var name in root.GetSubKeyNames())
            {
                if (ProtectedRegKeys.Contains(name) || !Match(name, words)) continue;
                string full = $@"{label}\{sub}\{name}";
                if (seen.Add(full)) found.Add(new Leftover(LeftoverKind.Registry, full, 0, false));
            }
        }
        catch { }
    }

    // ============================ حذف البقايا (مع نسخ احتياطي) ============================
    /// <returns>عدد المحذوف، عدد المتخطّى (محمي أو فشل النسخ الاحتياطي أو خطأ)، ومجلد النسخة الاحتياطية.</returns>
    public static (int removed, int skipped, string backupDir) RemoveLeftovers(IEnumerable<Leftover> items)
    {
        string backup = Path.Combine(App.DataDir, "Quarantine", DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        Directory.CreateDirectory(backup);
        int removed = 0, skipped = 0;
        foreach (var it in items)
        {
            try
            {
                bool ok = it.Kind switch
                {
                    LeftoverKind.Directory => MoveDirToBackup(it.Path, backup),
                    LeftoverKind.File      => MoveFileToBackup(it.Path, backup),
                    LeftoverKind.Registry  => ExportAndDeleteReg(it.Path, backup),
                    _ => false
                };
                if (ok) { removed++; Logger.Log($"Leftover removed: {it.Kind} {it.Path}"); }
                else skipped++;
            }
            catch (Exception ex) { skipped++; Logger.Log($"Leftover remove failed {it.Path}: {ex.Message}"); }
        }
        return (removed, skipped, backup);
    }

    private static bool MoveDirToBackup(string path, string backup)
    {
        if (!IsSafeDir(path)) { Logger.Log($"Leftover skipped (protected folder): {path}"); return false; }
        Directory.Move(path, Path.Combine(backup, SafeName(path)));
        return true;
    }

    private static bool MoveFileToBackup(string path, string backup)
    {
        if (SafePaths.IsProtected(path)) { Logger.Log($"Leftover skipped (protected file): {path}"); return false; }
        File.Move(path, Path.Combine(backup, Path.GetFileName(path)), true);
        return true;
    }

    /// <summary>يحذف المفتاح فقط بعد ما تنجح نسخته الاحتياطية (.reg).</summary>
    private static bool ExportAndDeleteReg(string display, string backup)
    {
        if (!IsDeletableRegPath(display, out var hive, out var sub))
        { Logger.Log($"Leftover skipped (protected registry key): {display}"); return false; }

        var regFile = Path.Combine(backup, SafeName(display) + ".reg");
        if (!ExportReg(display, regFile))
        { Logger.Log($"Registry backup failed, key kept: {display}"); return false; }

        using var baseKey = RegistryKey.OpenBaseKey(hive, hive == RegistryHive.CurrentUser ? RegistryView.Default : RegistryView.Registry64);
        baseKey.DeleteSubKeyTree(sub, throwOnMissingSubKey: false);
        return true;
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
        })
            Add(Environment.GetFolderPath(f));

        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(local)) { Add(Path.Combine(local, "Programs")); Add(Path.Combine(local, "Temp")); }
        Add(Path.GetTempPath());
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile)) { Add(Path.GetDirectoryName(profile)); Add(Path.Combine(profile, "Downloads")); }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>مجلد يصير ننقله: مو جذر قرص، مو داخل Windows، ومو مجلد نظام/مستخدم أو أب لواحد منها.</summary>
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

    /// <summary>
    /// تطابق محافظ: نفس مجموعة الكلمات بالضبط. (المطابقة الجزئية القديمة كانت تخلّي Node.js يطابق
    /// WOW6432Node، وPython يطابق كل نسخ بايثون، وVS Code يطابق Visual Studio.)
    /// </summary>
    private static bool Match(string candidate, HashSet<string> appWords)
    {
        if (appWords.Count == 0) return false;
        var w = Words(candidate);
        return w.Count > 0 && w.SetEquals(appWords);
    }

    private static long DirSize(string path)
    {
        long s = 0;
        try { foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)) { try { s += new FileInfo(f).Length; } catch { } } }
        catch { }
        return s;
    }

    private static string SafeName(string path)
    {
        var name = path.Replace('\\', '_').Replace(':', '_').Replace('/', '_');
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Length > 120 ? name[^120..] : name;
    }

    [GeneratedRegex(@"[^A-Za-z0-9]+")]
    private static partial Regex NonAlnum();
}
