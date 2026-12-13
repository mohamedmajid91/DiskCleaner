using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace DiskCleaner.Core;

/// <summary>وين موجود الملف: يحدد إذا تشغيل برنامج من هناك طبيعي أو لا.</summary>
public enum FileArea { Windows, StoreApp, ProgramFiles, UserPrograms, ProgramData, AppData, Temp, Downloads, UserFolder, Other }

/// <summary>حالة التوقيع الرقمي. Unknown = ما انفحص (ملفات ويندوز وتطبيقات المتجر موقّعة بالكتالوج).</summary>
public enum SignState { Unknown, Valid, None, Invalid }

/// <summary>معلومات ملف برنامج: الوصف، الشركة، التوقيع، والموقع.</summary>
public sealed record ExeFacts(string Path, bool Exists, string Description, string Company, string Version,
    string Signer, SignState Sign, FileArea Area)
{
    public static readonly ExeFacts Empty = new("", false, "", "", "", "", SignState.Unknown, FileArea.Other);

    /// <summary>الناشر للعرض: الموقّع الموثّق إن وجد، وإلا الشركة من معلومات الإصدار.</summary>
    public string Publisher => Signer.Length > 0 ? Signer : Company;

    public bool IsMicrosoft =>
        Publisher.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) ||
        (Area == FileArea.Windows && Company.Length == 0);

    /// <summary>يشتغل من مجلد مؤقت أو التنزيلات: البرامج الطبيعية تشتغل من Program Files.</summary>
    public bool RunsFromTemp => Exists && Area is FileArea.Temp or FileArea.Downloads;

    /// <summary>الاسم الواضح: وصف الملف، وإلا اسمه بدون الامتداد.</summary>
    public string FriendlyName(string fallback) =>
        Description.Length > 0 ? Description : Path.Length > 0 ? System.IO.Path.GetFileNameWithoutExtension(Path) : fallback;
}

/// <summary>
/// يقرأ معلومات ملفات البرامج (مع ذاكرة مؤقتة لكل مسار)، يستخرج مسار البرنامج من سطر أوامر،
/// ويفحص التوقيع الرقمي بدون اتصال بالإنترنت.
/// </summary>
public static class FileFacts
{
    private static readonly ConcurrentDictionary<string, ExeFacts> Cache = new(StringComparer.OrdinalIgnoreCase);
    private const StringComparison OIC = StringComparison.OrdinalIgnoreCase;

