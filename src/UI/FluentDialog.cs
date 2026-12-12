using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using DiskCleaner.Services;

namespace DiskCleaner.UI;

/// <summary>
/// نافذة رسائل غامقة بنمط ويندوز 11 بدل MessageBox الأبيض: أيقونة، عنوان، نص، قائمة عناصر اختيارية،
/// وأزرار مترجمة بأسفل النافذة. نفس طريقة الاستدعاء: FluentDialog.Show(text, caption, buttons, icon).
/// </summary>
internal sealed partial class FluentDialog : Form
{
    public sealed record Item(string Name, string? Detail);

    private const int DialogW = 480, Pad = 24, FooterH = 76;
    private Panel? _scroller;

    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(IntPtr hWnd, int attr, ref int value, int size);

    public static DialogResult Show(string text, string caption, MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None,
                                    MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
    {
        using var d = new FluentDialog(caption, text, null, null, null, buttons, icon, null, defaultButton == MessageBoxDefaultButton.Button2 ? 1 : 0);
        return d.ShowDialog(OwnerWindow());
    }

    /// <summary>تأكيد بقائمة عناصر (مثل فئات التنظيف وأحجامها). يرجّع true إذا ضغط الزر الأساسي.</summary>
    public static bool Confirm(string title, string text, IReadOnlyList<Item> items, string? summary, string? warning, string okText)
    {
        using var d = new FluentDialog(title, text, items, summary, warning, MessageBoxButtons.YesNo, MessageBoxIcon.Question, okText);
        return d.ShowDialog(OwnerWindow()) == DialogResult.Yes;
    }

    /// <summary>نتيجة بقائمة عناصر وزر موافق واحد (مثل ما انحذف من كل فئة، والمجموع، وملاحظة إذا بقى شي).</summary>
    public static void Report(string title, string text, IReadOnlyList<Item> items, string? summary, string? note)
    {
        using var d = new FluentDialog(title, text, items, summary, note, MessageBoxButtons.OK, MessageBoxIcon.Information, null);
        d.ShowDialog(OwnerWindow());
    }

    private static IWin32Window? OwnerWindow() =>
        Form.ActiveForm ?? Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Visible && f is not FluentDialog);

