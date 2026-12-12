using System.Drawing;
using System.Runtime.InteropServices;

namespace DiskCleaner.UI;

/// <summary>ألوان وخطوط الواجهة (ثيم غامق حالياً، قابل للتوسّع).</summary>
public static class Theme
{
    // ألوان ويندوز 11 (الوضع الغامق): نفس قيم Fluent بإعدادات ويندوز، ولون التمييز من إعدادات المستخدم
    public static Color Dark     = Color.FromArgb(32, 32, 32);   // خلفية النافذة
    public static Color Sidebar  = Color.FromArgb(32, 32, 32);   // القائمة الجانبية (نفس الخلفية مثل الإعدادات)
    public static Color TitleBar = Color.FromArgb(32, 32, 32);
    public static Color Panel    = Color.FromArgb(43, 43, 43);   // بطاقات وقوائم
    public static Color Stroke   = Color.FromArgb(58, 58, 58);   // حدود خفيفة
    public static Color Accent   = SystemAccent();
    public static Color AccentH  = Blend(Accent, Color.FromArgb(32, 32, 32), 0.9);
    public static Color Gray     = Color.FromArgb(45, 45, 45);   // زر ثانوي
    public static Color GrayH    = Color.FromArgb(55, 55, 55);
    public static Color Purple   = Gray;                         // اسم قديم: صار زر ثانوي (لون واحد أساسي مثل ويندوز)
    public static Color PurpleH  = GrayH;
    public static Color Danger   = Color.FromArgb(196, 43, 28);  // أحمر ويندوز
    public static Color DangerH  = Color.FromArgb(214, 60, 45);
    public static Color Disabled = Color.FromArgb(40, 40, 40);
    public static Color DisabledText = Color.FromArgb(110, 110, 110);
    public static Color NavSelected  = Color.FromArgb(45, 45, 45);
    public static Color NavHover     = Color.FromArgb(40, 40, 40);
    public static Color TextCol  = Color.White;
    public static Color Muted    = Color.FromArgb(180, 180, 180);
    public static Color Link     = Accent;
    public static Color Keep     = Color.FromArgb(108, 203, 95); // أخضر نجاح ويندوز (النسخة الباقية)
    public static Color Caution  = Color.FromArgb(240, 170, 60);
    public static Color Stripe   = Color.FromArgb(50, 50, 50);   // تمييز المجموعات بالتناوب
    public static Color CardStroke = Color.FromArgb(29, 29, 29); // حد البطاقات (أغمق من الخلفية مثل ويندوز)
    public static Color CardHover  = Color.FromArgb(50, 50, 50);
    public static Color Track      = Color.FromArgb(62, 62, 62); // مسار الأشرطة والحلقات

    /// <summary>
    /// لون التمييز من إعدادات ويندوز (Personalization > Colors). بالوضع الغامق ويندوز يستخدم
    /// الدرجة الفاتحة الثانية من لوحة التمييز، فناخذها نفسها. إذا ما انقرأت: أزرق ويندوز الافتراضي.
    /// </summary>
    private static Color SystemAccent()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
            if (k?.GetValue("AccentPalette") is byte[] p && p.Length >= 8)
                return Color.FromArgb(p[4], p[5], p[6]);
        }
        catch { }
        return Color.FromArgb(76, 194, 255);
    }

    public static Color Blend(Color a, Color b, double t) => Color.FromArgb(
        (int)(a.R * t + b.R * (1 - t)), (int)(a.G * t + b.G * (1 - t)), (int)(a.B * t + b.B * (1 - t)));

    /// <summary>لون نص مقروء فوق خلفية: أسود على الفاتح، أبيض على الغامق.</summary>
    public static Color OnAccent(Color bg) => (bg.R * 299 + bg.G * 587 + bg.B * 114) / 1000 > 140 ? Color.Black : Color.White;

    public static bool IsAccentFill(Color c) => c.ToArgb() == Accent.ToArgb() || c.ToArgb() == AccentH.ToArgb();

    public static readonly Font Main = new("Segoe UI", 10F);
    public static readonly Font Bold = new("Segoe UI Semibold", 11F);
    public static readonly Font Semi = new("Segoe UI Semibold", 10F);
    public static readonly Font Small = new("Segoe UI", 9F);
    public static readonly Font PageTitle = new("Segoe UI Semibold", 18F);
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
