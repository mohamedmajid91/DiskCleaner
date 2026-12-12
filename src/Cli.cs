using DiskCleaner.Core;
using DiskCleaner.Services;

namespace DiskCleaner;

/// <summary>وضع التشغيل الصامت من سطر الأوامر: DiskCleaner.exe /clean /silent</summary>
public static class Cli
{
    public static bool WantsSilentClean(string[] args) =>
        args.Any(a => a.Equals("/clean", StringComparison.OrdinalIgnoreCase));

    public static int RunSilentClean(string[] args)
    {
        try
        {
            Logger.Log("CLI silent clean started");
            var settings = AppSettings.Load();
            // سلة المحذوفات ما تنفرغ أبداً بالتنظيف الصامت/المجدول: المستخدم يمكن يحتاج يرجّع منها شي
            var cats = Cleaner.Build()
                .Where(c => c.Special != SpecialKind.RecycleBin && !settings.Unchecked.Contains(c.Key))
                .ToList();

            // المحرَّر ينحسب من الفئات نفسها (قبل وبعد)، مو من فرق المساحة الفارغة اللي يتأثر بأي برنامج ثاني يكتب على القرص
            long freedBytes = 0;
            foreach (var c in cats)
            {
                long before = Cleaner.Measure(c).Bytes;
                Cleaner.Clean(c);
                freedBytes += Math.Max(0, before - Cleaner.Measure(c).Bytes);
            }
            double freed = Math.Round(freedBytes / 1073741824.0, 2);

            History.Add(freed, cats.Select(c => c.Key));
            Logger.Log($"CLI clean done. Freed {freed} GB");
            return 0;
        }
        catch (Exception ex) { Logger.Log($"CLI error: {ex}"); return 1; }
    }
}
