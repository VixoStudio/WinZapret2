using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WinZapret2;

public static class Ui
{
    public static readonly Color Bg = Color.FromArgb(11, 13, 17);
    public static readonly Color Side = Color.FromArgb(15, 18, 23);
    public static readonly Color Surface = Color.FromArgb(20, 25, 32);
    public static readonly Color Surface2 = Color.FromArgb(26, 32, 42);
    public static readonly Color Surface3 = Color.FromArgb(35, 43, 56);
    public static readonly Color Line = Color.FromArgb(18, 255, 255, 255);
    public static readonly Color Line2 = Color.FromArgb(34, 255, 255, 255);
    public static readonly Color Text = Color.FromArgb(238, 241, 246);
    public static readonly Color Text2 = Color.FromArgb(166, 176, 192);
    public static readonly Color Text3 = Color.FromArgb(106, 117, 134);
    public static readonly Color Accent = Color.FromArgb(76, 141, 255);
    public static readonly Color Accent2 = Color.FromArgb(61, 120, 232);
    public static readonly Color AccentSoft = Color.FromArgb(27, 47, 92);
    public static readonly Color Good = Color.FromArgb(53, 201, 138);
    public static readonly Color Bad = Color.FromArgb(240, 104, 104);
    public static readonly Color Warn = Color.FromArgb(226, 169, 75);

    public static readonly Font Base = new("Segoe UI", 9.75f);
    public static readonly Font Small = new("Segoe UI", 8.25f);
    public static readonly Font Title = new("Segoe UI Semibold", 20f);
    public static readonly Font H1 = new("Segoe UI Semibold", 14f);
    public static readonly Font Brand = new("Segoe UI Semibold", 11.25f);
    public static readonly Font Mono = new("Consolas", 8.25f);

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static Button Btn(string text, bool primary = false, int width = 140)
    {
        var b = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            Height = 36,
            Width = width,
            BackColor = primary ? Accent : Surface2,
            ForeColor = primary ? Color.White : Text,
            Font = Base,
            Cursor = Cursors.Hand,
            TabStop = false,
        };
        b.FlatAppearance.BorderSize = 1;
        b.FlatAppearance.BorderColor = primary ? Accent : Line2;
        b.FlatAppearance.MouseOverBackColor = primary ? Accent2 : Surface3;
        b.FlatAppearance.MouseDownBackColor = primary ? Accent2 : Surface3;
        return b;
    }
}

public class PowerButton : Control
{
    public bool On, Busy, Fault;
    bool _hover;
    readonly System.Windows.Forms.Timer _animTimer;

    public PowerButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Selectable, true);
        Size = new Size(206, 206);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        TabStop = false;
        // time-based animation: phase comes from Environment.TickCount64 inside
        // OnPaint, so a jittery WM_TIMER never makes motion jerky
        _animTimer = new System.Windows.Forms.Timer { Interval = 33 };
        _animTimer.Tick += (s, e) => Invalidate();
    }

    void SyncTimer() { _animTimer.Enabled = Visible && (On || Busy); }

    public void SetState(bool on, bool busy, bool fault)
    {
        if (On == on && Busy == busy && Fault == fault) return;
        On = on; Busy = busy; Fault = fault;
        SyncTimer();
        Invalidate();
    }

    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); SyncTimer(); }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float cx = Width / 2f, cy = Height / 2f;
        float R = Math.Min(Width, Height) / 2f - 10;
        double t = Environment.TickCount64 / 1000.0;

        if (On)
        {
            // smooth breathing: two soft rings, phase driven by real time
            float wave = (float)(0.5 + 0.5 * Math.Sin(t * 2.2));
            float R1 = R + 5 + 2.5f * wave;
            int a1 = (int)(14 + 34 * wave);
            int a2 = (int)(6 + 18 * wave);
            using (var halo = new Pen(Color.FromArgb(a2, Ui.Accent), 5f)) g.DrawEllipse(halo, cx - R1, cy - R1, 2 * R1, 2 * R1);
            using (var halo = new Pen(Color.FromArgb(a1, Ui.Accent), 2f)) g.DrawEllipse(halo, cx - R - 6, cy - R - 6, 2 * (R + 6), 2 * (R + 6));
        }

        Color fill = On ? Ui.Accent : (_hover ? Ui.Surface2 : Ui.Surface);
        using (var br = new SolidBrush(fill)) g.FillEllipse(br, cx - R, cy - R, 2 * R, 2 * R);

        Color border = On ? Color.FromArgb(90, 255, 255, 255) : Fault ? Ui.Bad : Ui.Line2;
        using (var pen = new Pen(border, 1.5f)) g.DrawEllipse(pen, cx - R, cy - R, 2 * R, 2 * R);

        float r2 = R - 14;
        using (var pen = new Pen(On ? Color.FromArgb(70, 255, 255, 255) : Ui.Line, 1f))
            g.DrawEllipse(pen, cx - r2, cy - r2, 2 * r2, 2 * r2);

        if (Busy)
        {
            float ang = (float)((t * 320.0) % 360.0);
            using var pen = new Pen(Ui.Accent, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(pen, cx - R - 7, cy - R - 7, 2 * (R + 7), 2 * (R + 7), ang, 70);
        }

        Color ic = On ? Color.White : Busy ? Ui.Accent : Fault ? Ui.Bad : Ui.Text2;
        float ir = R * 0.40f;
        using (var pen = new Pen(ic, 3.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawArc(pen, cx - ir, cy - ir + 5, 2 * ir, 2 * ir, -60f, 300f);
            g.DrawLine(pen, cx, cy - ir - 2, cx, cy + 4);
        }
    }
}

