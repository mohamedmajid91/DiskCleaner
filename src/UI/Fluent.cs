using System.ComponentModel;
using System.Drawing.Drawing2D;
using DiskCleaner.Services;

namespace DiskCleaner.UI;

/// <summary>رسم مشترك لعناصر نمط ويندوز 11 (زوايا مدوّرة ناعمة، أيقونات ويندوز).</summary>
internal static class Fluent
{
    public static GraphicsPath Round(RectangleF r, float radius)
    {
        float d = radius * 2;
        var p = new GraphicsPath();
        if (r.Width <= d || r.Height <= d) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static TextFormatFlags Dir(TextFormatFlags f) => Loc.IsRtl ? f | TextFormatFlags.RightToLeft : f;

    /// <summary>محاذاة بداية السطر: يمين بالعربي، يسار بالإنجليزي.</summary>
    public static TextFormatFlags Start(TextFormatFlags f) => Dir(f | (Loc.IsRtl ? TextFormatFlags.Right : TextFormatFlags.Left));
    public static TextFormatFlags End(TextFormatFlags f) => Dir(f | (Loc.IsRtl ? TextFormatFlags.Left : TextFormatFlags.Right));

    // خط أيقونات ويندوز 11، وعلى ويندوز 10 نفس الرموز بخط MDL2
    private static readonly string IconFamily = PickIconFamily();
    private static readonly Dictionary<float, Font> IconFonts = new();

    private static string PickIconFamily()
    {
        try
        {
            using var fonts = new System.Drawing.Text.InstalledFontCollection();
            if (fonts.Families.Any(f => f.Name == "Segoe Fluent Icons")) return "Segoe Fluent Icons";
        }
        catch { }
        return "Segoe MDL2 Assets";
    }

    public static Font Icons(float size)
    {
        if (!IconFonts.TryGetValue(size, out var f)) IconFonts[size] = f = new Font(IconFamily, size);
        return f;
    }

    /// <summary>يرسم رمز أيقونة بوسط المستطيل.</summary>
    public static void Glyph(Graphics g, string glyph, float size, Rectangle r, Color c) =>
        TextRenderer.DrawText(g, glyph, Icons(size), r, c,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

    // رموز الأيقونات المستخدمة (Segoe Fluent Icons)
    public const string IcHome = "\uE80F", IcBroom = "\uEA99", IcBigFile = "\uE9F9", IcCopy = "\uE8C8", IcTrash = "\uE74D",
        IcApps = "\uE74C", IcGauge = "\uEC4A", IcPulse = "\uE9D9", IcGears = "\uE9F5", IcCalendar = "\uEC92",
        IcPeople = "\uE716", IcClock = "\uE823", IcHistory = "\uE81C", IcChevronR = "\uE76C", IcChevronL = "\uE76B",
        IcMin = "\uE921", IcMax = "\uE922", IcRestore = "\uE923", IcClose = "\uE8BB", IcBolt = "\uE945",
        IcDrive = "\uEDA2", IcChip = "\uE950", IcRam = "\uE964", IcRefresh = "\uE72C", IcEnd = "\uE711",
        IcPause = "\uE769", IcPlay = "\uE768", IcSearch = "\uE721", IcFolder = "\uE838",
        IcStop = "\uE71A", IcRestart = "\uE895";
    public const string IcClear = IcEnd;   // X: مسح البحث
}

/// <summary>
/// زر بنمط ويندوز 11: زوايا 4px، حد خفيف للأزرار الثانوية، ونص أسود على لون التمييز.
/// لون الخلفية = BackColor (يتغيّر عند المرور مثل الأزرار القديمة)، فما يحتاج تغيير بباقي الكود.
/// </summary>
internal class FluentButton : Button
{
    private bool _down;

    public FluentButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = Theme.Main;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e)   { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnBackColorChanged(EventArgs e) { Invalidate(); base.OnBackColorChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Dark);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        bool accent = Theme.IsAccentFill(BackColor);
        Color fill = !Enabled ? Theme.Disabled : _down ? Theme.Blend(BackColor, Theme.Dark, accent ? 0.8 : 0.7) : BackColor;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Fluent.Round(r, 4))
        {
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            if (!accent || !Enabled)
                using (var pen = new Pen(Theme.Stroke)) g.DrawPath(pen, path);
        }

        Color text = !Enabled ? Theme.DisabledText : accent ? Theme.OnAccent(BackColor) : ForeColor;
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, text,
            Fluent.Dir(TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
                     | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine));
        if (Focused && ShowFocusCues)
            using (var pen = new Pen(Theme.TextCol, 1.5f)) using (var fp = Fluent.Round(new RectangleF(1.5f, 1.5f, Width - 3.5f, Height - 3.5f), 3)) g.DrawPath(pen, fp);
    }
}

