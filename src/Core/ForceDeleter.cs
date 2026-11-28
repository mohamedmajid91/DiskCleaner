using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using DiskCleaner.Services;

namespace DiskCleaner.Core;

public enum LockerKind { App, Service, Explorer, System }

/// <summary>عملية قافلة ملف (من Restart Manager).</summary>
public sealed record Locker(int Pid, DateTime StartTime, string Name, string ServiceName, LockerKind Kind)
{
    /// <summary>نگدر نسكّرها؟ عمليات النظام والخدمات الحرجة وexplorer ما تتسكّر (ملفاتها تنحذف بإعادة التشغيل).</summary>
    public bool CanClose => Kind switch
    {
        LockerKind.App     => !ProcessMonitor.IsProtected(Pid, Name),
        LockerKind.Service => !string.IsNullOrEmpty(ServiceName) && !ServiceManager.IsCritical(ServiceName),
        _ => false,
    };
}

public sealed record LockScan(List<Locker> Lockers, int FilesChecked, bool Truncated);

public sealed record ForceDeleteResult(int Deleted, int ScheduledForReboot, int Failed, int ClosedProcesses, List<string> Errors);

/// <summary>
/// حذف بالقوة لملف أو مجلد يرفض ويندوز يحذفه:
/// 1) يكشف البرامج/الخدمات القافلة (Restart Manager) ويسكّر غير المحمية،
/// 2) ياخذ الملكية ويعطي المدراء تحكّم كامل إذا الصلاحيات تمنع،
/// 3) اللي يبقى مقفول ينحذف بإعادة التشغيل الجاية (MoveFileEx).
/// ما يتبع الروابط (junction/symlink): يحذف الرابط نفسه بس، والهدف ما ينلمس.
/// مسارات ويندوز الأساسية ممنوعة (SafePaths.IsForceDeleteBlocked).
/// </summary>
public static class ForceDeleter
{
    /// <summary>أقصى عدد ملفات نفحص أقفالها بمجلد واحد (الحذف نفسه ما عنده حد).</summary>
    public const int MaxFilesToCheck = 20000;

    // ============================ منو قافل الملفات (Restart Manager) ============================
    private const int ERROR_MORE_DATA = 234;
    private const int CCH_RM_SESSION_KEY = 32;
    private const int CCH_RM_MAX_APP_NAME = 255;
    private const int CCH_RM_MAX_SVC_NAME = 63;

