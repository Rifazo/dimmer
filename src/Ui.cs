// Dimmer UI: custom-drawn tray popup and tray controller.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Theme
{
    public static readonly Color Bg = Color.FromArgb(4, 8, 5);
    public static readonly Color Fg = Color.FromArgb(0, 255, 102);
    public static readonly Color Hot = Color.FromArgb(200, 255, 215);
    public static readonly Color Dim = Color.FromArgb(0, 165, 66);
    public static readonly Color Faint = Color.FromArgb(0, 70, 30);
    public static readonly Color Track = Color.FromArgb(0, 34, 15);

    public static Color A(Color c, int a) { return Color.FromArgb(Math.Max(0, Math.Min(255, a)), c); }

    public static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static FontFamily Mono()
    {
        foreach (var name in new[] { "Cascadia Mono", "Consolas", "Courier New" })
            foreach (var f in FontFamily.Families)
                if (f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return f;
        return FontFamily.GenericMonospace;
    }

    public static bool HasFont(string name)
    {
        foreach (var f in FontFamily.Families)
            if (f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}

class Popup : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    // Layout in logical (96 dpi) pixels; everything is scaled at paint time.
    const float W = 320, H = 216;
    static readonly int[] Presets = { 10, 25, 50, 75, 100 };
    static readonly RectangleF TrackR = new RectangleF(26, 124, 268, 6);
    static readonly RectangleF TrackHit = new RectangleF(12, 106, 296, 38);
    static readonly RectangleF ToggleR = new RectangleF(26, 190, 30, 16);
    static readonly RectangleF ToggleHit = new RectangleF(20, 184, 180, 28);

    public event Action<int> ValueChanged;
    public event Action<bool> StartupToggled;
    public DateTime LastHidden = DateTime.MinValue;

    readonly float scale;
    readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer { Interval = 33 };
    readonly Random rnd = new Random();
    readonly FontFamily mono;
    readonly Font rainFont, pctFont, labelFont, valueFont, chipFont;
    readonly string glyphs;
    readonly SolidBrush[] rainBrushes = new SolidBrush[16];
    readonly SolidBrush headBrush;

    // digital rain state
    const float Cell = 13f;
    readonly int cols, rows;
    readonly float[] head, speed;
    readonly int[] len;
    readonly char[,] grid;

    int value = 100;
    float shown = 100;
    bool ready, startupOn, dragging;
    string signal = "--", output = "--";
    int hover = -1;          // 0 slider, 1..5 presets, 9 toggle
    int frame, scramble;
    float appear = 1, knob = 1;

    public Popup()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Bg;
        KeyPreview = true;

        using (var g = CreateGraphics()) scale = g.DpiX / 96f;
        ClientSize = new Size((int)Math.Ceiling(W * scale), (int)Math.Ceiling(H * scale));

        mono = Theme.Mono();
        pctFont = new Font(mono, 18f, FontStyle.Bold, GraphicsUnit.Pixel);
        labelFont = new Font(mono, 9.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        valueFont = new Font(mono, 12f, FontStyle.Bold, GraphicsUnit.Pixel);
        chipFont = new Font(mono, 11f, FontStyle.Bold, GraphicsUnit.Pixel);

        var sb = new StringBuilder("0123456789:.=*+<>");
        bool jp = Theme.HasFont("MS Gothic");
        if (jp) for (char c = (char)0xFF66; c <= (char)0xFF9D; c++) sb.Append(c);
        else sb.Append("ABCDEFZ|");
        glyphs = sb.ToString();
        rainFont = jp ? new Font("MS Gothic", 12f, FontStyle.Regular, GraphicsUnit.Pixel)
                      : new Font(mono, 11f, FontStyle.Regular, GraphicsUnit.Pixel);
        for (int i = 0; i < rainBrushes.Length; i++) rainBrushes[i] = new SolidBrush(Theme.A(Theme.Fg, 4 + i * 4));
        headBrush = new SolidBrush(Theme.A(Theme.Hot, 120));

        cols = (int)(W / Cell) + 1;
        rows = (int)(H / Cell) + 2;
        head = new float[cols]; speed = new float[cols]; len = new int[cols];
        grid = new char[cols, rows];
        for (int c = 0; c < cols; c++)
        {
            ResetDrop(c);
            head[c] = rnd.Next(-rows, rows);
            for (int r = 0; r < rows; r++) grid[c, r] = RandGlyph();
        }

        anim.Tick += OnTick;
    }

    char RandGlyph() { return glyphs[rnd.Next(glyphs.Length)]; }

    void ResetDrop(int c)
    {
        head[c] = -rnd.Next(1, rows);
        speed[c] = 0.15f + (float)rnd.NextDouble() * 0.35f;
        len[c] = 5 + rnd.Next(12);
    }

    // ---------- public API ----------
    public void SetState(int level, bool isReady, string sig, string outp)
    {
        value = level; shown = level; ready = isReady; signal = sig; output = outp;
        Invalidate();
    }

    public bool StartupOn
    {
        get { return startupOn; }
        set { startupOn = value; Invalidate(); }
    }

    public void ShowNearTray()
    {
        Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        Point c = Cursor.Position;
        int x = Math.Max(wa.Left + 10, Math.Min(c.X - Width / 2, wa.Right - Width - 10));
        int y = c.Y > wa.Top + wa.Height / 2 ? wa.Bottom - Height - 10 : wa.Top + 10;
        Location = new Point(x, y);
        appear = 0;
        scramble = 12;
        knob = startupOn ? 1 : 0;
        Show();
        Activate();
        anim.Start();
    }

    // ---------- window chrome ----------
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x20000;   // CS_DROPSHADOW
            cp.ExStyle |= 0x80;         // WS_EX_TOOLWINDOW
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int hr = -1;
        try
        {
            int round = 2;                       // DWMWCP_ROUND
            hr = DwmSetWindowAttribute(Handle, 33, ref round, 4);
            int border = 0x00305C00;             // COLORREF (BGR): dark green
            DwmSetWindowAttribute(Handle, 34, ref border, 4);
        }
        catch { }
        if (hr != 0)   // pre-Windows 11: clip the window ourselves
            Region = new Region(Theme.Round(new RectangleF(0, 0, Width, Height), 8 * scale));
    }

    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Hide(); }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) { anim.Stop(); dragging = false; hover = -1; LastHidden = DateTime.Now; }
    }

    // ---------- animation ----------
    void OnTick(object s, EventArgs e)
    {
        frame++;
        for (int c = 0; c < cols; c++)
        {
            head[c] += speed[c];
            if (head[c] - len[c] > rows) ResetDrop(c);
        }
        for (int k = 0; k < 8; k++) grid[rnd.Next(cols), rnd.Next(rows)] = RandGlyph();

        shown += (value - shown) * 0.35f;
        if (Math.Abs(value - shown) < 0.05f) shown = value;
        if (appear < 1) appear = Math.Min(1, appear + 0.16f);
        if (scramble > 0) scramble--;
        float kt = startupOn ? 1 : 0;
        knob += (kt - knob) * 0.4f;
        Invalidate();
    }

    // ---------- input ----------
    PointF Logical(Point p) { return new PointF(p.X / scale, p.Y / scale); }

    RectangleF ChipRect(int i)
    {
        float gap = 8, w = (TrackR.Width - gap * (Presets.Length - 1)) / Presets.Length;
        return new RectangleF(TrackR.X + i * (w + gap), 152, w, 24);
    }

    int HitTest(PointF p)
    {
        if (TrackHit.Contains(p)) return 0;
        for (int i = 0; i < Presets.Length; i++) if (ChipRect(i).Contains(p)) return i + 1;
        if (ToggleHit.Contains(p)) return 9;
        return -1;
    }

    void SetValue(int v)
    {
        if (!ready) return;
        v = Math.Max(0, Math.Min(100, v));
        if (v == value) return;
        value = v;
        var h = ValueChanged;
        if (h != null) h(v);
        Invalidate();
    }

    void SetFromX(float x) { SetValue((int)Math.Round((x - TrackR.X) / TrackR.Width * 100)); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        var p = Logical(e.Location);
        int hit = HitTest(p);
        if (hit == 0) { dragging = true; Capture = true; SetFromX(p.X); }
        else if (hit >= 1 && hit <= Presets.Length) SetValue(Presets[hit - 1]);
        else if (hit == 9)
        {
            startupOn = !startupOn;
            var h = StartupToggled;
            if (h != null) h(startupOn);
        }
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = Logical(e.Location);
        if (dragging) { SetFromX(p.X); return; }
        int h = HitTest(p);
        if (h != hover) { hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        dragging = false;
        Capture = false;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!dragging) { hover = -1; Invalidate(); }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        SetValue(value + (e.Delta > 0 ? 2 : -2));
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape: Hide(); return true;
            case Keys.Right: case Keys.Up: SetValue(value + 1); return true;
            case Keys.Left: case Keys.Down: SetValue(value - 1); return true;
            case Keys.PageUp: SetValue(value + 10); return true;
            case Keys.PageDown: SetValue(value - 10); return true;
            case Keys.Home: SetValue(0); return true;
            case Keys.End: SetValue(100); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---------- painting ----------
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Bg);
        g.ScaleTransform(scale, scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        DrawRain(g);
        DrawChrome(g);
        DrawHeader(g);
        DrawReadout(g);
        DrawSlider(g);
        DrawChips(g);
        DrawFooter(g);

        if (appear < 1)   // fade in from black
            using (var b = new SolidBrush(Theme.A(Theme.Bg, (int)(255 * (1 - appear) * (1 - appear)))))
                g.FillRectangle(b, 0, 0, W, H);
    }

    void DrawRain(Graphics g)
    {
        for (int c = 0; c < cols; c++)
        {
            int top = (int)head[c];
            float x = c * Cell;
            for (int k = 0; k <= len[c]; k++)
            {
                int r = top - k;
                if (r < 0 || r >= rows) continue;
                Brush b = k == 0 ? headBrush
                    : rainBrushes[Math.Max(0, (int)((rainBrushes.Length - 1) * (1 - (float)k / len[c])))];
                g.DrawString(grid[c, r].ToString(), rainFont, b, x, r * Cell);
            }
        }
        // darken toward the bottom so controls stay crisp
        using (var lg = new LinearGradientBrush(new RectangleF(0, 0, W, H),
                   Theme.A(Theme.Bg, 95), Theme.A(Theme.Bg, 225), LinearGradientMode.Vertical))
            g.FillRectangle(lg, 0, 0, W, H);
        // scanlines
        using (var p = new Pen(Color.FromArgb(28, 0, 0, 0)))
            for (float y = 0; y < H; y += 3) g.DrawLine(p, 0, y, W, y);
    }

    void DrawChrome(Graphics g)
    {
        using (var path = Theme.Round(new RectangleF(0.5f, 0.5f, W - 1, H - 1), 8))
        using (var p = new Pen(Theme.A(Theme.Fg, 45)))
            g.DrawPath(p, path);

        // HUD corner brackets
        using (var p = new Pen(Theme.A(Theme.Fg, 150), 1.5f))
        {
            float i = 7, l = 10;
            g.DrawLines(p, new[] { new PointF(i, i + l), new PointF(i, i), new PointF(i + l, i) });
            g.DrawLines(p, new[] { new PointF(W - i - l, i), new PointF(W - i, i), new PointF(W - i, i + l) });
            g.DrawLines(p, new[] { new PointF(i, H - i - l), new PointF(i, H - i), new PointF(i + l, H - i) });
            g.DrawLines(p, new[] { new PointF(W - i - l, H - i), new PointF(W - i, H - i), new PointF(W - i, H - i - l) });
        }
    }

    void DrawHeader(Graphics g)
    {
        using (var b = new SolidBrush(Theme.Dim))
            g.DrawString("DIMMER // BRIGHTNESS", labelFont, b, 24, 15);

        string status = ready ? "ONLINE" : "SCANNING";
        var sf = new StringFormat { Alignment = StringAlignment.Far };
        using (var b = new SolidBrush(ready ? Theme.Fg : Theme.Dim))
            g.DrawString(status, labelFont, b, new RectangleF(150, 15, 146, 14), sf);
        float tw = g.MeasureString(status, labelFont).Width;
        float pulse = 0.5f + 0.5f * (float)Math.Sin(frame * 0.18);
        using (var b = new SolidBrush(Theme.A(Theme.Fg, ready ? 110 + (int)(145 * pulse) : 60 + (int)(100 * pulse))))
            g.FillEllipse(b, 296 - tw - 6, 19, 6, 6);

        // divider
        using (var lg = new LinearGradientBrush(new RectangleF(24, 34, 272, 1), Theme.A(Theme.Fg, 0), Theme.A(Theme.Fg, 0), 0f))
        {
            var blend = new ColorBlend
            {
                Colors = new[] { Theme.A(Theme.Fg, 0), Theme.A(Theme.Fg, 110), Theme.A(Theme.Fg, 0) },
                Positions = new[] { 0f, 0.5f, 1f }
            };
            lg.InterpolationColors = blend;
            g.FillRectangle(lg, 24, 34, 272, 1);
        }
    }

    void DrawReadout(Graphics g)
    {
        int v = (int)Math.Round(shown);
        string digits = ready ? v.ToString("000") : "---";
        var chars = digits.ToCharArray();
        for (int i = 0; i < 3; i++)
            if (scramble > 9 - i * 3 || !ready) chars[i] = (char)('0' + rnd.Next(10));
        if (!ready && frame % 2 == 0) chars = "---".ToCharArray();
        digits = new string(chars);

        // Leading zeros are drawn dim, significant digits bright and glowing.
        int lead = 0;
        if (ready && scramble == 0) while (lead < 2 && digits[lead] == '0') lead++;
        string bright = new string(' ', lead) + digits.Substring(lead);
        string dim = digits.Substring(0, lead);
        var origin = new PointF(20, 40);

        using (var path = new GraphicsPath(FillMode.Winding))
        using (var dimPath = new GraphicsPath(FillMode.Winding))
        {
            path.AddString(bright, mono, (int)FontStyle.Bold, 54f, origin, StringFormat.GenericTypographic);
            if (lead > 0)
            {
                dimPath.AddString(dim, mono, (int)FontStyle.Bold, 54f, origin, StringFormat.GenericTypographic);
                using (var b = new SolidBrush(Theme.A(Theme.Fg, 38))) g.FillPath(b, dimPath);
            }
            foreach (var gl in new[] { new { w = 12f, a = 14 }, new { w = 7f, a = 26 }, new { w = 3f, a = 60 } })
                using (var p = new Pen(Theme.A(Theme.Fg, gl.a), gl.w) { LineJoin = LineJoin.Round })
                    g.DrawPath(p, path);
            var bounds = path.GetBounds();
            using (var lg = new LinearGradientBrush(new RectangleF(0, bounds.Top - 1, 10, bounds.Height + 2), Theme.Hot, Theme.Fg, LinearGradientMode.Vertical))
                g.FillPath(lg, path);

            using (var b = new SolidBrush(Theme.Dim))
                g.DrawString("%", pctFont, b, bounds.Right + 6, bounds.Bottom - 21);
        }

        // side telemetry
        DrawField(g, "SIGNAL", ready ? signal : "probing", 200, 48);
        DrawField(g, "OUTPUT", ready ? output : "--", 200, 78);
    }

    void DrawField(Graphics g, string label, string val, float x, float y)
    {
        // soft dark plate so the rain doesn't bleed through the text
        using (var path = Theme.Round(new RectangleF(x - 4, y - 2, 100, 30), 3))
        using (var b = new SolidBrush(Theme.A(Theme.Bg, 190)))
            g.FillPath(b, path);
        using (var b = new SolidBrush(Theme.A(Theme.Dim, 200))) g.DrawString(label, labelFont, b, x, y);
        using (var b = new SolidBrush(Theme.Fg)) g.DrawString(val, valueFont, b, x, y + 12);
        using (var p = new Pen(Theme.A(Theme.Fg, 90))) g.DrawLine(p, x - 8, y + 2, x - 8, y + 25);
    }

    void DrawSlider(Graphics g)
    {
        var t = TrackR;
        float frac = Math.Max(0, Math.Min(1, shown / 100f));
        float cx = t.X + t.Width * frac, cy = t.Y + t.Height / 2;

        using (var path = Theme.Round(t, 3))
        using (var b = new SolidBrush(Theme.Track))
            g.FillPath(b, path);

        if (frac > 0.005f)
        {
            var fill = new RectangleF(t.X, t.Y, Math.Max(t.Height, cx - t.X), t.Height);
            using (var path = Theme.Round(RectangleF.Inflate(fill, 3, 3), 6))
            using (var b = new SolidBrush(Theme.A(Theme.Fg, ready ? 28 : 10)))
                g.FillPath(b, path);
            using (var path = Theme.Round(fill, 3))
            using (var lg = new LinearGradientBrush(new RectangleF(t.X - 1, t.Y, t.Width + 2, t.Height),
                       Color.FromArgb(0, 90, 38), ready ? Theme.Fg : Theme.Dim, LinearGradientMode.Horizontal))
                g.FillPath(lg, path);
        }

        // ticks
        for (int i = 0; i <= 10; i++)
        {
            float x = t.X + t.Width * i / 10f;
            bool major = i % 5 == 0;
            using (var p = new Pen(i * 10 <= shown + 0.01f ? Theme.A(Theme.Fg, 150) : Theme.Faint))
                g.DrawLine(p, x, t.Bottom + 8, x, t.Bottom + (major ? 14 : 11));
        }

        // thumb
        bool active = dragging || hover == 0;
        if (active)
            using (var b = new SolidBrush(Theme.A(Theme.Fg, 40)))
                g.FillEllipse(b, cx - 15, cy - 15, 30, 30);
        using (var b = new SolidBrush(Theme.Bg)) g.FillEllipse(b, cx - 8, cy - 8, 16, 16);
        using (var p = new Pen(ready ? Theme.Fg : Theme.Dim, 2f)) g.DrawEllipse(p, cx - 8, cy - 8, 16, 16);
        using (var b = new SolidBrush(active ? Theme.Hot : Theme.Fg)) g.FillEllipse(b, cx - 3, cy - 3, 6, 6);
    }

    void DrawChips(Graphics g)
    {
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        for (int i = 0; i < Presets.Length; i++)
        {
            var r = ChipRect(i);
            bool on = ready && value == Presets[i];
            bool hov = hover == i + 1;
            Color fill = on ? Theme.A(Theme.Fg, 42) : hov ? Theme.A(Theme.Fg, 16) : Theme.A(Theme.Bg, 160);
            Color border = on ? Theme.Fg : hov ? Theme.Dim : Theme.Faint;
            Color text = on ? Theme.Hot : hov ? Theme.Fg : Theme.Dim;
            using (var path = Theme.Round(r, 4))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                using (var p = new Pen(border)) g.DrawPath(p, path);
            }
            string label = Presets[i] == 100 ? "MAX" : Presets[i].ToString();
            using (var b = new SolidBrush(text)) g.DrawString(label, chipFont, b, r, sf);
        }
    }

    void DrawFooter(Graphics g)
    {
        var t = ToggleR;
        bool hov = hover == 9;
        using (var path = Theme.Round(t, t.Height / 2))
        {
            using (var b = new SolidBrush(Theme.A(Theme.Fg, (int)(15 + 55 * knob)))) g.FillPath(b, path);
            using (var p = new Pen(knob > 0.5f ? Theme.Fg : hov ? Theme.Dim : Theme.Faint)) g.DrawPath(p, path);
        }
        float kx = t.X + 3 + (t.Width - t.Height) * knob;
        using (var b = new SolidBrush(knob > 0.5f ? Theme.Hot : Theme.Dim))
            g.FillEllipse(b, kx, t.Y + 3, t.Height - 6, t.Height - 6);

        using (var b = new SolidBrush(startupOn || hov ? Theme.Fg : Theme.Dim))
            g.DrawString("START WITH WINDOWS", labelFont, b, t.Right + 8, t.Y + 2);

        var sf = new StringFormat { Alignment = StringAlignment.Far };
        using (var b = new SolidBrush(Theme.A(Theme.Dim, 150)))
            g.DrawString("WHEEL / ARROWS", labelFont, b, new RectangleF(150, t.Y + 2, 144, 14), sf);
    }
}