/// <summary>
/// عنصر القائمة الجانبية بنمط إعدادات ويندوز 11: أيقونة + نص، خلفية خفيفة مدوّرة للمحدد وللمرور،
/// وشريط صغير بلون التمييز على جهة بداية النص.
/// </summary>
internal sealed class NavButton : Button
{
    private bool _selected, _hover;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Glyph { get; set; } = "";

    public NavButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = Theme.Main;
        Cursor = Cursors.Hand;
        UseMnemonic = false;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Sidebar);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var item = new RectangleF(6, 2, Width - 12, Height - 4);
        if (_selected || _hover)
            using (var b = new SolidBrush(_selected ? Theme.NavSelected : Theme.NavHover))
            using (var p = Fluent.Round(item, 4)) g.FillPath(b, p);

        bool rtl = Loc.IsRtl;
        if (_selected)
        {
            float ph = Math.Min(16, item.Height - 8), px = rtl ? item.Right - 3 : item.X;
            using var b = new SolidBrush(Theme.Accent);
            using var p = Fluent.Round(new RectangleF(px, item.Y + (item.Height - ph) / 2, 3, ph), 1.5f);
            g.FillPath(b, p);
        }

        int iconW = 20, pad = 14;
        int iconX = rtl ? (int)item.Right - pad - iconW : (int)item.X + pad;
        if (Glyph.Length > 0)
            Fluent.Glyph(g, Glyph, 11f, new Rectangle(iconX, (int)item.Y, iconW, (int)item.Height), _selected ? Theme.Accent : Theme.TextCol);

        int textStart = pad + iconW + 12;
        var textRect = Rectangle.Round(new RectangleF(rtl ? item.X + 8 : item.X + textStart, item.Y, item.Width - textStart - 8, item.Height));
        TextRenderer.DrawText(g, Text.Trim(), Font, textRect, Theme.TextCol,
            Fluent.Start(TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine));
    }
}

/// <summary>
/// زر شريط العنوان (تصغير/تكبير/إغلاق) بأيقونات ويندوز 11. ما ياخذ التركيز،
/// فما يطلع عليه إطار أبيض مثل الزر العادي.
/// </summary>
internal sealed class CaptionButton : Control
{
    private bool _hover, _down;
    private string _glyph;
    private readonly bool _isClose;

    public CaptionButton(string glyph, bool isClose)
    {
        _glyph = glyph; _isClose = isClose;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Glyph { get => _glyph; set { _glyph = value; Invalidate(); } }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Color bg = Parent?.BackColor ?? Theme.TitleBar;
        if (_hover) bg = _isClose ? (_down ? Theme.DangerH : Theme.Danger) : (_down ? Theme.NavHover : Theme.NavSelected);
        g.Clear(bg);
        Fluent.Glyph(g, _glyph, 7.5f, ClientRectangle, Theme.TextCol);
    }
}

/// <summary>
/// لوحة/نص شريط العنوان: يمرّرون فحص موقع الماوس (WM_NCHITTEST) للنافذة، حتى ويندوز يعامل المنطقة
/// كشريط عنوان حقيقي: سحب، نقرتين للتكبير، سحب للأعلى للتكبير، وتثبيت على جانب الشاشة.
/// </summary>
internal sealed class CaptionPanel : Panel
{
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84) { m.Result = (IntPtr)(-1); return; }   // HTTRANSPARENT
        base.WndProc(ref m);
    }
}

internal sealed class CaptionLabel : Label
{
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84) { m.Result = (IntPtr)(-1); return; }
        base.WndProc(ref m);
    }
}

/// <summary>بطاقة بنمط ويندوز 11: زوايا 8px وحد خفيف. العناصر داخلها تاخذ لون البطاقة.</summary>
internal sealed class Card : Panel
{
    public Card()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Panel;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Dark);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Fluent.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 8);
        using (var b = new SolidBrush(BackColor)) g.FillPath(b, path);
        using (var pen = new Pen(Theme.CardStroke)) g.DrawPath(pen, path);
        g.SmoothingMode = SmoothingMode.None;
    }
}

