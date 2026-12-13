using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using DiskCleaner.Services;

namespace DiskCleaner.Core;

/// <summary>عيّنة عملية واحدة.</summary>
/// <param name="Memory">الذاكرة الخاصة الفعلية (Private working set)، نفس رقم مدير المهام.</param>
/// <param name="Window">نافذة رئيسية ظاهرة (أو صفر لعمليات الخلفية).</param>
public sealed record ProcSample(int Pid, int ParentPid, string Name, string Path, long Memory, double Cpu,
    int Threads, int Handles, int Session, DateTime Started, bool Suspended, IntPtr Window, string Title, bool Hung);

/// <summary>نوع المجموعة مثل مدير المهام: تطبيق بنافذة، عملية خلفية، أو من ويندوز.</summary>
public enum ProcKind { App, Background, Windows }

/// <summary>كل عمليات نفس البرنامج (نفس الملف) بمجموعة وحدة، مثل Chrome بكل نوافذه وتبويباته.</summary>
public sealed class ProcGroup
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required ExeFacts Facts { get; init; }
    public required List<ProcSample> Items { get; init; }
    public double Cpu => Math.Round(Items.Sum(i => i.Cpu), 1);
    public long Memory => Items.Sum(i => i.Memory);
    public bool Hung => Items.Any(i => i.Hung);
    public bool Suspended => Items.All(i => i.Suspended);
    public string Title => Items.Select(i => i.Title).FirstOrDefault(t => t.Length > 0) ?? "";
    public DateTime Started => Items.Min(i => i.Started);
    public ProcKind Kind { get; init; }
    public bool IsSelf => Items.Any(i => i.Pid == Environment.ProcessId);
    public bool IsProtected => Items.Any(i => ProcessMonitor.IsProtected(i.Pid, i.Name));
    /// <summary>الاسم الواضح: وصف الملف (Google Chrome) بدل اسمه (chrome).</summary>
    public string Display => Facts.FriendlyName(Name);
}

/// <summary>
/// يقرأ كل العمليات باستدعاء نظام واحد (NtQuerySystemInformation): وقت المعالج، الذاكرة الخاصة، الخيوط
/// (للتعليق)، ووقت البدء. نسبة المعالج تنحسب بين قراءتين متتاليتين، فالتحديث الدوري ما يحتاج انتظار.
/// </summary>
public sealed class ProcessSampler
{
    private Dictionary<int, (long Time, long Created)> _prev = new();
    private long _prevStamp;
    private readonly Dictionary<(int, long), string> _paths = new();

    /// <summary>استخدام المعالج الكلي % حسب آخر عيّنة.</summary>
    public double TotalCpu { get; private set; }

    private readonly record struct Raw(int Pid, int Ppid, string Name, long Private, long Created, long Time,
        int Threads, int Handles, int Session, bool Suspended);

    public List<ProcSample> Sample()
    {
        if (_prevStamp == 0) { Remember(ReadAll()); Thread.Sleep(500); }
        var raw = ReadAll();
        long now = Stopwatch.GetTimestamp();
        double wall100ns = (now - _prevStamp) * 10_000_000.0 / Stopwatch.Frequency;
        int cores = Environment.ProcessorCount;
        var windows = MainWindows(raw);

        var list = new List<ProcSample>(raw.Count);
        double total = 0;
        foreach (var r in raw)
        {
            if (r.Pid == 0) continue;   // خمول النظام
            double cpu = 0;
            if (_prev.TryGetValue(r.Pid, out var p) && p.Created == r.Created && wall100ns > 0)
                cpu = Math.Clamp((r.Time - p.Time) / (wall100ns * cores) * 100.0, 0, 100);
            total += cpu;
            windows.TryGetValue(r.Pid, out var w);
            list.Add(new ProcSample(r.Pid, r.Ppid, r.Name, PathOf(r.Pid, r.Created), r.Private, Math.Round(cpu, 1),
                r.Threads, r.Handles, r.Session, r.Created > 0 ? DateTime.FromFileTime(r.Created) : DateTime.MinValue,
                r.Suspended, w.Hwnd, w.Title, w.Hwnd != IntPtr.Zero && IsHungAppWindow(w.Hwnd)));
        }
        TotalCpu = Math.Round(Math.Min(100, total), 1);
        Remember(raw);
        return list;

        void Remember(List<Raw> rs)
        {
            _prev = rs.ToDictionary(x => x.Pid, x => (x.Time, x.Created));
            _prevStamp = Stopwatch.GetTimestamp();
            var alive = rs.Select(x => (x.Pid, x.Created)).ToHashSet();
            foreach (var k in _paths.Keys.Where(k => !alive.Contains(k)).ToList()) _paths.Remove(k);
        }
    }

