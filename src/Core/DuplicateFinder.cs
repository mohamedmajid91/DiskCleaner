using System.Security.Cryptography;

namespace DiskCleaner.Core;

public sealed record DuplicateGroup(long Size, List<string> Files)
{
    public long Wasted => Size * (Files.Count - 1);
}

/// <summary>
/// يكشف الملفات المكرّرة: يجمّع حسب الحجم ثم يؤكّد بالبصمة (SHA256).
/// يتخطّى مجلدات النظام (ملفات System32 مرتبطة hardlink بـ WinSxS فتطلع "مكرّرة" وهي مو مكرّرة)،
/// والروابط، والملفات السحابية غير المنزّلة (قراءتها تنزّلها من OneDrive).
/// </summary>
public static class DuplicateFinder
{
    // reparse point + Offline + RecallOnOpen (0x40000) + RecallOnDataAccess (0x400000)
    private const FileAttributes SkipAttrs = FileAttributes.ReparsePoint | FileAttributes.Offline
        | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    public static List<DuplicateGroup> Find(string root, long minSize = 1_048_576, CancellationToken ct = default)
    {
        // 1) اجمع الملفات حسب الحجم
        var bySize = new Dictionary<long, List<string>>();
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(root));
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            foreach (var d in SafePaths.ScanDirs(dir)) stack.Push(d);
            foreach (var f in SafePaths.ScanFiles(dir))
            {
                try
                {
                    if ((f.Attributes & SkipAttrs) != 0) continue;
                    long len = f.Length;
                    if (len < minSize) continue;
                    if (!bySize.TryGetValue(len, out var l)) bySize[len] = l = new List<string>();
                    l.Add(f.FullName);
                }
                catch { }
            }
        }

        // 2) للمجموعات ذات نفس الحجم، أكّد بالبصمة
        var result = new List<DuplicateGroup>();
        foreach (var (size, files) in bySize)
        {
            if (files.Count < 2) continue;
            ct.ThrowIfCancellationRequested();
            var byHash = new Dictionary<string, List<string>>();
            foreach (var f in files)
            {
                var h = Hash(f);
                if (h == null) continue;
                if (!byHash.TryGetValue(h, out var l)) byHash[h] = l = new List<string>();
                l.Add(f);
            }
            foreach (var g in byHash.Values)
                if (g.Count > 1) result.Add(new DuplicateGroup(size, g));
        }

        return result.OrderByDescending(g => g.Wasted).ToList();
    }

    private static string? Hash(string path)
    {
        try
        {
            using var s = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(s));
        }
        catch { return null; }
    }
}