    private static readonly string WinDir = Norm(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
    private static readonly string[] ProgramDirs = new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86),
    }.Where(p => p.Length > 0).Select(Norm).ToArray();
    private static readonly string StoreApps = Norm(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps"));
    private static readonly string ProgramData = Norm(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
    private static readonly string LocalApp = Norm(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    private static readonly string Profile = Norm(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    private static readonly string UsersRoot = Norm(Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) ?? @"C:\Users");

    private static string Norm(string p) => p.TrimEnd('\\') + "\\";
    private static bool Under(string path, string dir) => path.StartsWith(dir, OIC);

    /// <summary>معلومات الملف (من الذاكرة المؤقتة إن وجدت). <paramref name="verify"/> يفحص التوقيع.</summary>
    public static ExeFacts Get(string path, bool verify = true)
    {
        if (string.IsNullOrWhiteSpace(path)) return ExeFacts.Empty;
        if (Cache.TryGetValue(path, out var hit) && (!verify || Verified.ContainsKey(path))) return hit;
        var f = Read(path, verify);
        Cache[path] = f;
        if (verify) Verified[path] = true;   // انفحص مرة: ما نعيد الفحص كل تحديث حتى لو النتيجة Unknown
        return f;
    }

    private static readonly ConcurrentDictionary<string, bool> Verified = new(StringComparer.OrdinalIgnoreCase);

    private static ExeFacts Read(string path, bool verify)
    {
        var area = AreaOf(path);
        if (!File.Exists(path)) return new(path, false, "", "", "", "", SignState.Unknown, area);
        string desc = "", company = "", ver = "";
        try
        {
            var vi = FileVersionInfo.GetVersionInfo(path);
            desc = Clean(vi.FileDescription);
            company = Clean(vi.CompanyName);
            ver = Clean(vi.ProductVersion ?? vi.FileVersion);
        }
        catch { }
        // وصف عام ما يفيد (مثل "Application" أو اسم الملف نفسه) نعامله كفارغ
        if (desc.Equals("Application", OIC) || desc.Equals(Path.GetFileName(path), OIC)) desc = "";

        string signer = "";
        var sign = SignState.Unknown;
        if (verify && area is not (FileArea.Windows or FileArea.StoreApp))
        {
            sign = VerifySignature(path);
            if (sign == SignState.Valid) signer = SignerName(path);
        }
        return new(path, true, desc, company, ver, signer, sign, area);
    }

    private static string Clean(string? s) => (s ?? "").Replace('\0', ' ').Trim();

    public static FileArea AreaOf(string path)
    {
        if (path.Length == 0) return FileArea.Other;
        if (Under(path, WinDir)) return Under(path, WinDir + @"Temp\") ? FileArea.Temp : FileArea.Windows;
        if (Under(path, StoreApps)) return FileArea.StoreApp;
        if (ProgramDirs.Any(d => Under(path, d))) return FileArea.ProgramFiles;
        if (Under(path, ProgramData)) return FileArea.ProgramData;
        if (path.Contains(@"\AppData\Local\Temp\", OIC) || Under(path, Norm(Path.GetTempPath()))) return FileArea.Temp;
        if (Under(path, LocalApp + @"Programs\")) return FileArea.UserPrograms;
        if (path.Contains(@"\Downloads\", OIC) && Under(path, UsersRoot)) return FileArea.Downloads;
        if (path.Contains(@"\AppData\", OIC) && Under(path, UsersRoot)) return FileArea.AppData;
        if (Under(path, Profile) || Under(path, UsersRoot)) return FileArea.UserFolder;
        return FileArea.Other;
    }

    // ============================ مسار البرنامج من سطر الأوامر ============================
    /// <summary>
    /// مسار الملف التنفيذي من سطر أوامر (مثل "C:\App\a.exe" --tray، أو مسار بدون علامات تنصيص فيه مسافات،
    /// أو مسار خدمة \SystemRoot\...). لـ rundll32 يرجّع ملف الـ DLL لأنه البرنامج الفعلي.
    /// </summary>
    public static string ExeFromCommand(string command)
    {
        string c = Environment.ExpandEnvironmentVariables(command ?? "").Trim();
        if (c.Length == 0) return "";
        if (c.StartsWith(@"\??\")) c = c[4..];
        if (c.StartsWith(@"\SystemRoot\", OIC)) c = WinDir + c[12..];
        else if (c.StartsWith(@"system32\", OIC) || c.StartsWith(@"SysWOW64\", OIC)) c = WinDir + c;

        string exe, rest;
        if (c.StartsWith('"'))
        {
            int q = c.IndexOf('"', 1);
            exe = q > 0 ? c[1..q] : c.Trim('"');
            rest = q > 0 ? c[(q + 1)..].Trim() : "";
        }
        else (exe, rest) = SplitUnquoted(c);

        exe = Resolve(exe);
        if (Path.GetFileName(exe).Equals("rundll32.exe", OIC) && rest.Length > 0)
        {
            string dll = rest.StartsWith('"') ? rest.Trim('"').Split('"')[0] : rest.Split(',')[0];
            dll = Resolve(dll.Split(',')[0].Trim());
            if (dll.Length > 0) return dll;
        }
        return exe;
    }

    /// <summary>مسار بدون علامات تنصيص: ناخذ لحد ".exe" أو أطول جزء موجود فعلاً.</summary>
    private static (string exe, string rest) SplitUnquoted(string c)
    {
        int e = c.IndexOf(".exe", OIC);
        if (e > 0 && (e + 4 == c.Length || c[e + 4] == ' ' || c[e + 4] == ','))
            return (c[..(e + 4)], c[(e + 4)..].Trim());
        var parts = c.Split(' ');
        for (int n = parts.Length; n >= 1; n--)
        {
            string cand = string.Join(' ', parts.Take(n));
            if (File.Exists(cand)) return (cand, string.Join(' ', parts.Skip(n)));
        }
        return (parts[0], string.Join(' ', parts.Skip(1)));
    }

    /// <summary>اسم بدون مجلد (مثل ctfmon.exe) يندور بـ System32 ثم بالـ PATH.</summary>
    private static string Resolve(string p)
    {
        p = p.Trim();
        if (p.Length == 0 || Path.IsPathRooted(p)) return p;
        foreach (var dir in new[] { WinDir + "System32", WinDir.TrimEnd('\\') }.Concat(
                     (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)))
        {
            try
            {
                string cand = Path.Combine(dir, p);
                if (File.Exists(cand)) return cand;
                if (!p.Contains('.') && File.Exists(cand + ".exe")) return cand + ".exe";
            }
            catch { }
        }
        return p;
    }

    // ============================ الاختصارات ============================
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCoClass { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
    }

    /// <summary>هدف ملف .lnk ومعاملاته، أو فارغ (اختصارات Windows Installer المعلنة ما إلها هدف ملف).</summary>
    public static (string Target, string Args) Shortcut(string lnk)
    {
        object? obj = null;
        try
        {
            obj = new ShellLinkCoClass();
            ((IPersistFile)obj).Load(lnk, 0);
            var link = (IShellLinkW)obj;
            var sb = new StringBuilder(1024);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            var args = new StringBuilder(2048);
            link.GetArguments(args, args.Capacity);
            return (sb.ToString(), args.ToString());
        }
        catch { return ("", ""); }
        finally { if (obj != null) Marshal.ReleaseComObject(obj); }
    }

    // ============================ التوقيع الرقمي ============================
    private static readonly Guid VerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData, pSIPClientData;
        public uint dwUIChoice, fdwRevocationChecks, dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData, pwszURLReference;
        public uint dwProvFlags, dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, ref WINTRUST_DATA data);

    /// <summary>
    /// يفحص التوقيع المضمّن بالملف بدون إنترنت (بدون فحص الإلغاء). ملفات كبيرة جداً ما تنفحص (تاخذ وقت).
    /// </summary>
    public static SignState VerifySignature(string path)
    {
        try { if (new FileInfo(path).Length > 400L * 1024 * 1024) return SignState.Unknown; }
        catch { return SignState.Unknown; }

        var file = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(), pcwszFilePath = path };
        IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        try
        {
            Marshal.StructureToPtr(file, pFile, false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2,              // WTD_UI_NONE
                fdwRevocationChecks = 0,     // WTD_REVOKE_NONE
                dwUnionChoice = 1,           // WTD_CHOICE_FILE
                pFile = pFile,
                dwStateAction = 1,           // WTD_STATEACTION_VERIFY
                dwProvFlags = 0x10 | 0x1000, // بدون فحص الإلغاء، وبدون تنزيل من الإنترنت
            };
            int r = WinVerifyTrust(IntPtr.Zero, VerifyV2, ref data);
            data.dwStateAction = 2;          // WTD_STATEACTION_CLOSE
            WinVerifyTrust(IntPtr.Zero, VerifyV2, ref data);
            return unchecked((uint)r) switch
            {
                0 => SignState.Valid,
                0x800B0100 or 0x800B0003 or 0x800B0001 => SignState.None,   // غير موقّع / نوع ملف غير مدعوم
                // "غير صالح" بس إذا الملف تعدّل بعد توقيعه أو الشهادة ملغية/مرفوضة صراحةً
                0x80096010 or 0x800B010C or 0x800B0111 => SignState.Invalid,
                // باقي الأخطاء (سلسلة شهادات ما اكتملت بدون إنترنت، شهادة منتهية...) مو دليل تلاعب
                _ => SignState.Unknown,
            };
        }
        catch { return SignState.Unknown; }
        finally
        {
            Marshal.DestroyStructure<WINTRUST_FILE_INFO>(pFile);
            Marshal.FreeHGlobal(pFile);
        }
    }

    /// <summary>اسم الجهة الموقّعة (CN من شهادة التوقيع).</summary>
    private static string SignerName(string path)
    {
        try
        {
#pragma warning disable SYSLIB0057
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            return cert.GetNameInfo(X509NameType.SimpleName, false).Trim();
        }
        catch { return ""; }
    }
}
