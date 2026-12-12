using System.Runtime.InteropServices;
using System.ServiceProcess;
using DiskCleaner.Services;

namespace DiskCleaner.Core;

/// <summary>محرّك التنظيف: تعريف الفئات، حساب الأحجام، والحذف الآمن.</summary>
public static partial class Cleaner
{
    // ---- Shell API لسلة المحذوفات ----
    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHQueryRecycleBinW(string? path, ref SHQUERYRBINFO info);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHEmptyRecycleBinW(IntPtr hwnd, string? path, uint flags);

    private static string L(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

    public static List<CleanCategory> Build()
    {
        string lu   = L(Environment.SpecialFolder.LocalApplicationData);
        string ro   = L(Environment.SpecialFolder.ApplicationData);
        string prof = L(Environment.SpecialFolder.UserProfile);
        string ll   = Path.Combine(prof, "AppData", "LocalLow");
        string temp = Path.GetTempPath();
        string win  = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string pd   = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        return new()
        {
            // Prefetch مو ملفات مؤقتة: ويندوز يستخدمه حتى يفتح البرامج أسرع، وحذفه يبطّئها لحد ما ينبني من جديد.
            // ملفات آخر 24 ساعة تبقى: ممكن برنامج تثبيت شغّال هسه يحتاجها.
            new() { Key="temp", NameEn="Temporary files", NameAr="ملفات مؤقتة (Temp)", MinAgeHours=24,
                Paths=[temp, Path.Combine(lu,"Temp"), Path.Combine(win,"Temp")] },
            new() { Key="winupdate", NameEn="Windows Update cache", NameAr="كاش تحديثات ويندوز",
                Paths=[Path.Combine(win,"SoftwareDistribution","Download")], Services=["wuauserv","bits"] },
            // كل البروفايلات (Default و Profile 1، 2...) مو بس الافتراضي
            new() { Key="chrome", NameEn="Chrome cache", NameAr="كاش متصفح Chrome", AppName="Chrome", Processes=["chrome"],
                Dynamic=() => ChromiumCaches(Path.Combine(lu,@"Google\Chrome\User Data")) },
            new() { Key="edge", NameEn="Edge cache", NameAr="كاش متصفح Edge", AppName="Edge", Processes=["msedge"],
                Dynamic=() => ChromiumCaches(Path.Combine(lu,@"Microsoft\Edge\User Data")) },
            new() { Key="brave", NameEn="Brave cache", NameAr="كاش متصفح Brave", AppName="Brave", Processes=["brave"],
                Dynamic=() => ChromiumCaches(Path.Combine(lu,@"BraveSoftware\Brave-Browser\User Data")) },
            new() { Key="firefox", NameEn="Firefox cache", NameAr="كاش متصفح Firefox", AppName="Firefox", Processes=["firefox"],
                Dynamic=() => {
                    var p = Path.Combine(lu, @"Mozilla\Firefox\Profiles");
                    return Directory.Exists(p) ? Directory.GetDirectories(p).Select(d => Path.Combine(d,"cache2")) : Enumerable.Empty<string>();
                } },
            new() { Key="teams", NameEn="Microsoft Teams cache", NameAr="كاش Microsoft Teams", AppName="Teams", Processes=["Teams"],
                Paths=[Path.Combine(ro,@"Microsoft\Teams\Cache"), Path.Combine(ro,@"Microsoft\Teams\Code Cache"), Path.Combine(ro,@"Microsoft\Teams\GPUCache")] },
            new() { Key="discord", NameEn="Discord cache", NameAr="كاش Discord", AppName="Discord", Processes=["Discord"],
                Paths=[Path.Combine(ro,@"discord\Cache"), Path.Combine(ro,@"discord\Code Cache"), Path.Combine(ro,@"discord\GPUCache")] },
            new() { Key="nvidia", NameEn="NVIDIA shader cache", NameAr="كاش كرت NVIDIA",
                Paths=[Path.Combine(lu,@"NVIDIA\DXCache"), Path.Combine(lu,@"NVIDIA\GLCache"), Path.Combine(ll,@"NVIDIA\PerDriverVersion\DXCache")] },
            new() { Key="directx", NameEn="DirectX shader cache", NameAr="كاش DirectX",
                Paths=[Path.Combine(lu,"D3DSCache")] },
            new() { Key="thumbnails", NameEn="Thumbnail cache", NameAr="كاش الصور المصغّرة",
                Files=[Path.Combine(lu,@"Microsoft\Windows\Explorer\thumbcache_*.db")] },
            new() { Key="crashdumps", NameEn="Crash dumps & error reports", NameAr="تقارير الأخطاء والكراش",
                Paths=[Path.Combine(pd,@"Microsoft\Windows\WER\ReportQueue"), Path.Combine(pd,@"Microsoft\Windows\WER\ReportArchive"), Path.Combine(win,"Minidump"),
                       // تقارير وكراشات البرامج الخاصة بالمستخدم
                       Path.Combine(lu,"CrashDumps"), Path.Combine(lu,@"Microsoft\Windows\WER\ReportQueue"), Path.Combine(lu,@"Microsoft\Windows\WER\ReportArchive")],
                Files=[Path.Combine(win,"MEMORY.DMP")] },
            new() { Key="winlogs", NameEn="Old Windows logs", NameAr="سجلّات ويندوز القديمة",
                Paths=[Path.Combine(win,"Logs","CBS")], Files=[Path.Combine(win,"Logs","DISM","*.log")] },
            new() { Key="deliveryopt", NameEn="Delivery Optimization cache", NameAr="كاش Delivery Optimization (تحديثات مشتركة)",
                Special=SpecialKind.DeliveryOptimization },
            new() { Key="recyclebin", NameEn="Recycle Bin", NameAr="سلة المحذوفات", Special=SpecialKind.RecycleBin },
        };
    }

    /// <summary>مجلدات الكاش لكل بروفايلات متصفح مبني على Chromium (Chrome/Edge/Brave).</summary>
    private static IEnumerable<string> ChromiumCaches(string userData)
    {
        if (!Directory.Exists(userData)) yield break;
        // كاش الرسوم المشترك لكل البروفايلات (يرجع ينبني تلقائياً)
        foreach (var shared in new[] { "ShaderCache", "GrShaderCache", "GraphiteDawnCache" })
            yield return Path.Combine(userData, shared);
        string[] profiles;
        try { profiles = Directory.GetDirectories(userData); } catch { yield break; }
        foreach (var p in profiles)
        {
            string name = Path.GetFileName(p);
            if (!(name.Equals("Default", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase)
                  || name.Equals("Guest Profile", StringComparison.OrdinalIgnoreCase))) continue;
            yield return Path.Combine(p, "Cache");
            yield return Path.Combine(p, "Code Cache");
            yield return Path.Combine(p, "GPUCache");
            yield return Path.Combine(p, "DawnGraphiteCache");
            yield return Path.Combine(p, "DawnWebGPUCache");
        }
    }

    /// <summary>كاش Delivery Optimization (نسخ تحديثات ويندوز اللي يشاركها مع أجهزة ثانية).</summary>
    private static string DeliveryOptCache =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache");

    // ---- حساب الحجم ----
    /// <summary>نتيجة الفحص: الحجم وعدد الملفات، وهل مجلدات الفئة موجودة أصلاً على الجهاز.</summary>
    public readonly record struct SizeInfo(long Bytes, long Files, bool Found);

    // بدون تتبّع الوصلات (junctions) حتى ما ينحسب مجلد مرتين أو نطلع برّا مجلد الكاش،
    // والمجلدات الممنوعة تنتخطّى بدل ما توقف الفحص كله. الحجم والوقت يجون من نفس قراءة المجلد (أسرع بكثير).
    private static readonly EnumerationOptions Deep = new()
    { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
    private static readonly EnumerationOptions Flat = new()
    { RecurseSubdirectories = false, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    /// <summary>الملفات الأحدث من هذا الوقت ما تنحسب وما تنحذف (فئات بيها MinAgeHours).</summary>
    private static DateTime Cutoff(CleanCategory c) =>
        c.MinAgeHours > 0 ? DateTime.UtcNow.AddHours(-c.MinAgeHours) : DateTime.MaxValue;

    /// <summary>
    /// عمر الملف من الأحدث بين وقت إنشائه ووقت تعديله: ملف مفكوك من أرشيف يحتفظ بوقت تعديل قديم،
    /// بس وقت إنشائه هو لحظة فكّه، فما ينحذف وهو بنص تثبيت.
    /// </summary>
    private static bool OldEnough(FileInfo f, DateTime cutoff) =>
        cutoff == DateTime.MaxValue || (f.CreationTimeUtc > f.LastWriteTimeUtc ? f.CreationTimeUtc : f.LastWriteTimeUtc) < cutoff;

    /// <summary>يحسب الحجم بنفس القواعد اللي يحذف بيها التنظيف، فالرقم المعروض هو اللي راح ينحذف فعلاً.</summary>
    public static SizeInfo Measure(CleanCategory c)
    {
        if (c.Special == SpecialKind.RecycleBin)
        {
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            return SHQueryRecycleBinW(null, ref info) == 0 ? new(info.i64Size, info.i64NumItems, true) : new(0, 0, true);
        }
        if (c.Special == SpecialKind.DeliveryOptimization) return Scan(DeliveryOptCache, DateTime.MaxValue) with { Found = true };

        var cutoff = Cutoff(c);
        long bytes = 0, files = 0; bool found = false;
        foreach (var p in c.ResolvePaths())
        {
            var s = Scan(p, cutoff);
            bytes += s.Bytes; files += s.Files; found |= s.Found;
        }
        foreach (var pat in c.Files)
        {
            var s = ScanPattern(pat);
            bytes += s.Bytes; files += s.Files; found |= s.Found;
        }
        return new(bytes, files, found);
    }

    private static SizeInfo Scan(string path, DateTime cutoff)
    {
        if (!Directory.Exists(path)) return default;
        long bytes = 0, files = 0;
        try
        {
            foreach (var f in new DirectoryInfo(path).EnumerateFiles("*", Deep))
                if (OldEnough(f, cutoff)) { bytes += f.Length; files++; }
        }
        catch { }   // مجلد انحذف أثناء الفحص: نرجّع اللي انحسب
        return new(bytes, files, true);
    }

    private static SizeInfo ScanPattern(string pattern)
    {
        var dir = Path.GetDirectoryName(pattern); var pat = Path.GetFileName(pattern);
        if (dir == null || !Directory.Exists(dir)) return default;
        long bytes = 0, files = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles(pat, Flat)) { bytes += f.Length; files++; }
        }
        catch { }
        return new(bytes, files, true);
    }

    // ---- البرامج المفتوحة ----
    /// <summary>أسماء العمليات الشغّالة الآن (مرة وحدة لكل الفئات).</summary>
    public static HashSet<string> RunningProcessNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in System.Diagnostics.Process.GetProcesses())
        {
            try { names.Add(p.ProcessName); } catch { }
            p.Dispose();
        }
        return names;
    }

    /// <summary>هل البرنامج صاحب هذا الكاش مفتوح؟ ملفاته المستخدمة ما تنحذف لحد ما يتسكّر.</summary>
    public static bool IsAppOpen(CleanCategory c, HashSet<string> running) => c.Processes.Any(running.Contains);

    // ---- الحذف ----
    public static void Clean(CleanCategory c)
    {
        foreach (var svc in c.Services) SetService(svc, start: false);
        try
        {
            if (c.Special == SpecialKind.RecycleBin) { SHEmptyRecycleBinW(IntPtr.Zero, null, 0x7); return; }
            if (c.Special == SpecialKind.DeliveryOptimization) { ClearDeliveryOptimization(); return; }
            var cutoff = Cutoff(c);
            foreach (var p in c.ResolvePaths()) DeleteContents(p, cutoff);
            foreach (var pat in c.Files) DeleteWildcard(pat);
        }
        finally { foreach (var svc in c.Services) SetService(svc, start: true); }
    }

    /// <summary>
    /// يحذف كل ملف يگدر عليه داخل المجلد، ويكمل إذا لگى ملف مقفول (الحذف القديم كان يوقف عند أول ملف مقفول
    /// بكل المجلد الفرعي). بعدها يشيل المجلدات اللي فرغت، الأعمق أول. المجلد نفسه يبقى.
    /// </summary>
    private static void DeleteContents(string root, DateTime cutoff)
    {
        if (!Directory.Exists(root)) return;
        var di = new DirectoryInfo(root);
        foreach (var f in SafeList(() => di.EnumerateFiles("*", Deep)))
            if (OldEnough(f, cutoff)) TryDelete(f);
        foreach (var d in SafeList(() => di.EnumerateDirectories("*", Deep)).OrderByDescending(d => d.FullName.Length))
        {
            // مجلد جديد ممكن برنامج شغّال راح يكتب بيه هسه، فبالفئات اللي إلها عمر أدنى نخلّيه
            if (cutoff != DateTime.MaxValue && d.CreationTimeUtc >= cutoff) continue;
            try { d.Delete(false); } catch { }   // ينحذف بس إذا صار فارغ
        }
    }

    private static void DeleteWildcard(string pattern)
    {
        var dir = Path.GetDirectoryName(pattern); var pat = Path.GetFileName(pattern);
        if (dir == null || !Directory.Exists(dir)) return;
        foreach (var f in SafeList(() => new DirectoryInfo(dir).EnumerateFiles(pat, Flat))) TryDelete(f);
    }

    private static List<T> SafeList<T>(Func<IEnumerable<T>> f)
    { try { return f().ToList(); } catch { return new(); } }

    private static void TryDelete(FileInfo f)
    {
        try
        {
            if ((f.Attributes & FileAttributes.ReadOnly) != 0) f.Attributes = FileAttributes.Normal;
            f.Delete();
        }
        catch { }
    }

    /// <summary>
    /// الطريقة الرسمية لتفريغ الكاش (الخدمة DoSvc محمية وما تنوقف يدوياً).
    /// متوفّر بويندوز 10 (1709) وأحدث؛ بغيره ما يسوي شي.
    /// </summary>
    private static void ClearDeliveryOptimization()
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("powershell.exe",
                "-NoProfile -NonInteractive -Command \"Delete-DeliveryOptimizationCache -Force -ErrorAction Stop\"")
            { UseShellExecute = false, CreateNoWindow = true };
            using var p = System.Diagnostics.Process.Start(psi);
            if (p != null && !p.WaitForExit(120000)) { try { p.Kill(); } catch { } }
            Logger.Log($"Delivery Optimization cache cleared (exit {(p?.HasExited == true ? p.ExitCode : -1)})");
        }
        catch (Exception ex) { Logger.Log($"Delivery Optimization clean failed: {ex.Message}"); }
    }

    private static void SetService(string name, bool start)
    {
        try
        {
            using var sc = new ServiceController(name);
            if (start && sc.Status != ServiceControllerStatus.Running) sc.Start();
            else if (!start && sc.Status == ServiceControllerStatus.Running)
            { sc.Stop(); sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8)); }
        }
        catch (Exception ex) { Logger.Log($"Service {name} {(start ? "start" : "stop")} failed: {ex.Message}"); }
    }
}
