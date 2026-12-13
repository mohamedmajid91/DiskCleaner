using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using Microsoft.Win32;
using DiskCleaner.Services;

namespace DiskCleaner.Core;

public enum SvcState { Stopped, Starting, Stopping, Running, Paused, Other }
public enum SvcStart { Automatic, Manual, Disabled, Boot }

/// <summary>خدمة ويندوز مع كل التفاصيل اللي تحتاجها الصفحة للحكم عليها.</summary>
/// <param name="ExitCode">رمز الخطأ لما توقفت (0 = توقفت طبيعياً).</param>
/// <param name="Exe">ملف الخدمة الفعلي: الـ DLL للخدمات داخل svchost، وإلا ملف التشغيل.</param>
/// <param name="Shared">تعمل داخل عملية مشتركة مع خدمات أخرى.</param>
public sealed record ServiceEntry(string Name, string Display, string Description, SvcState State, SvcStart Start,
    bool Delayed, bool Trigger, int Pid, int ExitCode, string ImagePath, string Exe, string Account, bool Shared,
    bool CanStop, string[] DependsOn)
{
    public bool Running => State == SvcState.Running;
    /// <summary>توقفت بسبب خطأ (1077 = ما اشتغلت أبداً منذ الإقلاع، مو خطأ).</summary>
    public bool Failed => State == SvcState.Stopped && ExitCode != 0 && ExitCode != 1077 && Start != SvcStart.Disabled;
}

/// <summary>إدارة خدمات ويندوز: عرض بالتفاصيل، تشغيل/إيقاف/إعادة تشغيل، نوع البدء، وحذف الخدمات المكسورة.</summary>
public static class ServiceManager
{
    // خدمات أساسية: إيقافها أو تعطيلها يكسر ويندوز (الإقلاع، الشبكة، الأمان، أو رفع الصلاحيات UAC)
    private static readonly HashSet<string> Critical = new(StringComparer.OrdinalIgnoreCase)
    {
        "RpcSs", "RpcEptMapper", "DcomLaunch", "Appinfo", "Winmgmt", "EventLog", "PlugPlay", "Power",
        "BFE", "mpssvc", "WinDefend", "SecurityHealthService", "CryptSvc", "KeyIso", "ProfSvc", "Schedule",
        "LSM", "SamSs", "nsi", "gpsvc", "BrokerInfrastructure", "CoreMessagingRegistrar", "SystemEventsBroker",
        "StateRepository", "UserManager", "EventSystem", "Dhcp", "Dnscache", "AudioSrv", "AudioEndpointBuilder",
        "Wcmsvc", "VaultSvc"
    };

    /// <summary>خدمة حرجة: ممنوع إيقافها أو جعلها يدوية/معطّلة.</summary>
    public static bool IsCritical(string name) => Critical.Contains(name);

    private const string ServicesKey = @"SYSTEM\CurrentControlSet\Services\";

    // ============================ القائمة ============================
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ENUM_SERVICE_STATUS_PROCESS
    {
        public IntPtr lpServiceName, lpDisplayName;
        public uint dwServiceType, dwCurrentState, dwControlsAccepted, dwWin32ExitCode, dwServiceSpecificExitCode,
                    dwCheckPoint, dwWaitHint, dwProcessId, dwServiceFlags;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenSCManager(string? machine, string? db, uint access);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool EnumServicesStatusEx(IntPtr scm, int level, uint type, uint state, IntPtr buf, int size,
        out int needed, out int count, ref int resume, string? group);
    [DllImport("advapi32.dll")] private static extern bool CloseServiceHandle(IntPtr h);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string src, StringBuilder buf, int cch, IntPtr reserved);