class MatrixMenuColors : ProfessionalColorTable
{
    static readonly Color Bg = Color.FromArgb(8, 14, 9);
    static readonly Color Sel = Color.FromArgb(0, 58, 26);
    public override Color ToolStripDropDownBackground { get { return Bg; } }
    public override Color ImageMarginGradientBegin { get { return Bg; } }
    public override Color ImageMarginGradientMiddle { get { return Bg; } }
    public override Color ImageMarginGradientEnd { get { return Bg; } }
    public override Color MenuBorder { get { return Theme.Faint; } }
    public override Color MenuItemBorder { get { return Theme.Dim; } }
    public override Color MenuItemSelected { get { return Sel; } }
    public override Color MenuItemSelectedGradientBegin { get { return Sel; } }
    public override Color MenuItemSelectedGradientEnd { get { return Sel; } }
    public override Color SeparatorDark { get { return Theme.Faint; } }
    public override Color SeparatorLight { get { return Bg; } }
    public override Color CheckBackground { get { return Sel; } }
    public override Color CheckSelectedBackground { get { return Sel; } }
    public override Color CheckPressedBackground { get { return Sel; } }
    public override Color ButtonSelectedBorder { get { return Theme.Dim; } }
}

class TrayApp : ApplicationContext
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    readonly NotifyIcon tray;
    readonly Popup popup;
    readonly Backend backend = new Backend();
    readonly System.Windows.Forms.Timer debounce = new System.Windows.Forms.Timer { Interval = 120 };
    readonly AutoResetEvent signal = new AutoResetEvent(false);
    readonly Thread worker;
    int target = -1;          // pending level for the worker (-1 = none)
    int level = 100;
    int iconRays = -1;
    bool ready, quitting;

    public TrayApp()
    {
        popup = new Popup();
        var _ = popup.Handle;   // create handle so BeginInvoke works before first show

        popup.ValueChanged += v =>
        {
            level = v;
            UpdateTray();
            debounce.Stop();
            debounce.Start();
        };
        popup.StartupToggled += on => SetStartup(on);
        popup.StartupOn = Settings.StartupEnabled;
        debounce.Tick += delegate { debounce.Stop(); Queue(level); Settings.SetInt("Level", level); };

        var menu = new ContextMenuStrip
        {
            Renderer = new ToolStripProfessionalRenderer(new MatrixMenuColors()),
            ShowImageMargin = false,
            Font = new Font(Theme.Mono(), 9f)
        };
        var open = new ToolStripMenuItem("Open");
        var startupItem = new ToolStripMenuItem("Start with Windows") { CheckOnClick = true };
        var exit = new ToolStripMenuItem("Exit");
        open.Click += delegate { popup.ShowNearTray(); };
        startupItem.Click += delegate { SetStartup(startupItem.Checked); };
        exit.Click += delegate { Quit(); };
        menu.Opening += delegate { startupItem.Checked = Settings.StartupEnabled; };
        menu.Items.AddRange(new ToolStripItem[] { open, startupItem, new ToolStripSeparator(), exit });
        foreach (ToolStripItem it in menu.Items) it.ForeColor = Theme.Fg;
        menu.ShowCheckMargin = true;

        tray = new NotifyIcon { Text = "Dimmer", ContextMenuStrip = menu, Visible = true };
        UpdateTray();
        tray.MouseClick += (s, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            if (popup.Visible) { popup.Hide(); return; }
            // The click that deactivated (and hid) the popup should not reopen it.
            if ((DateTime.Now - popup.LastHidden).TotalMilliseconds < 250) return;
            popup.ShowNearTray();
        };

        // "Runs always": enable autostart on the very first launch only; user can turn it off.
        if (Settings.GetInt("Initialized", 0) == 0)
        {
            Settings.SetInt("Initialized", 1);
            SetStartup(true);
        }
        else if (Settings.StartupEnabled)
        {
            SetStartup(true);   // refresh the path in case the exe was moved
        }

        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;

        worker = new Thread(WorkerLoop) { IsBackground = true, Name = "Dimmer worker" };
        worker.Start();
    }

    void SetStartup(bool on)
    {
        try { Settings.StartupEnabled = on; } catch { }
        popup.StartupOn = Settings.StartupEnabled;
    }

    void OnDisplayChanged(object s, EventArgs e)
    {
        // Monitors may have been plugged/unplugged; gamma ramps get reset on mode changes.
        if (ready && !backend.Hardware) Queue(level);
    }

    void Queue(int value)
    {
        Interlocked.Exchange(ref target, value);
        signal.Set();
    }

    void WorkerLoop()
    {
        int current = backend.Detect();
        int start = current >= 0 ? current : Settings.GetInt("Level", 100);
        if (current < 0 && start < 100) backend.Set(start);   // re-apply saved software dim

        popup.BeginInvoke((MethodInvoker)delegate
        {
            level = start;
            ready = true;
            popup.SetState(start, true, backend.Signal, backend.Output);
            UpdateTray();
        });

        while (!quitting)
        {
            signal.WaitOne();
            int v = Interlocked.Exchange(ref target, -1);
            if (v >= 0 && !quitting) backend.Set(v);
        }
    }

    void UpdateTray()
    {
        tray.Text = ready ? "Dimmer - brightness " + level + "%" : "Dimmer - scanning displays";
        int rays = (int)Math.Ceiling(level / 12.5);
        if (rays == iconRays) return;
        iconRays = rays;
        var old = tray.Icon;
        tray.Icon = MakeIcon(rays);
        if (old != null) old.Dispose();
    }

    void Quit()
    {
        quitting = true;
        signal.Set();
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        try { backend.Restore(); } catch { }
        tray.Visible = false;
        tray.Dispose();
        popup.Close();
        ExitThread();
    }

    static Icon MakeIcon(int litRays)
    {
        int s = SystemInformation.SmallIconSize.Width;
        using (var bmp = IconArt.Render(s, litRays, false))
        {
            IntPtr h = bmp.GetHicon();
            var icon = (Icon)Icon.FromHandle(h).Clone();
            DestroyIcon(h);
            return icon;
        }
    }
}