/// <summary>حلقة نسبة (مثل عدّاد الذاكرة): القيمة بالوسط، ولونها يتغيّر إذا الاستخدام عالي.</summary>
internal sealed class RingGauge : Control
{
    private int _value;

    public RingGauge()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value { get => _value; set { value = Math.Clamp(value, 0, 100); if (value != _value) { _value = value; Invalidate(); } } }

    public static Color LevelColor(int pct) => pct >= 90 ? Theme.Danger : pct >= 75 ? Theme.Caution : Theme.Accent;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float t = Math.Max(6, Width / 11f);
        var r = new RectangleF(t / 2 + 1, t / 2 + 1, Width - t - 2, Height - t - 2);
        using (var track = new Pen(Theme.Track, t)) g.DrawEllipse(track, r);
        if (_value > 0)
        {
            using var pen = new Pen(LevelColor(_value), t) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float sweep = 360f * _value / 100f;
            g.DrawArc(pen, r, -90, Loc.IsRtl ? -sweep : sweep);
        }
        using var f = new Font("Segoe UI Semibold", Width / 6.2f, GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, $"{_value}%", f, ClientRectangle, Theme.TextCol,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

/// <summary>دائرة صغيرة بلون التمييز الخافت وبيها أيقونة (مثل أيقونات بطاقات ويندوز).</summary>
internal sealed class IconBadge : Control
{
    public IconBadge(string glyph)
    {
        Glyph = glyph;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Glyph { get; set; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var b = new SolidBrush(Theme.Blend(Theme.Accent, Theme.Panel, 0.18))) g.FillEllipse(b, 0, 0, Width - 1, Height - 1);
        Fluent.Glyph(g, Glyph, Width / 3.4f, ClientRectangle, Theme.Accent);
    }
}

/// <summary>
/// بطاقة أداة قابلة للضغط (أيقونة + اسم + وصف قصير + سهم)، مثل قائمة الأدوات بالصفحة الرئيسية.
/// مشتقة من Button حتى تشتغل من لوحة المفاتيح وقارئ الشاشة.
/// </summary>
internal sealed class ToolTile : Button
{
    private bool _hover, _down;

    public ToolTile(string glyph)
    {
        Glyph = glyph;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        UseMnemonic = false;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Glyph { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Description { get; set; } = "";

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Dark);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color fill = _down ? Theme.NavHover : _hover ? Theme.CardHover : Theme.Panel;
        using (var path = Fluent.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 6))
        {
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            using (var pen = new Pen(Theme.CardStroke)) g.DrawPath(pen, path);
        }

        bool rtl = Loc.IsRtl;
        int h = Height, w = Width, icon = 22, pad = 14, chev = 12, gap = 12;
        Fluent.Glyph(g, Glyph, 14f, new Rectangle(rtl ? w - pad - icon : pad, 0, icon, h), Theme.Accent);
        Fluent.Glyph(g, rtl ? Fluent.IcChevronL : Fluent.IcChevronR, 8f, new Rectangle(rtl ? 10 : w - 10 - chev, 0, chev, h), Theme.Muted);

        int startW = pad + icon + gap, endW = 10 + chev + 6;
        int textX = rtl ? endW : startW;
        int textW = w - startW - endW;
        var flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(g, Text, Theme.Semi, new Rectangle(textX, h / 2 - 20, textW, 20), Theme.TextCol, Fluent.Start(flags | TextFormatFlags.Bottom));
        TextRenderer.DrawText(g, Description, Theme.Small, new Rectangle(textX, h / 2 + 1, textW, 18), Theme.Muted, Fluent.Start(flags | TextFormatFlags.Top));

        if (Focused && ShowFocusCues)
            using (var pen = new Pen(Theme.TextCol, 1.5f)) using (var fp = Fluent.Round(new RectangleF(1.5f, 1.5f, w - 3.5f, h - 3.5f), 5)) g.DrawPath(pen, fp);
    }
}

/// <summary>
/// زر شريط الأوامر (مثل مدير المهام بويندوز 11): أيقونة + نص بدون إطار، وخلفية خفيفة عند المرور.
/// عرضه ينحسب من النص (PreferredWidth) حتى الشريط يرتّب نفسه بأي لغة.
/// </summary>
internal sealed class CommandButton : Button
{
    private bool _hover, _down;

