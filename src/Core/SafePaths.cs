namespace DiskCleaner.Core;

/// <summary>
/// مسارات النظام المحمية: أدوات الملفات (الكبيرة/المكرّرة) لا تفحصها ولا تحذف منها،
/// وأدوات الفحص ما تتبع الروابط (junction/symlink) حتى ما تدخل بحلقة.
/// </summary>
public static class SafePaths
{
    private const StringComparison OIC = StringComparison.OrdinalIgnoreCase;

    private static readonly string[] ProtectedDirs = BuildProtected();

    // مجلدات نظام في جذر أي قرص
    private static readonly HashSet<string> RootDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "System Volume Information", "$Recycle.Bin", "Recovery", "Config.Msi",
        "$WinREAgent", "$Windows.~BT", "$Windows.~WS"
    };

    // ملفات نظام في جذر أي قرص
    private static readonly HashSet<string> RootFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "pagefile.sys", "hiberfil.sys", "swapfile.sys"
    };

    private static readonly EnumerationOptions Opts = new()
    {
        AttributesToSkip = 0, IgnoreInaccessible = true, RecurseSubdirectories = false
    };

    private static string[] BuildProtected()
    {
        var list = new List<string>();
        void Add(string? p) { if (!string.IsNullOrWhiteSpace(p)) try { list.Add(Normalize(p)); } catch { } }
        Add(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        var pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (!string.IsNullOrEmpty(pd)) Add(Path.Combine(pd, "Microsoft"));
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>مسار كامل بدون فاصل بالنهاية (C:\ يصير C:).</summary>
    public static string Normalize(string path) => Path.GetFullPath(path).TrimEnd('\\', '/');

    /// <summary>هل <paramref name="full"/> هو <paramref name="parent"/> نفسه أو داخله؟ (الاثنين مُطبّعين)</summary>
    public static bool IsUnder(string full, string parent) =>
        full.Equals(parent, OIC) || full.StartsWith(parent + "\\", OIC);

    /// <summary>مسار نظام لا يُفحص ولا يُحذف (Windows، Program Files، ملفات/مجلدات النظام بجذر القرص).</summary>
    public static bool IsProtected(string path)
    {
        string full;
        try { full = Normalize(path); } catch { return true; }   // مسار غريب = لا تلمسه
        foreach (var p in ProtectedDirs)
            if (IsUnder(full, p)) return true;

        string root = Path.GetPathRoot(full) ?? "";
        string rest = (full.Length > root.Length ? full[root.Length..] : "").TrimStart('\\');
        if (rest.Length == 0) return false;                       // جذر القرص نفسه (يُفحص، ما ينحذف كملف)
        int slash = rest.IndexOf('\\');
        string top = slash < 0 ? rest : rest[..slash];
        if (RootDirs.Contains(top)) return true;
        return slash < 0 && RootFiles.Contains(top);
    }

    // مجلدات ويندوز داخل Program Files (غير اللي اسمها يبدي بـ Windows)
    private static readonly HashSet<string> WindowsProgramDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "Common Files", "Internet Explorer", "Microsoft Update Health Tools", "ModifiableWindowsApps"
    };

    /// <summary>
    /// ممنوع بالحذف بالقوة: جذر القرص، أي شي داخل Windows، المجلدات الأساسية (Program Files، ProgramData،
    /// Users، البروفايل وAppData، سطح المكتب والمستندات...) أو أي مجلد يحتويها، مجلدات ويندوز داخل
    /// Program Files، ProgramData\Microsoft، ملفات/مجلدات النظام بجذر القرص، ملفات الرجستري للمستخدمين،
    /// والبرنامج نفسه. محتويات المجلدات الأساسية (مثل Program Files\Autodesk) مسموحة.
    /// </summary>
    public static bool IsForceDeleteBlocked(string path)
    {
        string full;
        try { full = Normalize(path); } catch { return true; }
        string root = (Path.GetPathRoot(full) ?? "").TrimEnd('\\', '/');
        if (full.Length <= root.Length) return true;                              // جذر القرص

        static string? Sf(Environment.SpecialFolder f)
        { var p = Environment.GetFolderPath(f); return string.IsNullOrEmpty(p) ? null : p; }

        string? win = Sf(Environment.SpecialFolder.Windows);
        if (win != null && IsUnder(full, Normalize(win))) return true;           // داخل ويندوز

        string? profile = Sf(Environment.SpecialFolder.UserProfile);
        var core = new List<string?>
        {
            win, Sf(Environment.SpecialFolder.ProgramFiles), Sf(Environment.SpecialFolder.ProgramFilesX86),
            Sf(Environment.SpecialFolder.CommonProgramFiles), Sf(Environment.SpecialFolder.CommonProgramFilesX86),
            Sf(Environment.SpecialFolder.CommonApplicationData), profile,
            profile == null ? null : Path.GetDirectoryName(profile),             // C:\Users
            profile == null ? null : Path.Combine(profile, "Downloads"),
            Sf(Environment.SpecialFolder.LocalApplicationData), Sf(Environment.SpecialFolder.ApplicationData),
            Sf(Environment.SpecialFolder.Desktop), Sf(Environment.SpecialFolder.MyDocuments),
            Sf(Environment.SpecialFolder.MyPictures), Sf(Environment.SpecialFolder.MyMusic), Sf(Environment.SpecialFolder.MyVideos),
            Sf(Environment.SpecialFolder.CommonDesktopDirectory), Sf(Environment.SpecialFolder.CommonDocuments),
            Sf(Environment.SpecialFolder.StartMenu), Sf(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetEnvironmentVariable("OneDrive"), Path.GetTempPath(),
        };
        foreach (var c in core)
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            string n; try { n = Normalize(c); } catch { continue; }
            if (IsUnder(n, full)) return true;                                    // المجلد نفسه أو مجلد يحتويه
        }

        // مجلدات ويندوز داخل Program Files
        foreach (var pf in new[] { Sf(Environment.SpecialFolder.ProgramFiles), Sf(Environment.SpecialFolder.ProgramFilesX86) })
        {
            if (pf == null) continue;
            string npf = Normalize(pf);
            if (!IsUnder(full, npf) || full.Length == npf.Length) continue;
            string top = full[(npf.Length + 1)..].Split('\\')[0];
            if (top.StartsWith("Windows", OIC) || WindowsProgramDirs.Contains(top)) return true;
        }

        string? pd = Sf(Environment.SpecialFolder.CommonApplicationData);
        if (pd != null && IsUnder(full, Normalize(Path.Combine(pd, "Microsoft")))) return true;

        // ملفات/مجلدات النظام بجذر القرص
        string rest = full[root.Length..].TrimStart('\\');
        int slash = rest.IndexOf('\\');
        string first = slash < 0 ? rest : rest[..slash];
        if (RootDirs.Contains(first) || (slash < 0 && RootFiles.Contains(first))) return true;

        // بروفايلات كل المستخدمين: C:\Users\X و X\AppData و AppData\Local|Roaming|LocalLow
        if (profile != null && Path.GetDirectoryName(profile) is { } users && IsUnder(full, Normalize(users)))
        {
            var segs = full[(Normalize(users).Length + 1)..].Split('\\');
            if (segs.Length == 1) return true;
            if (segs[1].Equals("AppData", OIC) && segs.Length <= 3) return true;
        }

        // ملفات الرجستري للمستخدم (حذفها يخرّب البروفايل)
        string name = Path.GetFileName(full);
        if (name.StartsWith("ntuser.", OIC) || name.StartsWith("usrclass.dat", OIC)) return true;

        // البرنامج نفسه والمجلد اللي هو بيه
        string exe = App.ExePath;
        if (!string.IsNullOrEmpty(exe))
        {
            try { if (IsUnder(Normalize(exe), full)) return true; } catch { }
        }
        return false;
    }

    /// <summary>المجلدات الفرعية القابلة للفحص: بدون روابط وبدون مجلدات النظام المحمية.</summary>
    public static List<DirectoryInfo> ScanDirs(DirectoryInfo dir)
    {
        List<DirectoryInfo> subs;
        try { subs = dir.EnumerateDirectories("*", Opts).ToList(); } catch { return new(); }
        return subs.Where(d => !IsLink(d) && !IsProtected(d.FullName)).ToList();
    }

    /// <summary>ملفات المجلد (بدون ملفات النظام اللي بجذر القرص).</summary>
    public static List<FileInfo> ScanFiles(DirectoryInfo dir)
    {
        List<FileInfo> files;
        try { files = dir.EnumerateFiles("*", Opts).ToList(); } catch { return new(); }
        bool isRoot = string.Equals(Path.GetPathRoot(dir.FullName), dir.FullName, OIC);
        return isRoot ? files.Where(f => !RootFiles.Contains(f.Name)).ToList() : files;
    }

    /// <summary>
    /// junction أو symlink (يُتخطّى حتى ما ندخل بحلقة). مجلدات OneDrive السحابية هي reparse points
    /// بدون هدف رابط، فتبقى قابلة للفحص.
    /// </summary>
    private static bool IsLink(DirectoryInfo d)
    {
        if ((d.Attributes & FileAttributes.ReparsePoint) == 0) return false;
        try { return d.LinkTarget != null; } catch { return true; }
    }
}