    /// <summary>يجمع العمليات حسب الملف (والعمليات اللي بدون مسار حسب الاسم).</summary>
    public static List<ProcGroup> Group(IEnumerable<ProcSample> samples)
    {
        var groups = new List<ProcGroup>();
        foreach (var g in samples.GroupBy(s => s.Path.Length > 0 ? s.Path : "*" + s.Name, StringComparer.OrdinalIgnoreCase))
        {
            var items = g.ToList();
            var first = items[0];
            var facts = first.Path.Length > 0 ? FileFacts.Get(first.Path) : ExeFacts.Empty with { Area = FileArea.Windows };
            bool hasWindow = items.Any(i => i.Window != IntPtr.Zero);
            var kind = hasWindow ? ProcKind.App
                     : facts.Area == FileArea.Windows || first.Path.Length == 0 || ProcessMonitor.IsProtected(first.Pid, first.Name) ? ProcKind.Windows
                     : ProcKind.Background;
            groups.Add(new ProcGroup { Key = g.Key, Name = first.Name, Facts = facts, Items = items, Kind = kind });
        }
        return groups;
    }

    // ============================ القراءة من النظام ============================
    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int needed);

    private static List<Raw> ReadAll()
    {
        if (IntPtr.Size != 8) return ReadFallback();
        int size = 1 << 20;
        IntPtr buf = IntPtr.Zero;
        try
        {
            for (int tries = 0; ; tries++)
            {
                buf = Marshal.AllocHGlobal(size);
                int st = NtQuerySystemInformation(5, buf, size, out int need);   // SystemProcessInformation
                if (st == 0) break;
                Marshal.FreeHGlobal(buf); buf = IntPtr.Zero;
                if (st != unchecked((int)0xC0000004) || tries > 5) return ReadFallback();   // STATUS_INFO_LENGTH_MISMATCH
                size = Math.Max(need, size) + (1 << 18);
            }

            var list = new List<Raw>(400);
            long off = 0;
            while (true)
            {
                IntPtr e = buf + (int)off;
                int next = Marshal.ReadInt32(e, 0x00);
                int threads = Marshal.ReadInt32(e, 0x04);
                long priv = Marshal.ReadInt64(e, 0x08);
                long created = Marshal.ReadInt64(e, 0x20);
                long time = Marshal.ReadInt64(e, 0x28) + Marshal.ReadInt64(e, 0x30);
                int nameLen = (ushort)Marshal.ReadInt16(e, 0x38);
                IntPtr namePtr = Marshal.ReadIntPtr(e, 0x40);
                int pid = (int)Marshal.ReadIntPtr(e, 0x50);
                int ppid = (int)Marshal.ReadIntPtr(e, 0x58);
                int handles = Marshal.ReadInt32(e, 0x60);
                int session = Marshal.ReadInt32(e, 0x64);
                string name = pid == 0 ? "Idle" : namePtr != IntPtr.Zero && nameLen > 0 ? Marshal.PtrToStringUni(namePtr, nameLen / 2) : "System";
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];

                // معلّقة = كل خيوطها بانتظار من نوع "معلّق" (KTHREAD Waiting=5، KWAIT_REASON Suspended=5)
                bool suspended = threads > 0;
                for (int t = 0; t < threads && suspended; t++)
                {
                    IntPtr th = e + 0x100 + t * 0x50;
                    if (Marshal.ReadInt32(th, 0x44) != 5 || Marshal.ReadInt32(th, 0x48) != 5) suspended = false;
                }
                list.Add(new Raw(pid, ppid, name, priv, created, time, threads, handles, session, suspended));
                if (next == 0) break;
                off += next;
            }
            return list;
        }
        catch { return ReadFallback(); }
        finally { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); }
    }

    /// <summary>احتياطي (نظام 32 بت أو فشل القراءة): بدون كشف التعليق، والذاكرة هي مجموعة العمل.</summary>
    private static List<Raw> ReadFallback()
    {
        var list = new List<Raw>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                long created = 0, time = 0;
                try { created = p.StartTime.ToFileTime(); time = p.TotalProcessorTime.Ticks; } catch { }
                list.Add(new Raw(p.Id, 0, p.ProcessName, p.WorkingSet64, created, time, p.Threads.Count, p.HandleCount, p.SessionId, false));
            }
            catch { }
            finally { p.Dispose(); }
        }
        return list;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder buf, ref int size);

    /// <summary>مسار ملف العملية (محفوظ لكل عملية حتى ما ينقرأ كل تحديث). عمليات النظام المحمية بدون مسار.</summary>
    private string PathOf(int pid, long created)
    {
        if (pid <= 4) return "";
        if (_paths.TryGetValue((pid, created), out var path)) return path;
        path = "";
        IntPtr h = OpenProcess(0x1000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION
        if (h != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(1024); int n = sb.Capacity;
                if (QueryFullProcessImageName(h, 0, sb, ref n)) path = sb.ToString();
            }
            finally { CloseHandle(h); }
        }
        _paths[(pid, created)] = path;
        return path;
    }

    // ============================ النوافذ ============================
    private delegate bool EnumProc(IntPtr hwnd, IntPtr lp);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int idx);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int val, int size);

    /// <summary>
    /// النافذة الرئيسية لكل عملية: ظاهرة، بدون مالك، بعنوان، ومو مخفية (cloaked). نوافذ تطبيقات المتجر
    /// تنحسب للتطبيق نفسه، مو لـ ApplicationFrameHost.
    /// </summary>
    private static Dictionary<int, (IntPtr Hwnd, string Title)> MainWindows(List<Raw> raw)
    {
        var frameHosts = raw.Where(r => r.Name.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)).Select(r => r.Pid).ToHashSet();
        var map = new Dictionary<int, (IntPtr, string)>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero) return true;            // GW_OWNER
            if (((long)GetWindowLongPtr(h, -20) & 0x80) != 0) return true;                      // WS_EX_TOOLWINDOW
            if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;   // DWMWA_CLOAKED
            int len = GetWindowTextLength(h);
            if (len == 0) return true;
            GetWindowThreadProcessId(h, out int pid);
            if (frameHosts.Contains(pid))
            {
                int inner = 0;
                EnumChildWindows(h, (c, _) =>
                {
                    GetWindowThreadProcessId(c, out int cp);
                    if (cp != pid) { inner = cp; return false; }
                    return true;
                }, IntPtr.Zero);
                if (inner != 0) pid = inner;
            }
            if (map.ContainsKey(pid)) return true;
            var sb = new StringBuilder(len + 1);
            GetWindowText(h, sb, sb.Capacity);
            map[pid] = (h, sb.ToString());
            return true;
        }, IntPtr.Zero);
        return map;
    }
}

/// <summary>مراقبة العمليات: تغيير الأولوية، التعليق، والإنهاء (مع حماية عمليات النظام).</summary>
public static class ProcessMonitor
{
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
