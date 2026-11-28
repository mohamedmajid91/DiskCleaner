namespace DiskCleaner.Core;

public sealed record FileEntry(string Path, long Size);

/// <summary>
/// يبحث عن أكبر الملفات في قرص/مجلد. يتخطّى مجلدات النظام المحمية (Windows، Program Files...)
/// والروابط (junction/symlink) حتى ما يعرض ملفات نظام للحذف ولا يدخل بحلقة.
/// </summary>
public static class LargeFilesFinder
{
    public static List<FileEntry> Find(string root, int top = 50, CancellationToken ct = default)
    {
        var all = new List<FileEntry>(4096);
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(root));

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();

            foreach (var d in SafePaths.ScanDirs(dir)) stack.Push(d);
            foreach (var f in SafePaths.ScanFiles(dir))
            {
                try { all.Add(new FileEntry(f.FullName, f.Length)); } catch { }
            }
        }

        return all.OrderByDescending(x => x.Size).Take(top).ToList();
    }
}
