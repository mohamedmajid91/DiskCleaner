using System.ComponentModel;

namespace DiskCleaner.UI;

/// <summary>شريط تقدم مرسوم بالألوان الداكنة. ProgressBar مال ويندوز يطلع فاتح وما يتلون.</summary>
public sealed class DarkProgress : Control
{
    private int _max = 100, _value;

    public DarkProgress()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Maximum { get => _max; set { _max = Math.Max(1, value); _value = Math.Min(_value, _max); Invalidate(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value   { get => _value; set { _value = Math.Clamp(value, 0, _max); Invalidate(); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Dark);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float rad = Math.Min(4, ClientSize.Height / 2f);
        var r = new RectangleF(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        using (var bg = new SolidBrush(Theme.Track)) using (var p = Fluent.Round(r, rad)) g.FillPath(bg, p);
        float w = r.Width * _value / _max;
        if (w < rad * 2) return;
        // بالعربي يتعبى من اليمين
        float x = RightToLeft == RightToLeft.Yes ? r.Right - w : 0;
        using var fill = new SolidBrush(Theme.Accent);
        using var fp = Fluent.Round(new RectangleF(x, 0, w, r.Height), rad);
        g.FillPath(fill, fp);
    }
}
