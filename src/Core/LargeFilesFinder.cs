namespace DiskCleaner.Core;

public sealed record FileEntry(string Path, long Size);

/// <summary>
/// يبحث عن أكبر الملفات في قرص/مجلد. يتخطّى مجلدات النظام المحمية (Windows، Program Files...)
/// والروابط (junction/symlink) حتى ما يعرض ملفات نظام للحذف ولا يدخل بحلقة.
/// يحتفظ بأكبر <c>top</c> ملف بس (كومة صغيرة) بدل ما يخزّن ملايين الملفات بالذاكرة.
/// </summary>
public static class LargeFilesFinder
{
    /// <param name="progress">عدد الملفات المفحوصة لحد الآن (يُبلَّغ كل ~2000 ملف).</param>
    public static List<FileEntry> Find(string root, int top = 50, CancellationToken ct = default, IProgress<long>? progress = null)
    {
        var heap = new PriorityQueue<FileEntry, long>(top + 1);   // أصغر عنصر بالرأس
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(root));
        long scanned = 0;

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();

            foreach (var d in SafePaths.ScanDirs(dir)) stack.Push(d);
            foreach (var f in SafePaths.ScanFiles(dir))
            {
                long len;
                try { len = f.Length; } catch { continue; }
                if (++scanned % 2000 == 0) progress?.Report(scanned);
                if (heap.Count < top) heap.Enqueue(new FileEntry(f.FullName, len), len);
                else if (heap.TryPeek(out _, out long min) && len > min) heap.EnqueueDequeue(new FileEntry(f.FullName, len), len);
            }
        }
        progress?.Report(scanned);

        var result = new List<FileEntry>(heap.Count);
        while (heap.Count > 0) result.Add(heap.Dequeue());
        result.Reverse();   // الأكبر أولاً
        return result;
    }
}
