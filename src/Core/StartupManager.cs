using Microsoft.Win32;
using DiskCleaner.Services;

namespace DiskCleaner.Core;

/// <param name="Scope">HKCU، HKLM، أو HKLM32 (برامج 32-bit تحت WOW6432Node).</param>
public sealed record StartupItem(string Name, string Command, string Scope, bool Enabled, bool Suspicious);

/// <summary>
/// يقرأ ويعطّل برامج بدء التشغيل (مفاتيح Run + StartupApproved، تعطيل قابل للتراجع).
/// حالة التفعيل تنحفظ بنفس الـ hive مال البرنامج: ويندوز يقرأ موافقة برامج HKLM من HKLM فقط،
/// فالكتابة بـ HKCU (مثل قبل) ما كانت تعطّل شي.
/// </summary>
public static class StartupManager
{
    private const string Run      = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32    = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    private static readonly string[] Scopes = { "HKCU", "HKLM", "HKLM32" };

    /// <summary>الجذر، مفتاح Run، ومفتاح الموافقة لكل نطاق.</summary>
    private static (RegistryKey root, string run, string approved) Locate(string scope) => scope switch
    {
        "HKCU"   => (Registry.CurrentUser,  Run,   Approved + "Run"),
        "HKLM"   => (Registry.LocalMachine, Run,   Approved + "Run"),
        "HKLM32" => (Registry.LocalMachine, Run32, Approved + "Run32"),
        _ => throw new ArgumentException($"Unknown startup scope: {scope}", nameof(scope))
    };

    public static List<StartupItem> List()
    {
        var items = new List<StartupItem>();
        foreach (var s in Scopes) Read(s, items);
        return items;
    }

    private static void Read(string scope, List<StartupItem> items)
    {
        try
        {
            var (root, runPath, approvedPath) = Locate(scope);
            using var run = root.OpenSubKey(runPath);
            if (run == null) return;
            using var approved = root.OpenSubKey(approvedPath);
            foreach (var name in run.GetValueNames())
            {
                if (string.IsNullOrEmpty(name)) continue;           // القيمة الافتراضية
                string cmd = run.GetValue(name)?.ToString() ?? "";
                bool enabled = true;
                var b = approved?.GetValue(name) as byte[];
                if (b is { Length: > 0 }) enabled = (b[0] & 0x01) == 0;   // فردي => معطّل
                items.Add(new StartupItem(name, cmd, scope, enabled, IsSuspicious(cmd)));
            }
        }
        catch (Exception ex) { Logger.Log($"Startup read {scope} failed: {ex.Message}"); }
    }

    /// <summary>يعلّم كمشبوه إذا كان يشتغل من Temp أو مجلدات مؤقتة (نمط شائع للبرمجيات الضارة).</summary>
    private static bool IsSuspicious(string command)
    {
        var c = command.ToLowerInvariant();
        return c.Contains(@"\temp\") || c.Contains(@"\appdata\local\temp") || c.Contains(@"\windows\temp")
            || c.Contains(@"\downloads\") || c.Contains(@"\programdata\") && c.Contains(".exe") && !c.Contains(@"\microsoft\");
    }

    /// <summary>يفعّل/يعطّل عنصر بدء تشغيل (يكتب StartupApproved بنفس الـ hive، بدون حذف مفتاح Run).</summary>
    public static void SetEnabled(StartupItem item, bool enable)
    {
        try
        {
            var (root, _, approvedPath) = Locate(item.Scope);
            using var k = root.CreateSubKey(approvedPath, true);
            var b = (k.GetValue(item.Name) as byte[]) ?? new byte[12];
            if (b.Length < 12) Array.Resize(ref b, 12);
            b[0] = (byte)(enable ? 0x02 : 0x03);
            // البايتات 4..11 = وقت التعطيل (FILETIME) مثل ما يكتبه مدير المهام
            long ft = enable ? 0 : DateTime.UtcNow.ToFileTimeUtc();
            BitConverter.GetBytes(ft).CopyTo(b, 4);
            k.SetValue(item.Name, b, RegistryValueKind.Binary);
            Logger.Log($"Startup '{item.Name}' ({item.Scope}) {(enable ? "enabled" : "disabled")}");
        }
        catch (Exception ex) { Logger.Log($"Startup set '{item.Name}' ({item.Scope}) failed: {ex.Message}"); }
    }
}