    private enum RM_APP_TYPE { RmUnknownApp = 0, RmMainWindow = 1, RmOtherWindow = 2, RmService = 3, RmExplorer = 4, RmConsole = 5, RmCritical = 1000 }

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCH_RM_MAX_APP_NAME + 1)] public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCH_RM_MAX_SVC_NAME + 1)] public string strServiceShortName;
        public RM_APP_TYPE ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, StringBuilder strSessionKey);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint pSessionHandle);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint pSessionHandle, uint nFiles, string[] rgsFilenames,
        uint nApplications, IntPtr rgApplications, uint nServices, string[]? rgsServiceNames);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint dwSessionHandle, out uint pnProcInfoNeeded, ref uint pnProcInfo,
        [In, Out] RM_PROCESS_INFO[]? rgAffectedApps, ref uint lpdwRebootReasons);

    /// <summary>يرجّع البرامج والخدمات اللي فاتحة ملفات من هذا المسار (ملف أو مجلد).</summary>
    public static LockScan FindLockers(string path, CancellationToken ct = default)
    {
        var files = WalkFiles(path, MaxFilesToCheck + 1, ct);
        bool truncated = files.Count > MaxFilesToCheck;
        if (truncated) files.RemoveAt(files.Count - 1);
        var lockers = new List<Locker>();
        if (files.Count == 0) return new(lockers, 0, false);

        if (RmStartSession(out uint session, 0, new StringBuilder(CCH_RM_SESSION_KEY + 1)) != 0)
            return new(lockers, 0, truncated);
        try
        {
            for (int i = 0; i < files.Count; i += 500)
            {
                ct.ThrowIfCancellationRequested();
                var batch = files.GetRange(i, Math.Min(500, files.Count - i)).Select(LongPath).ToArray();
                int rr = RmRegisterResources(session, (uint)batch.Length, batch, 0, IntPtr.Zero, 0, null);
                if (rr != 0) { Logger.Log($"RmRegisterResources failed: {rr}"); break; }
            }

            uint needed, count = 0, reasons = 0;
            RM_PROCESS_INFO[]? infos = null;
            int r = RmGetList(session, out needed, ref count, null, ref reasons);
            while (r == ERROR_MORE_DATA)
            {
                infos = new RM_PROCESS_INFO[needed];
                count = needed;
                r = RmGetList(session, out needed, ref count, infos, ref reasons);
            }
            if (r != 0) { Logger.Log($"RmGetList failed: {r}"); return new(lockers, files.Count, truncated); }

            var seen = new HashSet<string>();
            for (int i = 0; infos != null && i < count; i++)
            {
                var info = infos[i];
                int pid = info.Process.dwProcessId;
                string svc = info.ApplicationType == RM_APP_TYPE.RmService ? (info.strServiceShortName ?? "") : "";
                if (!seen.Add($"{pid}|{svc}")) continue;

                string name = ProcName(pid) ?? info.strAppName ?? "?";
                long ft = ((long)info.Process.ProcessStartTime.dwHighDateTime << 32) | (uint)info.Process.ProcessStartTime.dwLowDateTime;
                DateTime start = ft > 0 ? DateTime.FromFileTime(ft) : DateTime.MinValue;

                LockerKind kind = info.ApplicationType switch
                {
                    RM_APP_TYPE.RmService  => LockerKind.Service,
                    RM_APP_TYPE.RmExplorer => LockerKind.Explorer,
                    RM_APP_TYPE.RmCritical => LockerKind.System,
                    _ when name.Equals("explorer", StringComparison.OrdinalIgnoreCase) => LockerKind.Explorer,
                    _ => ProcessMonitor.IsProtected(pid, name) ? LockerKind.System : LockerKind.App,
                };
                lockers.Add(new Locker(pid, start, name, svc, kind));
            }
        }
        finally { RmEndSession(session); }

        return new(lockers.OrderBy(l => l.Kind).ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList(), files.Count, truncated);
    }

    private static string? ProcName(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.ProcessName; } catch { return null; }
    }

    /// <summary>يسكّر البرامج ويوقف الخدمات القابلة للإغلاق. يرجّع عدد اللي تسكّر فعلاً.</summary>
    public static int CloseLockers(IEnumerable<Locker> lockers)
    {
        int closed = 0;
        foreach (var l in lockers.Where(l => l.CanClose))
        {
            try
            {
                if (l.Kind == LockerKind.Service)
                {
                    using var sc = new ServiceController(l.ServiceName);
                    if (sc.Status != ServiceControllerStatus.Stopped && sc.CanStop)
                    {
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
                    }
                    Logger.Log($"Force delete: stopped service {l.ServiceName}");
                    closed++;
                }
                else
                {
                    using var p = Process.GetProcessById(l.Pid);
                    // نفس العملية؟ (حتى ما نسكّر عملية ثانية أخذت نفس الـ PID)
                    if (l.StartTime != DateTime.MinValue && Math.Abs((p.StartTime - l.StartTime).TotalSeconds) > 2) continue;
                    p.Kill();
                    p.WaitForExit(5000);
                    Logger.Log($"Force delete: closed {l.Name} ({l.Pid})");   // ProcessName ما يتقرا بعد ما تسكّر
                    closed++;
                }
            }
            catch (ArgumentException) { closed++; }   // العملية سكّرت بنفسها
            catch (Exception ex) { Logger.Log($"Force delete: could not close {l.Name} ({l.Pid}): {ex.Message}"); }
        }
        return closed;
    }

    // ============================ الحذف ============================
    private sealed class Acc
    {
        public int Deleted, Scheduled, Failed;
        public readonly List<string> Errors = new();
        public void Fail(string path, string why)
        {
            Failed++;
            if (Errors.Count < 50) Errors.Add($"{path}: {why}");
            Logger.Log($"Force delete failed: {path}: {why}");
        }
    }

    /// <summary>يحذف الملف أو المجلد بالقوة. لازم البرنامج يشتغل كمدير.</summary>
    public static ForceDeleteResult ForceDelete(string path, CancellationToken ct = default)
    {
        if (SafePaths.IsForceDeleteBlocked(path))
            throw new InvalidOperationException("Protected Windows location");

        var acc = new Acc();
        using (Privileges.Enable("SeTakeOwnershipPrivilege", "SeRestorePrivilege", "SeBackupPrivilege"))
        {
            var attrs = GetAttributes(path);
            if (attrs == null) acc.Fail(path, "not found");
            else if ((attrs.Value & FileAttributes.Directory) != 0) DeleteDir(path, acc, ct);
            else DeleteFile(path, acc);
        }
        Logger.Log($"Force delete '{path}': deleted {acc.Deleted}, at reboot {acc.Scheduled}, failed {acc.Failed}");
        return new ForceDeleteResult(acc.Deleted, acc.Scheduled, acc.Failed, 0, acc.Errors);
    }

    private static void DeleteDir(string dir, Acc acc, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var attrs = GetAttributes(dir);
        if (attrs == null) return;

        // رابط (junction/symlink): نحذف الرابط بس، وما ندخل للهدف أبداً
        if (IsLink(dir))
        {
            if (TryRemoveDir(dir)) acc.Deleted++;
            else acc.Fail(dir, "link could not be removed");   // ما نجدوله: الحذف عند الإقلاع ممكن يتبع الرابط
            return;
        }

        var entries = ListEntries(dir);
        if (entries == null)
        {
            TakeOwnership(dir, isDir: true);
            entries = ListEntries(dir);
        }
        if (entries == null) { acc.Fail(dir, "cannot list folder contents"); return; }

        foreach (var e in entries)
        {
            var a = GetAttributes(e);
            if (a == null) continue;
            if ((a.Value & FileAttributes.Directory) != 0) DeleteDir(e, acc, ct);
            else DeleteFile(e, acc);
        }

        if (TryRemoveDir(dir)) { acc.Deleted++; return; }
        TakeOwnership(dir, isDir: true);
        if (TryRemoveDir(dir)) { acc.Deleted++; return; }
        // يتسجّل بعد محتوياته، فبإعادة التشغيل ينحذف بعد ما يفرغ
        ScheduleOrFail(dir, acc);
    }

    private static void DeleteFile(string file, Acc acc)
    {
        if (TryDeleteFile(file)) { acc.Deleted++; return; }
        if (IsLink(file)) { acc.Fail(file, "link could not be removed"); return; }
        TakeOwnership(file, isDir: false);
        if (TryDeleteFile(file)) { acc.Deleted++; return; }
        ScheduleOrFail(file, acc);
    }

    private static bool TryDeleteFile(string file)
    {
        if (!IsLink(file)) try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
        try { File.Delete(file); } catch { }
        return GetAttributes(file) == null;
    }

    private static bool TryRemoveDir(string dir)
    {
        if (!IsLink(dir)) try { File.SetAttributes(dir, FileAttributes.Normal); } catch { }
        try { Directory.Delete(dir, recursive: false); } catch { }
        return GetAttributes(dir) == null;
    }

    /// <summary>
    /// junction أو symlink حقيقي. ملفات/مجلدات OneDrive السحابية هي reparse points بدون هدف رابط،
    /// فتنحذف عادي.
    /// </summary>
    private static bool IsLink(string path)
    {
        if (GetAttributes(path) is not { } a || (a & FileAttributes.ReparsePoint) == 0) return false;
        try
        {
            return (a & FileAttributes.Directory) != 0
                ? new DirectoryInfo(path).LinkTarget != null
                : new FileInfo(path).LinkTarget != null;
        }
        catch { return true; }   // ما نعرف: نعامله كرابط (الأأمن)
    }

    private static void ScheduleOrFail(string path, Acc acc)
    {
        if (MoveFileExW(LongPath(path), null, MOVEFILE_DELAY_UNTIL_REBOOT)) { acc.Scheduled++; Logger.Log($"Force delete: scheduled at reboot: {path}"); }
        else acc.Fail(path, $"locked, and scheduling at reboot failed (Win32 error {Marshal.GetLastWin32Error()})");
    }

    private static List<string>? ListEntries(string dir)
    {
        try { return Directory.EnumerateFileSystemEntries(dir).ToList(); }
        catch { return null; }
    }

    /// <summary>خصائص العنصر (ما تتبع الروابط)، أو null إذا مو موجود.</summary>
    private static FileAttributes? GetAttributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch { return FileAttributes.Normal; }   // موجود بس ما نگدر نقرا خصائصه
    }

    // ============================ الملكية والصلاحيات ============================
    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier SystemSid = new(WellKnownSidType.LocalSystemSid, null);

    private const int SE_FILE_OBJECT = 1;
    private const int OWNER_SECURITY_INFORMATION = 0x1;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint SetNamedSecurityInfoW(string pObjectName, int objectType, int securityInfo,
        IntPtr psidOwner, IntPtr psidGroup, IntPtr pDacl, IntPtr pSacl);

    /// <summary>يخلّي المدراء مالكين ويعطيهم مع SYSTEM تحكّم كامل (العنصر راح ينحذف على أي حال).</summary>
    private static void TakeOwnership(string path, bool isDir)
    {
        // دوال الأمان تتبع الروابط: لو استدعيناها على رابط، تغيّر صلاحيات الهدف (ممكن يكون System32)
        if (IsLink(path)) return;
        try
        {
            var sid = new byte[Admins.BinaryLength];
            Admins.GetBinaryForm(sid, 0);
            var h = GCHandle.Alloc(sid, GCHandleType.Pinned);
            try
            {
                uint r = SetNamedSecurityInfoW(LongPath(path), SE_FILE_OBJECT, OWNER_SECURITY_INFORMATION,
                    h.AddrOfPinnedObject(), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (r != 0) Logger.Log($"Take ownership failed ({r}): {path}");
            }
            finally { h.Free(); }

            // المدراء + SYSTEM + حساب البرنامج نفسه، حتى ما نقفل الملف على نفسنا لو المالك ما تغيّر
            var sids = new List<SecurityIdentifier> { Admins, SystemSid };
            using (var me = WindowsIdentity.GetCurrent()) if (me.User != null && !sids.Contains(me.User)) sids.Add(me.User);

            if (isDir)
            {
                var s = new DirectorySecurity();
                s.SetAccessRuleProtection(true, false);
                var inh = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                foreach (var sid2 in sids)
                    s.AddAccessRule(new FileSystemAccessRule(sid2, FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
                new DirectoryInfo(path).SetAccessControl(s);
            }
            else
            {
                var s = new FileSecurity();
                s.SetAccessRuleProtection(true, false);
                foreach (var sid2 in sids)
                    s.AddAccessRule(new FileSystemAccessRule(sid2, FileSystemRights.FullControl, AccessControlType.Allow));
                new FileInfo(path).SetAccessControl(s);
            }
        }
        catch (Exception ex) { Logger.Log($"Take ownership/grant failed for {path}: {ex.Message}"); }
    }

    // ============================ أدوات ============================
    private const int MOVEFILE_DELAY_UNTIL_REBOOT = 0x4;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileExW(string lpExistingFileName, string? lpNewFileName, int dwFlags);

    /// <summary>بادئة \\?\ للمسارات الطويلة (لدوال Win32 المباشرة).</summary>
    private static string LongPath(string p)
    {
        if (p.Length < 240 || p.StartsWith(@"\\?\", StringComparison.Ordinal)) return p;
        return p.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + p[2..] : @"\\?\" + p;
    }

    /// <summary>ملفات المسار (بدون الدخول للروابط)، لحد <paramref name="limit"/> ملف.</summary>
    private static List<string> WalkFiles(string root, int limit, CancellationToken ct)
    {
        var result = new List<string>();
        var a = GetAttributes(root);
        if (a == null) return result;
        // رابط: الحذف يشيل الرابط بس، فما نفحص (ولا نسكّر) شي يخص الهدف
        if (IsLink(root)) return result;
        if ((a.Value & FileAttributes.Directory) == 0) { result.Add(root); return result; }

        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0 && result.Count < limit)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            List<string> entries;
            try { entries = Directory.EnumerateFileSystemEntries(dir).ToList(); } catch { continue; }
            foreach (var e in entries)
            {
                var ea = GetAttributes(e);
                if (ea == null) continue;
                bool isDir = (ea.Value & FileAttributes.Directory) != 0;
                if (isDir) { if (!IsLink(e)) stack.Push(e); }
                else { result.Add(e); if (result.Count >= limit) break; }
            }
        }
        return result;
    }

    /// <summary>تفعيل امتيازات مؤقتاً على توكن البرنامج، وترجع تنطفي عند الـ Dispose.</summary>
    private sealed class Privileges : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct TOKEN_PRIVILEGES { public int Count; public long Luid; public int Attr; }

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr token);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool LookupPrivilegeValueW(string? host, string name, out long luid);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AdjustTokenPrivileges(IntPtr token, [MarshalAs(UnmanagedType.Bool)] bool disableAll,
            ref TOKEN_PRIVILEGES newState, int len, IntPtr prev, IntPtr retLen);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr h);

        private const uint TOKEN_ADJUST_PRIVILEGES = 0x20, TOKEN_QUERY = 0x8;
        private const int SE_PRIVILEGE_ENABLED = 0x2;
        private const int ERROR_NOT_ALL_ASSIGNED = 1300;

        private readonly IntPtr _token;
        private readonly List<long> _enabled = new();

        private Privileges(string[] names)
        {
            using var me = Process.GetCurrentProcess();
            if (!OpenProcessToken(me.Handle, TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out _token)) return;
            foreach (var n in names)
            {
                if (!LookupPrivilegeValueW(null, n, out long luid)) continue;
                var tp = new TOKEN_PRIVILEGES { Count = 1, Luid = luid, Attr = SE_PRIVILEGE_ENABLED };
                if (AdjustTokenPrivileges(_token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero)
                    && Marshal.GetLastWin32Error() != ERROR_NOT_ALL_ASSIGNED)
                    _enabled.Add(luid);
                else Logger.Log($"Privilege not available: {n}");
            }
        }

        public static Privileges Enable(params string[] names) => new(names);

        public void Dispose()
        {
            if (_token == IntPtr.Zero) return;
            foreach (var luid in _enabled)
            {
                var tp = new TOKEN_PRIVILEGES { Count = 1, Luid = luid, Attr = 0 };
                AdjustTokenPrivileges(_token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
            }
            CloseHandle(_token);
        }
    }
}
