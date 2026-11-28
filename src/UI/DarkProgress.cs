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
        using (var bg = new SolidBrush(Theme.Gray)) g.FillRectangle(bg, ClientRectangle);
        int w = (int)((long)ClientSize.Width * _value / _max);
        if (w <= 0) return;
        // بالعربي يتعبى من اليمين
        int x = RightToLeft == RightToLeft.Yes ? ClientSize.Width - w : 0;
        using var fill = new SolidBrush(Theme.Accent);
        g.FillRectangle(fill, x, 0, w, ClientSize.Height);
    }
}