// Icon artwork: a sun whose lit rays show the level. Rendered 4x and downsampled for clean edges.
static class IconArt
{
    public static Bitmap Render(int size, int litRays, bool tile)
    {
        const int K = 4;
        float S = size * K;
        using (var big = new Bitmap((int)S, (int)S))
        {
            using (var g = Graphics.FromImage(big))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                float glyph = S;
                if (tile)
                {
                    var r = new RectangleF(S * 0.04f, S * 0.04f, S * 0.92f, S * 0.92f);
                    using (var path = Theme.Round(r, S * 0.2f))
                    {
                        using (var lg = new LinearGradientBrush(r, Color.FromArgb(14, 30, 18), Color.FromArgb(2, 6, 3), LinearGradientMode.Vertical))
                            g.FillPath(lg, path);
                        using (var p = new Pen(Theme.A(Theme.Fg, 110), Math.Max(K, S * 0.025f)))
                            g.DrawPath(p, path);
                    }
                    glyph = S * 0.74f;
                }

                float c = S / 2f;
                float core = glyph * 0.2f;
                float r0 = core * 1.75f, r1 = glyph * 0.45f;
                float w = Math.Max(1.3f * K, glyph / 10f);

                if (tile)   // soft glow behind the glyph
                {
                    foreach (var gl in new[] { new { m = 3.2f, a = 22 }, new { m = 2.0f, a = 40 } })
                    {
                        DrawRays(g, c, r0, r1, w * gl.m, 8, Theme.A(Theme.Fg, gl.a), Theme.A(Theme.Fg, gl.a));
                        using (var b = new SolidBrush(Theme.A(Theme.Fg, gl.a)))
                        {
                            float rr = core + w * gl.m / 2;
                            g.FillEllipse(b, c - rr, c - rr, rr * 2, rr * 2);
                        }
                    }
                }
                else        // dark outline so it reads on light taskbars too
                {
                    float ow = w + K * 1.6f;
                    DrawRays(g, c, r0, r1, ow, 8, Theme.A(Theme.Bg, 170), Theme.A(Theme.Bg, 110));
                    using (var b = new SolidBrush(Theme.A(Theme.Bg, 170)))
                    {
                        float rr = core + K * 0.8f;
                        g.FillEllipse(b, c - rr, c - rr, rr * 2, rr * 2);
                    }
                }

                DrawRays(g, c, r0, r1, w, litRays, Theme.Fg, Color.FromArgb(0, 105, 45));

                var coreRect = new RectangleF(c - core, c - core, core * 2, core * 2);
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(coreRect);
                    using (var pg = new PathGradientBrush(path))
                    {
                        pg.CenterPoint = new PointF(c - core * 0.25f, c - core * 0.25f);
                        pg.CenterColor = Theme.Hot;
                        pg.SurroundColors = new[] { Theme.Fg };
                        g.FillPath(pg, path);
                    }
                }
            }

            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.Clear(Color.Transparent);
                g.DrawImage(big, 0, 0, size, size);
            }
            return bmp;
        }
    }

    static void DrawRays(Graphics g, float c, float r0, float r1, float w, int lit, Color on, Color off)
    {
        for (int i = 0; i < 8; i++)
        {
            double a = -Math.PI / 2 + i * Math.PI / 4;   // start at 12 o'clock, clockwise
            using (var pen = new Pen(i < lit ? on : off, w) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(pen,
                    c + (float)(Math.Cos(a) * r0), c + (float)(Math.Sin(a) * r0),
                    c + (float)(Math.Cos(a) * r1), c + (float)(Math.Sin(a) * r1));
        }
    }

    // Multi-size .ico (PNG-compressed entries) for the exe / Explorer / Start menu.
    public static void WriteIco(string path)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        var pngs = new System.Collections.Generic.List<byte[]>();
        foreach (int s in sizes)
            using (var bmp = Render(s, 8, s >= 32))
            using (var ms = new System.IO.MemoryStream())
            {
                bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                pngs.Add(ms.ToArray());
            }
        using (var fs = System.IO.File.Create(path))
        using (var w = new System.IO.BinaryWriter(fs))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32);
                w.Write(pngs[i].Length); w.Write(offset);
                offset += pngs[i].Length;
            }
            foreach (var p in pngs) w.Write(p);
        }
    }
}