    private FluentDialog(string title, string text, IReadOnlyList<Item>? items, string? summary, string? warning,
                         MessageBoxButtons buttons, MessageBoxIcon icon, string? okText, int defaultIndex = 0)
    {
        bool rtl = Loc.IsRtl;
        Text = "Disk & RAM Cleaner";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        bool hasOwner = OwnerWindow() != null;
        ShowInTaskbar = !hasOwner;
        StartPosition = hasOwner ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
        BackColor = Theme.Panel; ForeColor = Theme.TextCol; Font = Theme.Main;
        RightToLeft = rtl ? RightToLeft.Yes : RightToLeft.No;
        try { Icon = Icon.ExtractAssociatedIcon(App.ExePath); } catch { }

        int contentW = DialogW - 2 * Pad;
        Rectangle M(int x, int y, int w, int h) => new(rtl ? DialogW - x - w : x, y, w, h);

        // العنوان مع الأيقونة
        int y = Pad, titleX = Pad;
        if (icon != MessageBoxIcon.None)
        {
            Controls.Add(new StatusIcon(icon) { Bounds = M(Pad, y, 32, 32) });
            titleX = Pad + 32 + 12;
        }
        var lblTitle = new Label { Text = title, Font = new Font("Segoe UI Semibold", 13F), UseMnemonic = false, AutoEllipsis = true,
            Bounds = M(titleX, y, DialogW - titleX - Pad, 32), TextAlign = ContentAlignment.MiddleLeft };
        Controls.Add(lblTitle);
        y += 32 + 14;

        // النص
        if (!string.IsNullOrWhiteSpace(text))
        {
            var flags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix;
            int h = TextRenderer.MeasureText(text, Font, new Size(contentW, 0), flags).Height + 4;
            Controls.Add(new Label { Text = text, UseMnemonic = false, Bounds = M(Pad, y, contentW, h) });
            y += h + 8;
        }

        // قائمة العناصر (تتمرّر إذا طويلة)
        if (items is { Count: > 0 })
        {
            const int rowH = 28;
            int listH = Math.Min(items.Count * rowH + 12, 7 * rowH + 12);
            var card = new Card { Bounds = M(Pad, y, contentW, listH) };
            var scroller = new Panel { Location = new(1, 6), Size = new(contentW - 2, listH - 12), AutoScroll = true, BackColor = Theme.Panel };
            Theme.DarkControl(scroller);
            int innerW = contentW - 2 - (items.Count * rowH + 12 > listH ? SystemInformation.VerticalScrollBarWidth : 0);
            scroller.Controls.Add(new ItemRows(items, rowH) { Location = new(0, 0), Size = new(innerW, items.Count * rowH) });
            card.Controls.Add(scroller);
            _scroller = scroller;
            Controls.Add(card);
            y += listH + 12;
        }

        if (!string.IsNullOrEmpty(summary))
        {
            Controls.Add(new Label { Text = summary, Font = Theme.Semi, ForeColor = Theme.Accent, UseMnemonic = false, Bounds = M(Pad, y, contentW, 22) });
            y += 22 + 6;
        }

        if (!string.IsNullOrEmpty(warning))
        {
            var flags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix;
            int h = Math.Max(20, TextRenderer.MeasureText(warning, Theme.Small, new Size(contentW - 26, 0), flags).Height + 2);
            Controls.Add(new GlyphLabel("\uE7BA", Theme.Caution) { Bounds = M(Pad, y + 1, 18, 18) });
            Controls.Add(new Label { Text = warning, Font = Theme.Small, ForeColor = Theme.Caution, UseMnemonic = false, Bounds = M(Pad + 26, y + 1, contentW - 26, h) });
            y += h + 6;
        }

        y += Pad - 8;

        // الأزرار بشريط سفلي أغمق (مثل نوافذ ويندوز 11)
        var footer = new Panel { Dock = DockStyle.Bottom, Height = FooterH, BackColor = Theme.Dark };
        footer.Paint += (_, e) => { using var pen = new Pen(Theme.CardStroke); e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0); };
        Controls.Add(footer);

        var specs = buttons switch
        {
            // زر أساسي باسم الإجراء (مثل "تنظيف") يقابله "إلغاء" بدل "لا"
            MessageBoxButtons.YesNo => new[] { (okText ?? Loc.T("btnYes"), DialogResult.Yes), (okText != null ? Loc.T("btnCancel") : Loc.T("btnNo"), DialogResult.No) },
            MessageBoxButtons.OKCancel => new[] { (okText ?? Loc.T("btnOk"), DialogResult.OK), (Loc.T("btnCancel"), DialogResult.Cancel) },
            MessageBoxButtons.YesNoCancel => new[] { (Loc.T("btnYes"), DialogResult.Yes), (Loc.T("btnNo"), DialogResult.No), (Loc.T("btnCancel"), DialogResult.Cancel) },
            _ => new[] { (okText ?? Loc.T("btnOk"), DialogResult.OK) },
        };
        int gap = 8, n = specs.Length;
        int bw = n == 1 ? (contentW - gap) / 2 : (contentW - gap * (n - 1)) / n;
        for (int i = 0; i < n; i++)
        {
            var (label, result) = specs[i];
            // الزر الافتراضي (Enter) ياخذ لون التمييز. بالحذف الخطر الافتراضي "لا" حتى ما ينحذف شي بالغلط
            bool primary = i == Math.Min(defaultIndex, n - 1);
            Color baseCol = primary ? Theme.Accent : Theme.Gray, hover = primary ? Theme.AccentH : Theme.GrayH;
            var b = new FluentButton { Text = label, DialogResult = result, BackColor = baseCol, ForeColor = Theme.TextCol, Font = Theme.Main };
            b.MouseEnter += (_, _) => b.BackColor = hover;
            b.MouseLeave += (_, _) => b.BackColor = baseCol;
            // زر واحد: بالنهاية مثل ويندوز. أكثر من زر: يتقاسمون العرض، والأساسي أول واحد من جهة البداية
            int x = n == 1 ? Pad + contentW - bw : Pad + i * (bw + gap);
            b.Bounds = new Rectangle(rtl ? DialogW - x - bw : x, (FooterH - 34) / 2, bw, 34);
            footer.Controls.Add(b);
            if (primary) AcceptButton = b;
            if (i == n - 1) CancelButton = b;
        }