    /// <summary>كل خدمات Win32 (مثل services.msc) مع حالتها، عمليتها، ورمز خطئها، مرتبة بالاسم.</summary>
    public static List<ServiceEntry> List()
    {
        var list = new List<ServiceEntry>();
        IntPtr scm = OpenSCManager(null, null, 0x0005);   // CONNECT | ENUMERATE_SERVICE
        if (scm == IntPtr.Zero) return list;
        IntPtr buf = IntPtr.Zero;
        try
        {
            int resume = 0;
            EnumServicesStatusEx(scm, 0, 0x30, 3, IntPtr.Zero, 0, out int need, out _, ref resume, null);
            buf = Marshal.AllocHGlobal(need + 4096);
            resume = 0;
            if (!EnumServicesStatusEx(scm, 0, 0x30, 3, buf, need + 4096, out _, out int count, ref resume, null)) return list;
            int step = Marshal.SizeOf<ENUM_SERVICE_STATUS_PROCESS>();
            var raw = new List<ENUM_SERVICE_STATUS_PROCESS>(count);
            for (int i = 0; i < count; i++) raw.Add(Marshal.PtrToStructure<ENUM_SERVICE_STATUS_PROCESS>(buf + i * step));
            var perPid = raw.Where(r => r.dwProcessId != 0).GroupBy(r => r.dwProcessId).ToDictionary(g => g.Key, g => g.Count());

            using var services = Registry.LocalMachine.OpenSubKey(ServicesKey.TrimEnd('\\'));
            foreach (var r in raw)
            {
                string name = Marshal.PtrToStringUni(r.lpServiceName) ?? "";
                string display = Marshal.PtrToStringUni(r.lpDisplayName) ?? name;
                try { list.Add(Build(services, r, name, display, perPid)); }
                catch (Exception ex) { Logger.Log($"Service read {name} failed: {ex.Message}"); }
            }
        }
        finally
        {
            if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
            CloseServiceHandle(scm);
        }
        return list.OrderBy(x => x.Display, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static ServiceEntry Build(RegistryKey? services, ENUM_SERVICE_STATUS_PROCESS r, string name, string display,
        Dictionary<uint, int> perPid)
    {
        using var k = services?.OpenSubKey(name);
        int startVal = k?.GetValue("Start") is int sv ? sv : 3;
        var start = startVal switch { 2 => SvcStart.Automatic, 3 => SvcStart.Manual, 4 => SvcStart.Disabled, _ => SvcStart.Boot };
        bool delayed = k?.GetValue("DelayedAutostart") is int d && d != 0;
        bool trigger;
        using (var t = k?.OpenSubKey("TriggerInfo")) trigger = t != null && t.SubKeyCount > 0;
        string image = k?.GetValue("ImagePath")?.ToString() ?? "";
        string exe = FileFacts.ExeFromCommand(image);
        // خدمات svchost: الملف الفعلي هو الـ DLL
        if (Path.GetFileName(exe).Equals("svchost.exe", StringComparison.OrdinalIgnoreCase))
        {
            using var p = k?.OpenSubKey("Parameters");
            string dll = p?.GetValue("ServiceDll")?.ToString() ?? k?.GetValue("ServiceDll")?.ToString() ?? "";
            if (dll.Length > 0) exe = FileFacts.ExeFromCommand(dll);
        }
        string account = k?.GetValue("ObjectName")?.ToString() ?? "";
        string desc = Indirect(k?.GetValue("Description")?.ToString() ?? "");
        var deps = k?.GetValue("DependOnService") as string[] ?? Array.Empty<string>();

        var state = r.dwCurrentState switch
        {
            1 => SvcState.Stopped, 2 => SvcState.Starting, 3 => SvcState.Stopping, 4 => SvcState.Running, 7 => SvcState.Paused, _ => SvcState.Other
        };
        int exit = (int)r.dwWin32ExitCode;
        if (exit == 1066) exit = (int)r.dwServiceSpecificExitCode;   // ERROR_SERVICE_SPECIFIC_ERROR: الرمز الحقيقي هنا
        bool shared = r.dwProcessId != 0 && perPid.TryGetValue(r.dwProcessId, out int n) && n > 1;
        return new ServiceEntry(name, display, desc, state, start, delayed, trigger, (int)r.dwProcessId, exit, image, exe,
            account, shared, (r.dwControlsAccepted & 1) != 0, deps.Where(x => x.Length > 0).ToArray());
    }

    /// <summary>نص مثل "@%SystemRoot%\system32\x.dll,-101" يتحوّل للنص الفعلي.</summary>
    private static string Indirect(string s)
    {
        if (!s.StartsWith('@')) return s;
        var sb = new StringBuilder(1024);
        return SHLoadIndirectString(s, sb, sb.Capacity, IntPtr.Zero) == 0 ? sb.ToString() : "";
    }

    /// <summary>وصف رمز الخطأ بلغة ويندوز (مثل 1067: The process terminated unexpectedly).</summary>
    public static string ErrorText(int code)
    {
        try { return new Win32Exception(code).Message.TrimEnd('.', ' '); }
        catch { return ""; }
    }

    // ============================ الإجراءات ============================
    /// <summary>يرجّع رسالة الخطأ، أو null إذا نجح.</summary>
    public static string? Start(string name)
    {
        try
        {
            using var s = new ServiceController(name);
            if (s.Status != ServiceControllerStatus.Running)
            {
                s.Start();
                s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
            }
            Logger.Log($"Service start: {name}");
            return null;
        }
        catch (Exception ex) { Logger.Log($"Service start {name} failed: {ex.Message}"); return Inner(ex); }
    }

    public static string? Stop(string name)
    {
        if (IsCritical(name)) { Logger.Log($"Service stop blocked (critical): {name}"); return "critical"; }
        try
        {
            using var s = new ServiceController(name);
            if (s.CanStop && s.Status != ServiceControllerStatus.Stopped)
            {
                s.Stop();
                s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
            }
            Logger.Log($"Service stop: {name}");
            return null;
        }
        catch (Exception ex) { Logger.Log($"Service stop {name} failed: {ex.Message}"); return Inner(ex); }
    }

    public static string? Restart(string name)
    {
        if (IsCritical(name)) { Logger.Log($"Service restart blocked (critical): {name}"); return "critical"; }
        return Stop(name) ?? Start(name);
    }

    private static string Inner(Exception ex) => (ex.InnerException ?? ex).Message;

    /// <summary>mode: auto | delayed-auto | demand | disabled</summary>
    public static string? SetStartup(string name, string mode)
    {
        if (IsCritical(name) && mode is not ("auto" or "delayed-auto")) { Logger.Log($"Service config blocked (critical): {name} -> {mode}"); return "critical"; }
        try
        {
            var psi = new ProcessStartInfo("sc.exe", $"config \"{name}\" start= {mode}")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using var p = Process.Start(psi);
            string output = p?.StandardOutput.ReadToEnd() ?? "";
            p?.WaitForExit(8000);
            Logger.Log($"Service {name} startup = {mode}");
            return p?.ExitCode == 0 ? null : output.Trim();
        }
        catch (Exception ex) { Logger.Log($"Service config {name} failed: {ex.Message}"); return ex.Message; }
    }

    /// <summary>
    /// يحذف خدمة مكسورة (ملفها غير موجود) بعد حفظ مفتاحها بملف .reg. ممنوع لخدمات ويندوز والخدمات الحرجة
    /// وأي خدمة ملفها موجود.
    /// </summary>
    public static string? DeleteBroken(ServiceEntry s, out string backup)
    {
        backup = "";
        // مسار كامل بس: اسم ما انحلّ (مثل "foo.exe") ما يعني إن الملف مفقود
        if (IsCritical(s.Name) || s.Exe.Length == 0 || !Path.IsPathRooted(s.Exe) || File.Exists(s.Exe)
            || FileFacts.AreaOf(s.Exe) == FileArea.Windows)
        { Logger.Log($"Service delete blocked: {s.Name}"); return "blocked"; }
        backup = Uninstaller.NewBackupDir();
        Directory.CreateDirectory(backup);
        string display = $@"HKLM\{ServicesKey}{s.Name}";
        if (!Uninstaller.BackupKey(display, Path.Combine(backup, "Service " + string.Concat(s.Name.Split(Path.GetInvalidFileNameChars())) + ".reg")))
        { Logger.Log($"Service backup failed, kept: {s.Name}"); return "backup"; }
        try
        {
            if (s.Running) Stop(s.Name);
            var psi = new ProcessStartInfo("sc.exe", $"delete \"{s.Name}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using var p = Process.Start(psi);
            string output = p?.StandardOutput.ReadToEnd() ?? "";
            p?.WaitForExit(8000);
            Logger.Log($"Service deleted: {s.Name} ({s.Exe})");
            return p?.ExitCode == 0 ? null : output.Trim();
        }
        catch (Exception ex) { Logger.Log($"Service delete {s.Name} failed: {ex.Message}"); return ex.Message; }
    }
}