    public CommandButton(string glyph = "")
    {
        Glyph = glyph;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = Theme.Main;
        Cursor = Cursors.Hand;
        UseMnemonic = false;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Glyph { get; set; }

    /// <summary>أيقونة بس (بدون نص) إذا الشريط ما يكفي. الاسم يبقى بتلميح الماوس وقارئ الشاشة.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IconOnly { get; set; }

    public int FullWidth =>
        10 + (Glyph.Length > 0 ? 16 + 6 : 0) + TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + 12;

    public int PreferredWidth => IconOnly && Glyph.Length > 0 ? 40 : FullWidth;

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); (Parent as CommandBar)?.Arrange(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (Enabled && (_hover || _down))
            using (var b = new SolidBrush(_down ? Theme.NavHover : Theme.CardHover))
            using (var p = Fluent.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 4)) g.FillPath(b, p);

        bool rtl = Loc.IsRtl;
        Color fg = Enabled ? Theme.TextCol : Theme.DisabledText;
        if (IconOnly && Glyph.Length > 0) { Fluent.Glyph(g, Glyph, 10f, ClientRectangle, fg); return; }
        int x = 10;
        if (Glyph.Length > 0)
        {
            Fluent.Glyph(g, Glyph, 10f, new Rectangle(rtl ? Width - x - 16 : x, 0, 16, Height), fg);
            x += 16 + 6;
        }
        var tr = new Rectangle(rtl ? 4 : x, 0, Width - x - 4, Height);
        TextRenderer.DrawText(g, Text, Font, tr, fg,
            Fluent.Start(TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis));
        if (Focused && ShowFocusCues)
            using (var pen = new Pen(Theme.TextCol, 1.5f)) using (var fp = Fluent.Round(new RectangleF(1.5f, 1.5f, Width - 3.5f, Height - 3.5f), 3)) g.DrawPath(pen, fp);
    }
}

/// <summary>
/// شريط أوامر بنمط ويندوز 11: بطاقة بيها أزرار متتالية من جهة البداية، فواصل رفيعة بين المجموعات،
/// وأزرار تلتصق بجهة النهاية. يرتّب نفسه عند تغيير الحجم أو اللغة.
/// </summary>
internal sealed class CommandBar : Panel
{
    private readonly List<Control?> _start = new();   // null = فاصل
    private readonly List<Control> _end = new();
    private readonly List<int> _seps = new();
    private readonly ToolTip _tips = new();

    public CommandBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Panel;
        Height = 44;
    }

    public void AddStart(Control c) { _start.Add(c); Controls.Add(c); }
    public void AddSeparator() => _start.Add(null);
    public void AddEnd(Control c) { _end.Add(c); Controls.Add(c); }

    private static int WidthOf(Control c) => c switch
    {
        CommandButton b => b.PreferredWidth,
        _ => TextRenderer.MeasureText(c.Text, c.Font, Size.Empty, TextFormatFlags.NoPadding).Width + 10,
    };

    public void Arrange()
    {
        bool rtl = Loc.IsRtl;
        int w = ClientSize.Width, h = 32, y = (ClientSize.Height - h) / 2;
        Compact(w);
        Rectangle M(int x, int cw) => new(rtl ? w - x - cw : x, y, cw, h);
        _seps.Clear();
        int x = 6;
        foreach (var c in _start)
        {
            if (c == null) { _seps.Add(rtl ? w - x - 4 : x + 4); x += 9; continue; }
            int cw = WidthOf(c); c.Bounds = M(x, cw); x += cw + 2;
        }
        int ex = w - 6;
        foreach (var c in _end)
        {
            int cw = WidthOf(c); ex -= cw; c.Bounds = M(ex, cw); ex -= 2;
        }
        Invalidate();
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }

    /// <summary>
    /// إذا الأزرار ما تكفي بالعرض: أول شي أزرار النهاية تصير أيقونة بس، وإذا بعد ما تكفي كل أزرار الأيقونات.
    /// </summary>
    private void Compact(int w)
    {
        var buttons = Controls.OfType<CommandButton>().ToList();
        foreach (var b in buttons) b.IconOnly = false;
        int Need() => 12 + _start.Sum(c => c == null ? 9 : WidthOf(c) + 2) + _end.Sum(c => WidthOf(c) + 2) + 12;
        if (Need() > w) foreach (var b in _end.OfType<CommandButton>()) b.IconOnly = true;
        if (Need() > w) foreach (var b in _start.OfType<CommandButton>()) b.IconOnly = true;
        foreach (var b in buttons)
        {
            _tips.SetToolTip(b, b.IconOnly ? b.Text : null);
            b.AccessibleName = b.Text;
            b.Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Dark);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Fluent.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 8))
        {
            using (var b = new SolidBrush(BackColor)) g.FillPath(b, path);
            using (var pen = new Pen(Theme.CardStroke)) g.DrawPath(pen, path);
        }
        g.SmoothingMode = SmoothingMode.None;
        using var sep = new Pen(Theme.Stroke);
        foreach (int sx in _seps) g.DrawLine(sep, sx, 12, sx, Height - 13);
    }
}

