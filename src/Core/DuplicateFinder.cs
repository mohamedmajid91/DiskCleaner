using System.Security.Cryptography;

namespace DiskCleaner.Core;

public sealed record DuplicateGroup(long Size, List<string> Files)
{
    public long Wasted => Size * (Files.Count - 1);
}

/// <summary>مرحلة الفحص الحالية (للواجهة).</summary>
public enum DupStage { Listing, Comparing }

/// <summary>
/// يكشف الملفات المكرّرة على ثلاث مراحل (كل مرحلة تقلّل الملفات اللي توصل للي بعدها):
/// 1) تجميع حسب الحجم، 2) بصمة سريعة لأول وآخر 64 KB، 3) بصمة SHA-256 كاملة للمتبقي بس.
/// يتخطّى مجلدات النظام (ملفات System32 مرتبطة hardlink بـ WinSxS فتطلع "مكرّرة" وهي مو مكرّرة)،
/// والروابط، والملفات السحابية غير المنزّلة (قراءتها تنزّلها من OneDrive).
/// </summary>
public static class DuplicateFinder
{
    // reparse point + Offline + RecallOnOpen (0x40000) + RecallOnDataAccess (0x400000)
    private const FileAttributes SkipAttrs = FileAttributes.ReparsePoint | FileAttributes.Offline
        | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    private const int Chunk = 64 * 1024;

    /// <param name="progress">(المرحلة، العدد): ملفات مفحوصة أثناء السرد، أو ملفات تمت مقارنتها.</param>
    public static List<DuplicateGroup> Find(string root, long minSize = 1_048_576, CancellationToken ct = default,
        IProgress<(DupStage stage, long count)>? progress = null)
    {
        // 1) اجمع الملفات حسب الحجم
        var bySize = new Dictionary<long, List<string>>();
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(root));
        long listed = 0;
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            foreach (var d in SafePaths.ScanDirs(dir)) stack.Push(d);
            foreach (var f in SafePaths.ScanFiles(dir))
            {
                try
                {
                    if (++listed % 2000 == 0) progress?.Report((DupStage.Listing, listed));
                    if ((f.Attributes & SkipAttrs) != 0) continue;
                    long len = f.Length;
                    if (len < minSize) continue;
                    if (!bySize.TryGetValue(len, out var l)) bySize[len] = l = new List<string>();
                    l.Add(f.FullName);
                }
                catch { }
            }
        }

        // 2) + 3) لكل مجموعة نفس الحجم: بصمة سريعة، وبعدها بصمة كاملة للي تطابقوا بس
        var result = new List<DuplicateGroup>();
        long compared = 0;
        foreach (var (size, files) in bySize)
        {
            if (files.Count < 2) continue;
            foreach (var quick in GroupBy(files, f => QuickHash(f, size), ct))
            {
                compared += quick.Count;
                progress?.Report((DupStage.Comparing, compared));
                // الملفات الصغيرة (≤ 128 KB) البصمة السريعة غطّتها كاملة
                var groups = size <= 2L * Chunk ? new List<List<string>> { quick } : GroupBy(quick, FullHash, ct);
                foreach (var g in groups) result.Add(new DuplicateGroup(size, g));
            }
        }

        return result.OrderByDescending(g => g.Wasted).ToList();
    }

    /// <summary>يجمّع الملفات حسب مفتاح، ويرجّع المجموعات اللي بيها ملفين أو أكثر.</summary>
    private static List<List<string>> GroupBy(List<string> files, Func<string, string?> key, CancellationToken ct)
    {
        var map = new Dictionary<string, List<string>>();
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            var k = key(f);
            if (k == null) continue;
            if (!map.TryGetValue(k, out var l)) map[k] = l = new List<string>();
            l.Add(f);
        }
        return map.Values.Where(g => g.Count > 1).ToList();
    }

    /// <summary>SHA-256 لأول وآخر 64 KB.</summary>
    private static string? QuickHash(string path, long size)
    {
        try
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, Chunk);
            var buf = new byte[Math.Min(size, 2L * Chunk)];
            int n = s.ReadAtLeast(buf.AsSpan(0, (int)Math.Min(size, Chunk)), (int)Math.Min(size, Chunk), throwOnEndOfStream: false);
            if (size > Chunk)
            {
                s.Seek(Math.Max(Chunk, size - Chunk), SeekOrigin.Begin);
                n += s.ReadAtLeast(buf.AsSpan(n), buf.Length - n, throwOnEndOfStream: false);
            }
            return Convert.ToHexString(SHA256.HashData(buf.AsSpan(0, n)));
        }
        catch { return null; }
    }

    /// <summary>
    /// مقارنة بايت ببايت قبل الحذف (مو بالبصمة): يتأكد إن الملفين بعدهم موجودين، بنفس الحجم،
    /// ونفس المحتوى حرفياً الآن، حتى لو تغيّر واحد منهم بعد الفحص.
    /// </summary>
    public static bool SameContent(string a, string b, CancellationToken ct = default)
    {
        try
        {
            if (string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase)) return false;
            using var sa = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.Read, 1);
            using var sb = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.Read, 1);
            if (sa.Length != sb.Length || sa.Length == 0) return false;
            var ba = new byte[1 << 20]; var bb = new byte[1 << 20];
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                int na = sa.ReadAtLeast(ba, ba.Length, throwOnEndOfStream: false);
                int nb = sb.ReadAtLeast(bb, bb.Length, throwOnEndOfStream: false);
                if (na != nb) return false;
                if (na == 0) return true;
                if (!ba.AsSpan(0, na).SequenceEqual(bb.AsSpan(0, nb))) return false;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { return false; }
    }

    // مجلدات ناتج البناء والكاش: نسختها تنحذف قبل نسخة المصدر
    private static readonly string[] Regenerable =
    {
        @"\bin\", @"\obj\", @"\build\", @"\publish\", @"\out\", @"\dist\", @"\.dart_tool\",
        @"\node_modules\", @"\.gradle\", @"\intermediates\", @"\temp\", @"\tmp\", @"\cache\",
    };

    /// <summary>يختار النسخة اللي تنبقى: الأبعد عن مجلدات البناء/الكاش، وبعدها الأقدم، وبعدها المسار الأقصر.</summary>
    public static string PickKeeper(IEnumerable<string> files) =>
        files.OrderBy(f => Regenerable.Count(r => f.Contains(r, StringComparison.OrdinalIgnoreCase)))
             .ThenBy(f => { try { return File.GetCreationTimeUtc(f); } catch { return DateTime.MaxValue; } })
             .ThenBy(f => f.Length)
             .First();

    private static string? FullHash(string path)
    {
        try
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20);
            return Convert.ToHexString(SHA256.HashData(s));
        }
        catch { return null; }
    }
}
