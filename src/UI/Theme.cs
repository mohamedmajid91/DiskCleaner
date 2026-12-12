using System.Drawing;
using System.Runtime.InteropServices;

namespace DiskCleaner.UI;

/// <summary>ألوان وخطوط الواجهة (ثيم غامق حالياً، قابل للتوسّع).</summary>
public static class Theme
{
    // لوحة ألوان احترافية محايدة: أزرق أساسي هادئ + رماديات
    public static Color Dark    = Color.FromArgb(30, 31, 34);   // خلفية
    public static Color Panel   = Color.FromArgb(43, 45, 49);   // ألواح
    public static Color TitleBar= Color.FromArgb(34, 37, 45);   // شريط العنوان
    public static Color Accent  = Color.FromArgb(47, 111, 235); // أزرق أساسي
    public static Color AccentH = Color.FromArgb(66, 133, 244);
    public static Color Purple  = Color.FromArgb(45, 122, 90);  // أخضر (زر الرام) - اسم قديم محتفظ به
    public static Color PurpleH = Color.FromArgb(56, 146, 110);
    public static Color Gray    = Color.FromArgb(55, 58, 64);
    public static Color GrayH   = Color.FromArgb(72, 76, 84);
    public static Color TextCol = Color.White;
    public static Color Muted   = Color.FromArgb(150, 156, 166);
    public static Color Link    = Color.FromArgb(96, 165, 240);
    public static Color Keep    = Color.FromArgb(110, 205, 140); // نسخة باقية (المكرّرات)

    public static readonly Font Main = new("Segoe UI", 10F);
    public static readonly Font Bold = new("Segoe UI", 11F, FontStyle.Bold);
    public static readonly Font TitleFont = new("Segoe UI", 15F, FontStyle.Bold);

    // ألوان الرسوم: مجموعة هادئة احترافية (مو زاهية)
    public static readonly Color[] Palette =
    {
        Color.FromArgb(47,111,235),  Color.FromArgb(45,140,110),  Color.FromArgb(205,160,60),
        Color.FromArgb(196,92,92),   Color.FromArgb(96,124,196),  Color.FromArgb(118,166,120),
        Color.FromArgb(150,112,180), Color.FromArgb(158,158,102), Color.FromArgb(84,158,168),
        Color.FromArgb(186,120,84),  Color.FromArgb(110,138,196),  Color.FromArgb(102,166,146),
        Color.FromArgb(198,176,92),
    };

    public static string FormatSize(long b) => Ltr(b switch
    {
        >= 1L << 30 => $"{b / 1073741824.0:N2} GB",
        >= 1L << 20 => $"{b / 1048576.0:N1} MB",
        >= 1L << 10 => $"{b / 1024.0:N0} KB",
        _ => $"{b} B"
    });

    /// <summary>حجم بالجيجا مثل "103.3 GB".</summary>
    public static string Gb(double gb, string format = "0.##") => Ltr($"{gb.ToString(format)} GB");

    /// <summary>
    /// نص لازم يبقى من اليسار لليمين (رقم + وحدة، اسم إنجليزي) داخل واجهة عربية. بدونها
    /// "103.3 GB" تطلع "GB 103.3" بسبب قواعد اتجاه النص (bidi). بالإنجليزي يرجع النص كما هو.
    /// </summary>
    public static string Ltr(string s) => DiskCleaner.Services.Loc.IsRtl ? "‪" + s + "‬" : s;

    /// <summary>جزء عربي (مثل "22 نواة") يبقى متماسك داخل سطر بيه نصوص إنجليزية.</summary>
    public static string Rtl(string s) => DiskCleaner.Services.Loc.IsRtl ? "‫" + s + "‬" : s;