/// <summary>
/// مربع بحث بنمط ويندوز 11: حواف مدوّرة، أيقونة بحث، خط بلون التمييز بالأسفل عند الكتابة،
/// وزر X يمسح البحث (يبين بس إذا بيه نص). Esc يمسح أيضاً.
/// </summary>
internal sealed class SearchBox : Panel
{
    public TextBox Box { get; }
    private readonly SearchClearButton _clear = new() { Visible = false };
    private readonly ToolTip _tips = new();
    private const int ClearW = 30;

    public SearchBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw, true);
        Box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Gray, ForeColor = Theme.TextCol, Font = Theme.Main };
        BackColor = Theme.Gray;
        Height = 32;
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => Invalidate();
        Box.TextChanged += (_, _) =>
        {
            bool has = Box.TextLength > 0;
            if (has && !_clear.Visible) { _clear.AccessibleName = Loc.T("clearSearch"); _tips.SetToolTip(_clear, Loc.T("clearSearch")); }
            _clear.Visible = has;
        };
        Box.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Escape || Box.TextLength == 0) return;
            Box.Clear();
            e.Handled = e.SuppressKeyPress = true;
        };
        _clear.Click += (_, _) => { Box.Clear(); Box.Focus(); };
        Controls.Add(Box);
        Controls.Add(_clear);
        Cursor = Cursors.IBeam;
        Click += (_, _) => Box.Focus();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (Box is null) return;   // تغيير الحجم داخل المنشئ يجي قبل إنشاء الحقل
        bool rtl = Loc.IsRtl;
        int bh = Box.PreferredHeight, iconW = 34;
        // البحث بالبداية، وزر المسح بالنهاية (المساحة محجوزة دائماً حتى النص ما يتحرك لما يبين الزر)
        _clear.Bounds = new Rectangle(rtl ? 3 : Width - ClearW - 3, 3, ClearW, Height - 6);
        Box.Bounds = new Rectangle(rtl ? ClearW + 6 : iconW, (Height - bh) / 2, Width - iconW - ClearW - 6, bh);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Dark);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Fluent.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 4))
        {
            using (var b = new SolidBrush(BackColor)) g.FillPath(b, path);
            using (var pen = new Pen(Theme.Stroke)) g.DrawPath(pen, path);
        }
        // خط سفلي بلون التمييز وقت الكتابة (مثل حقول ويندوز 11)
        if (Box.Focused)
            using (var a = new SolidBrush(Theme.Accent)) g.FillRectangle(a, 3, Height - 3, Width - 6, 2);
        Fluent.Glyph(g, Fluent.IcSearch, 10f, new Rectangle(Loc.IsRtl ? Width - 30 : 8, 0, 20, Height), Theme.Muted);
    }
}

/// <summary>زر X صغير داخل مربع البحث: رمادي، ويتلوّن لما يمر عليه الماوس.</summary>
internal sealed class SearchClearButton : Control
{
    private bool _hover;

    public SearchClearButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.PushButton;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Gray);
        if (_hover)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var b = new SolidBrush(Theme.GrayH);
            using var p = Fluent.Round(new RectangleF(1, 1, Width - 2, Height - 2), 4);
            g.FillPath(b, p);
        }
        Fluent.Glyph(g, Fluent.IcClear, 8f, ClientRectangle, _hover ? Theme.TextCol : Theme.Muted);
    }
}
