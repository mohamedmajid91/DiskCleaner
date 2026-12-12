namespace DiskCleaner.Core;

public enum SpecialKind { None, RecycleBin, DeliveryOptimization }

/// <summary>فئة تنظيف واحدة: اسمها، مساراتها، وسلوكها الخاص.</summary>
public class CleanCategory
{
    public required string Key { get; init; }
    public required string NameEn { get; init; }
    public required string NameAr { get; init; }

    /// <summary>مسارات مجلدات يُحذف محتواها.</summary>
    public string[] Paths { get; init; } = Array.Empty<string>();

    /// <summary>أنماط ملفات مفردة (wildcards).</summary>
    public string[] Files { get; init; } = Array.Empty<string>();

    /// <summary>مسارات ديناميكية (مثل بروفايلات Firefox).</summary>
    public Func<IEnumerable<string>>? Dynamic { get; init; }

    /// <summary>خدمات توقف قبل الحذف وترجع بعده.</summary>
    public string[] Services { get; init; } = Array.Empty<string>();

    public SpecialKind Special { get; init; } = SpecialKind.None;

    /// <summary>إذا أكبر من صفر: الملفات الأحدث من هذا العدد من الساعات ما تنحسب وما تنحذف.</summary>
    public int MinAgeHours { get; init; }

    /// <summary>البرنامج صاحب الكاش (للعرض) وأسماء عملياته: وهو مفتوح ملفاته المستخدمة ما تنحذف.</summary>
    public string AppName { get; init; } = "";
    public string[] Processes { get; init; } = Array.Empty<string>();

    public string Name(string lang) => lang == "ar" ? NameAr : NameEn;

    /// <summary>
    /// كل المسارات مرة وحدة: مجلد Temp الخاص بالمستخدم ينوصل له بطريقين (GetTempPath و AppData\Local\Temp)،
    /// وبدون هذا كان حجمه ينحسب مرتين.
    /// </summary>
    public IEnumerable<string> ResolvePaths()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var all = Paths.AsEnumerable();
        if (Dynamic != null) all = all.Concat(Dynamic());
        foreach (var p in all)
        {
            if (string.IsNullOrEmpty(p)) continue;
            string key;
            try { key = Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); } catch { continue; }
            if (seen.Add(key)) yield return p;
        }
    }
}