    // ===================== الوضع الغامق للعناصر الأصلية =====================
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hWnd, string? subAppName, string? subIdList);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private const int LVM_GETHEADER = 0x101F;

    /// <summary>
    /// قائمة غامقة بالكامل: رؤوس الأعمدة (كانت بيضاء) وأشرطة التمرير. على ويندوز قديم يرجع للشكل العادي بدون مشاكل.
    /// </summary>
    /// <summary>آخر عمود (المسار) ياخذ العرض المتبقي، حتى ما يبقى فراغ أو ينقص المسار بدون داعي.</summary>
    public static void FillLastColumn(ListView lv)
    {
        void Fit()
        {
            if (lv.Columns.Count == 0) return;
            int used = 0;
            for (int i = 0; i < lv.Columns.Count - 1; i++) used += lv.Columns[i].Width;
            lv.Columns[^1].Width = Math.Max(160, lv.ClientSize.Width - used - 2);
        }
        lv.Resize += (_, _) => Fit();
        lv.HandleCreated += (_, _) => Fit();
    }

    public static void DarkList(ListView lv)
    {
        void Apply()
        {
            SetWindowTheme(lv.Handle, "DarkMode_Explorer", null);
            var header = SendMessage(lv.Handle, LVM_GETHEADER, IntPtr.Zero, IntPtr.Zero);
            if (header != IntPtr.Zero) SetWindowTheme(header, "DarkMode_ItemsView", null);
        }
        if (lv.IsHandleCreated) Apply();
        lv.HandleCreated += (_, _) => Apply();   // يتعاد إنشاؤه عند تغيير الاتجاه (RTL)
    }

    /// <summary>أشرطة تمرير/قوائم منسدلة غامقة (Panel قابل للتمرير، ComboBox).</summary>
    public static void DarkControl(Control c, string theme = "DarkMode_Explorer")
    {
        if (c.IsHandleCreated) SetWindowTheme(c.Handle, theme, null);
        c.HandleCreated += (_, _) => SetWindowTheme(c.Handle, theme, null);
    }

    // ===================== ترتيب الأعمدة =====================
    /// <summary>
    /// الضغط على رأس العمود يرتّب القائمة (ضغطة ثانية تعكس الترتيب). إذا الـ SubItem.Tag رقم أو تاريخ
    /// يترتّب كقيمة (حتى "2 GB" تجي بعد "900 MB")، وإلا كنص.
    /// </summary>
    public static void EnableSorting(ListView lv)
    {
        int col = -1; bool asc = true;
        lv.ColumnClick += (_, e) =>
        {
            asc = e.Column == col ? !asc : true;
            col = e.Column;
            lv.ListViewItemSorter = new ColumnComparer(col, asc);
            lv.Sort();
        };
    }

    private sealed class ColumnComparer(int col, bool asc) : System.Collections.IComparer
    {
        public int Compare(object? x, object? y)
        {
            if (x is not ListViewItem a || y is not ListViewItem b) return 0;
            int r = Cmp(Sub(a), Sub(b));
            return asc ? r : -r;
        }

        private ListViewItem.ListViewSubItem? Sub(ListViewItem it) => col < it.SubItems.Count ? it.SubItems[col] : null;

        private static int Cmp(ListViewItem.ListViewSubItem? a, ListViewItem.ListViewSubItem? b)
        {
            if (a?.Tag is IComparable ta && b?.Tag is { } tb && ta.GetType() == tb.GetType()) return ta.CompareTo(tb);
            string sa = a?.Text ?? "", sb = b?.Text ?? "";
            if (long.TryParse(sa, out var na) && long.TryParse(sb, out var nb)) return na.CompareTo(nb);
            return string.Compare(sa, sb, StringComparison.CurrentCultureIgnoreCase);
        }
    }

    /// <summary>قيمة ترتيب لعمود (حجم بالبايت، نسبة، تاريخ...).</summary>
    public static ListViewItem.ListViewSubItem AddSorted(this ListViewItem it, string text, IComparable sortKey)
    {
        var s = it.SubItems.Add(text);
        s.Tag = sortKey;
        return s;
    }
}
