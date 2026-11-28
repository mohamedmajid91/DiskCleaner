using System.DirectoryServices;
using System.DirectoryServices.AccountManagement;
using System.Runtime.InteropServices;
using DiskCleaner.Services;

namespace DiskCleaner.Core;

public sealed record LocalUserInfo(string Name, string FullName, string Description, bool Enabled, bool PasswordNeverExpires, DateTime? LastLogon);
public sealed record LocalGroupInfo(string Name, string Description);

public enum UserAction { Delete, Disable, Rename, RemoveFromGroup }

/// <summary>إدارة المستخدمين والمجموعات المحليين (مثل lusrmgr) عبر AccountManagement.</summary>
public static partial class UserManager
{
    private static PrincipalContext Machine() => new(ContextType.Machine);

    // مجموعة Administrators بالـ SID (اسمها يتترجم حسب لغة ويندوز)
    private const string AdminsSid = "S-1-5-32-544";

    // ---------------- حمايات ----------------
    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSQuerySessionInformationW(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);

    [LibraryImport("wtsapi32.dll")]
    private static partial void WTSFreeMemory(IntPtr memory);

    private const int WTS_CURRENT_SESSION = -1, WTSUserName = 5;

    /// <summary>
    /// الحسابات الحالية: حساب البرنامج + المستخدم الداخل للجلسة
    /// (يختلفان إذا رفع الصلاحية بحساب مدير ثاني).
    /// </summary>
    public static HashSet<string> CurrentAccounts()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Environment.UserName };
        try
        {
            if (WTSQuerySessionInformationW(IntPtr.Zero, WTS_CURRENT_SESSION, WTSUserName, out var buf, out _))
            {
                try { var n = Marshal.PtrToStringUni(buf); if (!string.IsNullOrWhiteSpace(n)) set.Add(n); }
                finally { WTSFreeMemory(buf); }
            }
        }
        catch { }
        return set;
    }

    /// <summary>
    /// سبب منع العملية (مفتاح ترجمة) أو null إذا مسموحة: ما نحذف/نعطّل/نطلّع من Administrators
    /// الحساب الحالي ولا آخر مدير مفعّل، وما نعيد تسمية الحساب الحالي.
    /// </summary>
    public static string? BlockReason(UserAction action, string user, string? group = null)
    {
        bool self = CurrentAccounts().Contains(user);
        switch (action)
        {
            case UserAction.Delete:
            case UserAction.Disable:
                if (self) return "userGuardSelf";
                return IsLastEnabledAdmin(user) ? "userGuardLastAdmin" : null;
            case UserAction.Rename:
                return self ? "cantRenameSelf" : null;
            case UserAction.RemoveFromGroup:
                if (group == null || !IsAdminsGroup(group)) return null;
                if (self) return "userGuardSelfAdmin";
                return IsLastEnabledAdmin(user) ? "userGuardLastAdmin" : null;
            default:
                return null;
        }
    }

    private static bool IsAdminsGroup(string group)
    {
        try
        {
            using var ctx = Machine();
            using var g = GroupPrincipal.FindByIdentity(ctx, group);
            return g?.Sid?.Value == AdminsSid;
        }
        catch { return false; }
    }

    /// <summary>المستخدم مدير مفعّل وما في غيره؟ (إذا ما نگدر نتأكد ما نمنع)</summary>
    private static bool IsLastEnabledAdmin(string user)
    {
        var all = EnabledLocalAdminsExcept(null);
        var others = EnabledLocalAdminsExcept(user);
        return all is int a && others is int o && a > o && o == 0;
    }

    /// <summary>
    /// عدد أعضاء Administrators المفعّلين (عدا المستثنى). يرجّع null إذا فشلت القراءة أو المجموعة بيها
    /// مجموعات ثانية أو حسابات دومين — وقتها ما نعرف العدد الحقيقي فما نمنع شي.
    /// </summary>
    private static int? EnabledLocalAdminsExcept(string? excluded)
    {
        try
        {
            using var ctx = Machine();
            using var g = GroupPrincipal.FindByIdentity(ctx, IdentityType.Sid, AdminsSid);
            if (g == null) return null;
            using var members = g.GetMembers();
            int n = 0;
            foreach (var m in members)
            {
                using (m)
                {
                    if (m is not UserPrincipal u || u.ContextType != ContextType.Machine) return null;
                    if (excluded != null && string.Equals(u.SamAccountName, excluded, StringComparison.OrdinalIgnoreCase)) continue;
                    if (u.Enabled == true) n++;
                }
            }
            return n;
        }
        catch { return null; }
    }

    // ---------------- المستخدمون ----------------
    public static List<LocalUserInfo> ListUsers()
    {
        var list = new List<LocalUserInfo>();
        try
        {
            using var ctx = Machine();
            using var searcher = new PrincipalSearcher(new UserPrincipal(ctx));
            foreach (var p in searcher.FindAll())
            {
                if (p is not UserPrincipal u) continue;
                try
                {
                    list.Add(new LocalUserInfo(
                        u.SamAccountName ?? u.Name ?? "",
                        u.DisplayName ?? "",
                        u.Description ?? "",
                        u.Enabled ?? true,
                        u.PasswordNeverExpires,
                        u.LastLogon));
                }
                catch { }
                finally { u.Dispose(); }
            }
        }
        catch (Exception ex) { Logger.Log($"ListUsers failed: {ex.Message}"); }
        return list.OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static void CreateUser(string name, string password, string fullName, string description)
    {
        using var ctx = Machine();
        using var u = new UserPrincipal(ctx) { Name = name, DisplayName = fullName, Description = description, Enabled = true };
        u.SetPassword(password);
        u.Save();
        Logger.Log($"User created: {name}");
    }

    public static void DeleteUser(string name)
    {
        using var ctx = Machine();
        using var u = UserPrincipal.FindByIdentity(ctx, name) ?? throw new InvalidOperationException("User not found");
        u.Delete();
        Logger.Log($"User deleted: {name}");
    }

    public static void SetPassword(string name, string password)
    {
        using var ctx = Machine();
        using var u = UserPrincipal.FindByIdentity(ctx, name) ?? throw new InvalidOperationException("User not found");
        u.SetPassword(password);
        u.Save();
        Logger.Log($"Password reset: {name}");
    }

    public static void SetEnabled(string name, bool enabled)
    {
        using var ctx = Machine();
        using var u = UserPrincipal.FindByIdentity(ctx, name) ?? throw new InvalidOperationException("User not found");
        u.Enabled = enabled; u.Save();
        Logger.Log($"User {name} enabled={enabled}");
    }

    /// <summary>إعادة تسمية اسم الدخول (يحتفظ بالـ SID — لا يغيّر مجلد البروفايل).</summary>
    public static void RenameUser(string oldName, string newName)
    {
        using var computer = new DirectoryEntry($"WinNT://{Environment.MachineName},computer");
        using var user = computer.Children.Find(oldName, "user");
        user.Rename(newName);
        user.CommitChanges();
        Logger.Log($"User renamed: {oldName} -> {newName}");
    }

    public static void SetPasswordNeverExpires(string name, bool value)
    {
        using var ctx = Machine();
        using var u = UserPrincipal.FindByIdentity(ctx, name) ?? throw new InvalidOperationException("User not found");
        u.PasswordNeverExpires = value; u.Save();
        Logger.Log($"User {name} pwdNeverExpires={value}");
    }

    // ---------------- المجموعات ----------------
    public static List<LocalGroupInfo> ListGroups()
    {
        var list = new List<LocalGroupInfo>();
        try
        {
            using var ctx = Machine();
            using var searcher = new PrincipalSearcher(new GroupPrincipal(ctx));
            foreach (var p in searcher.FindAll())
            {
                if (p is not GroupPrincipal g) continue;
                try { list.Add(new LocalGroupInfo(g.SamAccountName ?? g.Name ?? "", g.Description ?? "")); }
                catch { } finally { g.Dispose(); }
            }
        }
        catch (Exception ex) { Logger.Log($"ListGroups failed: {ex.Message}"); }
        return list.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static List<string> GroupMembers(string group)
    {
        var members = new List<string>();
        try
        {
            using var ctx = Machine();
            using var g = GroupPrincipal.FindByIdentity(ctx, group);
            if (g == null) return members;
            foreach (var m in g.GetMembers()) { try { members.Add(m.SamAccountName ?? m.Name ?? ""); } catch { } finally { m.Dispose(); } }
        }
        catch (Exception ex) { Logger.Log($"GroupMembers failed: {ex.Message}"); }
        return members.OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static void AddToGroup(string user, string group)
    {
        using var ctx = Machine();
        using var g = GroupPrincipal.FindByIdentity(ctx, group) ?? throw new InvalidOperationException("Group not found");
        g.Members.Add(ctx, IdentityType.SamAccountName, user);
        g.Save();
        Logger.Log($"Added {user} to {group}");
    }

    public static void RemoveFromGroup(string user, string group)
    {
        using var ctx = Machine();
        using var g = GroupPrincipal.FindByIdentity(ctx, group) ?? throw new InvalidOperationException("Group not found");
        g.Members.Remove(ctx, IdentityType.SamAccountName, user);
        g.Save();
        Logger.Log($"Removed {user} from {group}");
    }
}