public class PingChip : Control
{
    string _name = "";
    string _value = "—";
    int _state; // 0 none, 1 ok, 2 bad

    public PingChip(string name)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Selectable, false);
        _name = name;
        Height = 34;
        BackColor = Color.Transparent;
        FitWidth();
    }

    public void Set(int state, string value)
    {
        if (_state == state && _value == value) return;
        _state = state; _value = value;
        FitWidth();
        Invalidate();
    }

    int ValueW => 78;

    public void FitWidth()
    {
        var nw = TextRenderer.MeasureText(_name, Ui.Base).Width;
        Width = 16 + 8 + 8 + nw + 10 + ValueW + 12;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using (var path = Ui.Round(rect, Height / 2f))
        {
            using var b = new SolidBrush(Ui.Surface);
            g.FillPath(b, path);
            using var p = new Pen(Ui.Line, 1f);
            g.DrawPath(p, path);
        }
        var dotC = _state == 1 ? Ui.Good : _state == 2 ? Ui.Bad : _state == 3 ? Ui.Warn : Ui.Text3;
        using (var b = new SolidBrush(dotC)) g.FillEllipse(b, 16, Height / 2 - 4, 8, 8);

        var nameRect = new Rectangle(32, 0, Width - 32 - ValueW - 12, Height);
        TextRenderer.DrawText(g, _name, Ui.Base, nameRect, Ui.Text2, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        var valC = _state == 1 ? Ui.Good : _state == 2 ? Ui.Bad : _state == 3 ? Ui.Warn : Ui.Text3;
        var valRect = new Rectangle(Width - ValueW - 14, 0, ValueW, Height);
        TextRenderer.DrawText(g, _value, Ui.Mono, valRect, valC, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
    }
}

public class NavButton : Control
{
    public string Kind = "home";
    public string Title = "";
    public bool Active;
    bool _hover;

    public NavButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
        Height = 40;
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (Active || _hover)
        {
            using var path = Ui.Round(new RectangleF(0, 0, Width, Height), 10);
            using var b = new SolidBrush(Active ? Ui.Surface2 : Ui.Surface);
            g.FillPath(b, path);
        }
        var col = Active ? Ui.Text : Ui.Text2;
        var ic = Active ? Ui.Accent : Ui.Text2;
        if (Active)
        {
            using var barPath = Ui.Round(new RectangleF(0, Height / 2f - 10, 3, 20), 1.5f);
            using var barBrush = new SolidBrush(Ui.Accent);
            g.FillPath(barBrush, barPath);
        }
        DrawIcon(g, Kind, new RectangleF(12, (Height - 18) / 2f, 18, 18), ic);
        TextRenderer.DrawText(g, Title, Ui.Base, new Point(40, (Height - 19) / 2 + 1), col, TextFormatFlags.NoPadding);
    }

    static void DrawIcon(Graphics g, string kind, RectangleF r, Color c)
    {
        using var pen = new Pen(c, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float x = r.X, y = r.Y, w = r.Width, h = r.Height;
        switch (kind)
        {
            case "home":
                g.DrawLines(pen, new[] { new PointF(x + 2, y + 9), new PointF(x + w / 2, y + 2), new PointF(x + w - 2, y + 9) });
                g.DrawLines(pen, new[] { new PointF(x + 4, y + 8), new PointF(x + 4, y + h - 2), new PointF(x + w - 4, y + h - 2), new PointF(x + w - 4, y + 8) });
                break;
            case "checks":
                g.DrawLines(pen, new[]
                {
                    new PointF(x + 1, y + 9), new PointF(x + 4.5f, y + 9), new PointF(x + 7, y + 4),
                    new PointF(x + 11, y + 14), new PointF(x + 13.5f, y + 9), new PointF(x + w - 1, y + 9),
                });
                break;
            case "settings":
                g.DrawLine(pen, x + 2, y + 5.5f, x + 7, y + 5.5f);
                g.DrawEllipse(pen, x + 7, y + 3.3f, 4.4f, 4.4f);
                g.DrawLine(pen, x + 11.4f, y + 5.5f, x + w - 2, y + 5.5f);
                g.DrawLine(pen, x + 2, y + 12.5f, x + 9, y + 12.5f);
                g.DrawEllipse(pen, x + 9, y + 10.3f, 4.4f, 4.4f);
                g.DrawLine(pen, x + 13.4f, y + 12.5f, x + w - 2, y + 12.5f);
                break;
            case "logs":
                g.DrawRectangle(pen, x + 3.5f, y + 2, w - 7, h - 4);
                g.DrawLine(pen, x + 6.5f, y + 6.5f, x + w - 6.5f, y + 6.5f);
                g.DrawLine(pen, x + 6.5f, y + 9.8f, x + w - 6.5f, y + 9.8f);
                g.DrawLine(pen, x + 6.5f, y + 13f, x + w - 9.5f, y + 13f);
                break;
        }
    }
}

public class CheckRow : Control
{
    string _name = "";
    string _stateText = "—";
    string _ms = "";
    int _dot; // 0 off, 1 ok, 2 bad

    public CheckRow()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
        Height = 46;
        BackColor = Color.Transparent;
    }

    public void Set(string name, int dot, string stateText, string ms)
    {
        _name = name; _dot = dot; _stateText = stateText; _ms = ms;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using (var path = Ui.Round(rect, 12))
        {
            using var b = new SolidBrush(Ui.Surface);
            g.FillPath(b, path);
            using var p = new Pen(Ui.Line, 1f);
            g.DrawPath(p, path);
        }
        var dotC = _dot == 1 ? Ui.Good : _dot == 2 ? Ui.Bad : Ui.Text3;
        using (var b = new SolidBrush(dotC)) g.FillEllipse(b, 16, Height / 2 - 4, 8, 8);
        TextRenderer.DrawText(g, _name, Ui.Base, new Rectangle(36, 0, 220, Height), Ui.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
        var stC = _dot == 1 ? Ui.Good : _dot == 2 ? Ui.Bad : Ui.Text2;
        TextRenderer.DrawText(g, _stateText, Ui.Base, new Rectangle(Width - 260, 0, 130, Height), stC, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, _ms, Ui.Mono, new Rectangle(Width - 112, 0, 96, Height), Ui.Text2, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
    }
}

public class DarkMenuColors : ProfessionalColorTable
{
    public override Color MenuItemSelected => Ui.Surface3;
    public override Color MenuItemSelectedGradientBegin => Ui.Surface3;
    public override Color MenuItemSelectedGradientEnd => Ui.Surface3;
    public override Color MenuBorder => Ui.Line2;
    public override Color MenuItemBorder => Ui.Line2;
    public override Color ToolStripDropDownBackground => Ui.Surface2;
    public override Color ImageMarginGradientBegin => Ui.Surface2;
    public override Color ImageMarginGradientMiddle => Ui.Surface2;
    public override Color ImageMarginGradientEnd => Ui.Surface2;
    public override Color SeparatorDark => Ui.Line;
    public override Color SeparatorLight => Ui.Line;
}

public class Toggle : Control
{
    public bool On;
    public event Action Changed;
    bool _hover;

    public Toggle()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
        Size = new Size(42, 24);
        Cursor = Cursors.Hand;
        BackColor = Color.Transparent;
    }

    public void Set(bool on)
    {
        if (On == on) return;
        On = on;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnClick(EventArgs e)
    {
        On = !On;
        Invalidate();
        Changed?.Invoke();
        base.OnClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using (var path = Ui.Round(rect, Height / 2f))
        {
            var bg = On ? Ui.Accent : (_hover ? Ui.Surface3 : Ui.Surface2);
            using var b = new SolidBrush(bg);
            g.FillPath(b, path);
        }
        float x = On ? Width - 21 : 3;
        using (var b = new SolidBrush(On ? Color.White : Ui.Text3)) g.FillEllipse(b, x, 3, 18, 18);
    }
}