        ClientSize = new Size(DialogW, y + FooterH);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try { int on = 1; DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int)); } catch { }   // شريط عنوان غامق
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_scroller != null) _scroller.AutoScrollPosition = Point.Empty;   // بالعربي القائمة كانت تفتح من آخرها
        (AcceptButton as Control)?.Focus();
    }

    /// <summary>دائرة ملوّنة بيها رمز الحالة (سؤال/معلومة/تحذير/خطأ) مثل رسائل ويندوز 11.</summary>
    private sealed class StatusIcon : Control
    {
        private readonly MessageBoxIcon _icon;
        public StatusIcon(MessageBoxIcon icon)
        {
            _icon = icon;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            SetStyle(ControlStyles.Selectable, false);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Panel);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            (Color col, string sym) = _icon switch
            {
                MessageBoxIcon.Warning => (Theme.Caution, "!"),
                MessageBoxIcon.Error => (Theme.Danger, "\u2715"),
                MessageBoxIcon.Question => (Theme.Accent, "?"),
                _ => (Theme.Accent, "i"),
            };
            using (var b = new SolidBrush(col)) g.FillEllipse(b, 1, 1, Width - 3, Height - 3);
            using var f = new Font("Segoe UI", Height * 0.42f, FontStyle.Bold, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, sym, f, new Rectangle(0, 0, Width - 1, Height - 1), Theme.OnAccent(col),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    /// <summary>أيقونة صغيرة من خط أيقونات ويندوز.</summary>
    private sealed class GlyphLabel : Control
    {
        private readonly string _glyph; private readonly Color _col;
        public GlyphLabel(string glyph, Color col)
        {
            _glyph = glyph; _col = col;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            SetStyle(ControlStyles.Selectable, false);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent?.BackColor ?? Theme.Panel);
            Fluent.Glyph(e.Graphics, _glyph, 10f, ClientRectangle, _col);
        }
    }

    /// <summary>صفوف القائمة: علامة صح + الاسم، والتفاصيل (مثل الحجم) بنهاية السطر.</summary>
    private sealed class ItemRows : Control
    {
        private readonly IReadOnlyList<Item> _items; private readonly int _rowH;
        public ItemRows(IReadOnlyList<Item> items, int rowH)
        {
            _items = items; _rowH = rowH;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            BackColor = Theme.Panel;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; int w = Width;
            g.Clear(BackColor);
            bool rtl = Loc.IsRtl;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            for (int i = 0; i < _items.Count; i++)
            {
                int y = i * _rowH;
                if (y > e.ClipRectangle.Bottom || y + _rowH < e.ClipRectangle.Top) continue;
                var it = _items[i];
                const int pad = 14, check = 16, detailW = 110;
                Fluent.Glyph(g, "\uE73E", 9f, new Rectangle(rtl ? w - pad - check : pad, y, check, _rowH), Theme.Accent);
                int nameX = pad + check + 10, nameW = w - nameX - pad - (it.Detail != null ? detailW + 8 : 0);
                // المسارات الطويلة تنقص من النص حتى يبقى اسم المجلد الأخير ظاهر
                var nameFlags = it.Name.Contains('\\') ? (flags & ~TextFormatFlags.EndEllipsis) | TextFormatFlags.PathEllipsis : flags;
                TextRenderer.DrawText(g, it.Name, Theme.Main, new Rectangle(rtl ? w - nameX - nameW : nameX, y, nameW, _rowH), Theme.TextCol, Fluent.Start(nameFlags));
                if (it.Detail != null)
                    TextRenderer.DrawText(g, it.Detail, Theme.Small, new Rectangle(rtl ? pad : w - pad - detailW, y, detailW, _rowH), Theme.Muted, Fluent.End(flags));
            }
        }
    }
}
