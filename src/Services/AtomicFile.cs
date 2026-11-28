namespace DiskCleaner.Services;

/// <summary>
/// كتابة آمنة: يكتب لملف مؤقت ثم يبدّله بالأصلي بخطوة وحدة، فإذا طفى الجهاز أو تعطّل البرنامج
/// بنص الكتابة يبقى الملف القديم سليم بدل ما يصير نص ملف (والإعدادات/السجل تضيع).
/// </summary>
public static class AtomicFile
{
    public static void WriteAllText(string path, string text)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, overwrite: true);
    }
}
