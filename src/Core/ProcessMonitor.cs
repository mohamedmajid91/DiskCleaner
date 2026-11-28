using System.Diagnostics;
using System.Runtime.InteropServices;
using DiskCleaner.Services;

namespace DiskCleaner.Core;

public sealed record ProcInfo(int Pid, string Name, long Memory, double Cpu);

/// <summary>مراقبة العمليات: أعلى استهلاك للمعالج/الذاكرة، تغيير الأولوية، والإنهاء.</summary>
public static class ProcessMonitor
{
    /// <summary>يرجّع أعلى العمليات مع نسبة CPU% (عيّنة قصيرة).</summary>
    public static List<ProcInfo> Top(int count = 30, int sampleMs = 400)
    {
        var snap = new Dictionary<int, (TimeSpan cpu, Process p, string name, long mem)>();
        foreach (var p in Process.GetProcesses())
        {
            try { snap[p.Id] = (p.TotalProcessorTime, p, p.ProcessName, p.WorkingSet64); }
            catch { p.Dispose(); }
        }

        Thread.Sleep(sampleMs);
        int cores = Environment.ProcessorCount;
        var list = new List<ProcInfo>();
        foreach (var kv in snap)
        {
            var (cpu0, p, name, _) = kv.Value;
            try
            {
                p.Refresh();
                double ms = (p.TotalProcessorTime - cpu0).TotalMilliseconds;
                double pct = Math.Max(0, Math.Round(ms / (sampleMs * (double)cores) * 100.0, 1));
                list.Add(new ProcInfo(kv.Key, name, p.WorkingSet64, pct));
            }
            catch { }
            finally { p.Dispose(); }
        }
        return list.OrderByDescending(x => x.Cpu).ThenByDescending(x => x.Memory).Take(count).ToList();
    }

    // عمليات النظام الحرجة: إنهاؤها/تعليقها/تغيير أولويتها يطيّح ويندوز أو يجمّده
    private static readonly HashSet<string> Critical = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "winlogon", "services",
        "lsass", "LsaIso", "svchost", "dwm", "fontdrvhost", "MemCompression"
    };

    // تعليقها يجمّد سطح المكتب (ما يطيّح النظام، بس المستخدم ما يگدر يرجّعه بسهولة)
    private static readonly HashSet<string> ShellProcs = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "ShellExperienceHost", "StartMenuExperienceHost"
    };

    /// <summary>
    /// عملية محمية: عمليات النظام الحرجة، PID 0..4، والبرنامج نفسه.
    /// للتعليق (<paramref name="forSuspend"/>) نحمي واجهة ويندوز (explorer...) هم.
    /// </summary>
    public static bool IsProtected(int pid, string name, bool forSuspend = false)
    {
        if (pid <= 4 || pid == Environment.ProcessId) return true;
        if (Critical.Contains(name)) return true;
        return forSuspend && ShellProcs.Contains(name);
    }

    public static bool SetPriority(int pid, ProcessPriorityClass cls)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (IsProtected(pid, p.ProcessName)) { Logger.Log($"SetPriority blocked (protected): {p.ProcessName} ({pid})"); return false; }
            p.PriorityClass = cls;
            Logger.Log($"Priority {p.ProcessName} ({pid}) = {cls}");
            return true;
        }
        catch (Exception ex) { Logger.Log($"SetPriority {pid} failed: {ex.Message}"); return false; }
    }

    [DllImport("ntdll.dll")] private static extern int NtSuspendProcess(IntPtr handle);
    [DllImport("ntdll.dll")] private static extern int NtResumeProcess(IntPtr handle);

    /// <summary>تعليق/استئناف عملية (مؤقت — قابل للتراجع).</summary>
    public static bool Suspend(int pid, bool suspend)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            // الاستئناف دائماً مسموح؛ التعليق ممنوع للعمليات المحمية (ومنها البرنامج نفسه)
            if (suspend && IsProtected(pid, p.ProcessName, forSuspend: true)) { Logger.Log($"Suspend blocked (protected): {p.ProcessName} ({pid})"); return false; }
            if (suspend) NtSuspendProcess(p.Handle); else NtResumeProcess(p.Handle);
            Logger.Log($"{(suspend ? "Suspended" : "Resumed")} {p.ProcessName} ({pid})");
            return true;
        }
        catch (Exception ex) { Logger.Log($"Suspend {pid} failed: {ex.Message}"); return false; }
    }

    public static bool Kill(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (IsProtected(pid, p.ProcessName)) { Logger.Log($"Kill blocked (protected): {p.ProcessName} ({pid})"); return false; }
            // العملية وحدها بدون شجرتها: إنهاء explorer كان يسكّر كل البرامج اللي انفتحت منه
            p.Kill(entireProcessTree: false);
            Logger.Log($"Killed process {p.ProcessName} ({pid})");
            return true;
        }
        catch (Exception ex) { Logger.Log($"Kill {pid} failed: {ex.Message}"); return false; }
    }
}
