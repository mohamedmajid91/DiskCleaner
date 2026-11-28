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
            new() { Key="temp", NameEn="Temporary files", NameAr="ملفات مؤقتة (Temp)",
                Paths=[temp, Path.Combine(lu,"Temp"), Path.Combine(win,"Temp"), Path.Combine(win,"Prefetch")] },
            new() { Key="winupdate", NameEn="Windows Update cache", NameAr="كاش تحديثات ويندوز",
                Paths=[Path.Combine(win,"SoftwareDistribution","Download")], Services=["wuauserv","bits"] },
            // كل البروفايلات (Default و Profile 1، 2...) مو بس الافتراضي
            new() { Key="chrome", NameEn="Chrome cache", NameAr="كاش متصفح Chrome",
                Dynamic=() => ChromiumCaches(Path.Combine(lu,@"Google\Chrome\User Data")) },
            new() { Key="edge", NameEn="Edge cache", NameAr="كاش متصفح Edge",
                Dynamic=() => ChromiumCaches(Path.Combine(lu,@"Microsoft\Edge\User Data")) },
            new() { Key="brave", NameEn="Brave cache", NameAr="كاش متصفح Brave",
                Dynamic=() => ChromiumCaches(Path.Combine(lu,@"BraveSoftware\Brave-Browser\User Data")) },
            new() { Key="firefox", NameEn="Firefox cache", NameAr="كاش متصفح Firefox",
                Dynamic=() => {
                    var p = Path.Combine(lu, @"Mozilla\Firefox\Profiles");
                    return Directory.Exists(p) ? Directory.GetDirectories(p).Select(d => Path.Combine(d,"cache2")) : Enumerable.Empty<string>();
                } },
            new() { Key="teams", NameEn="Microsoft Teams cache", NameAr="كاش Microsoft Teams",
                Paths=[Path.Combine(ro,@"Microsoft\Teams\Cache"), Path.Combine(ro,@"Microsoft\Teams\Code Cache"), Path.Combine(ro,@"Microsoft\Teams\GPUCache")] },
            new() { Key="discord", NameEn="Discord cache", NameAr="كاش Discord",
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
        }
    }

    /// <summary>كاش Delivery Optimization (نسخ تحديثات ويندوز اللي يشاركها مع أجهزة ثانية).</summary>
    private static string DeliveryOptCache =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache");

    // ---- حساب الحجم ----
    public static long GetSize(CleanCategory c)
    {
        if (c.Special == SpecialKind.RecycleBin)
        {
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            return SHQueryRecycleBinW(null, ref info) == 0 ? info.i64Size : 0;
        }
        if (c.Special == SpecialKind.DeliveryOptimization) return DirSize(DeliveryOptCache);
        long total = 0;
        foreach (var p in c.ResolvePaths()) total += DirSize(p);
        foreach (var pat in c.Files) total += WildcardSize(pat);
        return total;
    }

    private static long DirSize(string path)
    {
        if (!Directory.Exists(path)) return 0;
        long size = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            { try { size += new FileInfo(f).Length; } catch { } }
        }
        catch { }
        return size;
    }

    private static long WildcardSize(string pattern)
    {
        try
        {
            var dir = Path.GetDirectoryName(pattern); var pat = Path.GetFileName(pattern);
            if (dir == null || !Directory.Exists(dir)) return 0;
            long s = 0;
            foreach (var f in Directory.EnumerateFiles(dir, pat)) { try { s += new FileInfo(f).Length; } catch { } }
            return s;
        }
        catch { return 0; }
    }

    // ---- الحذف ----
    public static void Clean(CleanCategory c)
    {
        foreach (var svc in c.Services) SetService(svc, start: false);
        try
        {
            if (c.Special == SpecialKind.RecycleBin) { SHEmptyRecycleBinW(IntPtr.Zero, null, 0x7); return; }
            if (c.Special == SpecialKind.DeliveryOptimization) { ClearDeliveryOptimization(); return; }
            foreach (var p in c.ResolvePaths()) DeleteContents(p);
            foreach (var pat in c.Files) DeleteWildcard(pat);
        }
        finally { foreach (var svc in c.Services) SetService(svc, start: true); }
    }

    private static void DeleteContents(string path)
    {
        if (!Directory.Exists(path)) return;
        foreach (var f in SafeEnum(() => Directory.EnumerateFiles(path))) TryDelete(f);
        foreach (var d in SafeEnum(() => Directory.EnumerateDirectories(path)))
        { try { Directory.Delete(d, true); } catch { } }
    }

    private static void DeleteWildcard(string pattern)
    {
        var dir = Path.GetDirectoryName(pattern); var pat = Path.GetFileName(pattern);
        if (dir == null || !Directory.Exists(dir)) return;
        foreach (var f in SafeEnum(() => Directory.EnumerateFiles(dir, pat))) TryDelete(f);
    }

    private static IEnumerable<string> SafeEnum(Func<IEnumerable<string>> f)
    { try { return f().ToList(); } catch { return Enumerable.Empty<string>(); } }

    private static void TryDelete(string file)
    { try { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); } catch { } }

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
