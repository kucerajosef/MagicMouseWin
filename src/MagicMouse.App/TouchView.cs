using System.Drawing.Drawing2D;
using MagicMouse.Core;

namespace MagicMouse.App;

/// <summary>Draws the mouse surface and the fingers on it, live.</summary>
public sealed class TouchView : Control
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };
    public Func<Touch[]>? Source { get; set; }
    public bool ShowMiddleZone { get; set; }
    public double MiddleZoneWidth { get; set; } = 0.3;

    public TouchView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        _timer.Tick += (_, _) => Invalidate();
    }

    public bool Live
    {
        get => _timer.Enabled;
        set { _timer.Enabled = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        // Mouse body, keeping the sensor's aspect ratio (≈ 2358 x 3636).
        float aspect = (ReportParser.MaxX - ReportParser.MinX) / (float)(ReportParser.MaxY - ReportParser.MinY);
        float h = Height - 12, w = h * aspect;
        if (w > Width - 12) { w = Width - 12; h = w / aspect; }
        var body = new RectangleF((Width - w) / 2, (Height - h) / 2, w, h);

        using (var path = RoundedRect(body, w * 0.45f))
        {
            using var fill = new LinearGradientBrush(body, Color.White, Color.Gainsboro, 90f);
            g.FillPath(fill, path);
            using var pen = new Pen(Color.Silver, 1.5f);
            g.DrawPath(pen, path);

            if (ShowMiddleZone)
            {
                float zw = (float)(w * Math.Clamp(MiddleZoneWidth, 0.05, 1));
                var zone = new RectangleF(body.X + (w - zw) / 2, body.Y, zw, h * 0.6f);
                var state = g.Save();
                g.SetClip(path);
                using var zb = new SolidBrush(Color.FromArgb(40, Color.DodgerBlue));
                g.FillRectangle(zb, zone);
                g.Restore(state);
            }
        }

        if (!Live) return;
        var touches = Source?.Invoke() ?? Array.Empty<Touch>();
        foreach (var t in touches)
        {
            float px = body.X + (t.X - ReportParser.MinX) / (float)(ReportParser.MaxX - ReportParser.MinX) * w;
            float py = body.Y + (t.Y - ReportParser.MinY) / (float)(ReportParser.MaxY - ReportParser.MinY) * h;
            // Major/minor axes are in units of 4 sensor units (hid-magicmouse.c reports them << 2).
            float unit = 4f * w / (ReportParser.MaxX - ReportParser.MinX);
            float major = Math.Max(6, t.Major * unit), minor = Math.Max(6, t.Minor * unit);

            var state = g.Save();
            g.TranslateTransform(px, py);
            g.RotateTransform(t.Orientation * 90f / 32f);
            var color = t.IsActive ? Color.FromArgb(170, Color.DodgerBlue) : Color.FromArgb(80, Color.Gray);
            using var b = new SolidBrush(color);
            g.FillEllipse(b, -minor / 2, -major / 2, minor, major);
            g.Restore(state);

            using var font = new Font(Font.FontFamily, 7f);
            g.DrawString(t.Id.ToString(), font, Brushes.Black, px + minor / 2, py - 6);
        }
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        radius = Math.Min(radius, Math.Min(r.Width, r.Height) / 2);
        float d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}
