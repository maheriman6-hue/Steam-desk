using System.Drawing.Drawing2D;

namespace PCDeck;

internal enum DeckStyle { Key, Action, Group, Tool, Primary }

internal sealed class DeckControl : Button
{
    internal static readonly Color Canvas = Color.FromArgb(42, 43, 46);
    internal static readonly Color Rail = Color.FromArgb(32, 33, 36);
    internal static readonly Color Raised = Color.FromArgb(55, 56, 60);
    internal static readonly Color Muted = Color.FromArgb(173, 177, 186);
    internal static readonly Color Accent = Color.FromArgb(201, 243, 107);
    private readonly DeckStyle style;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 16 };
    private float amount, start, target;
    private long began;
    private bool pressed, drag;
    private Point origin;
    [System.ComponentModel.DefaultValue(null)]
    internal string? Symbol { get; set; }
    [System.ComponentModel.DefaultValue(null)]
    internal string? DragType { get; init; }
    [System.ComponentModel.DefaultValue(false)]
    internal bool HasMenu { get; init; }
    [System.ComponentModel.DefaultValue(false)]
    internal bool Expanded { get; set; }
    [System.ComponentModel.DefaultValue(false)]
    internal bool CaptionButton { get; set; }
    [System.ComponentModel.DefaultValue(false)]
    internal bool HighlightReceiver { get; set; }

    public DeckControl(string label, DeckStyle kind, string? symbol = null)
    {
        Text = label;
        style = kind;
        Symbol = symbol;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        Margin = Padding.Empty;
        DoubleBuffered = true;
        ResizeRedraw = true;
        UseVisualStyleBackColor = false;
        ForeColor = Color.WhiteSmoke;
        timer.Tick += (_, _) =>
        {
            var t = Math.Min(1f, (Environment.TickCount64 - began) / 125f);
            amount = target + (start - target) * (1 - t) * (1 - t);
            if (t >= 1) timer.Stop();
            Invalidate();
        };
        MouseEnter += (_, _) => Fade(1);
        MouseLeave += (_, _) => Fade(0);
        GotFocus += (_, _) => Invalidate();
        LostFocus += (_, _) => Invalidate();
        MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            pressed = true;
            origin = e.Location;
            Invalidate();
        };
        MouseCaptureChanged += (_, _) => { pressed = false; Invalidate(); };
        MouseMove += (_, e) =>
        {
            if (!pressed || DragType == null || e.Button != MouseButtons.Left ||
                (Math.Abs(e.X - origin.X) < SystemInformation.DragSize.Width &&
                 Math.Abs(e.Y - origin.Y) < SystemInformation.DragSize.Height)) return;
            drag = true;
            pressed = false;
            Capture = false;
            try { DoDragDrop(new DataObject("PCDeck.Action", DragType), DragDropEffects.Copy); }
            finally { drag = false; Fade(0); }
        };
    }

    protected override void OnClick(EventArgs e)
    {
        if (!drag) base.OnClick(e);
    }

    internal void Fade(float value)
    {
        start = amount;
        target = value;
        began = Environment.TickCount64;
        if (SystemInformation.IsMenuAnimationEnabled) timer.Start();
        else { amount = target; Invalidate(); }
    }

    private Color Blend(Color a, Color b) => Color.FromArgb(
        (int)(a.R + amount * (b.R - a.R)), (int)(a.G + amount * (b.G - a.G)), (int)(a.B + amount * (b.B - a.B)));

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 8 || Height < 8) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Canvas);
        bool key = style == DeckStyle.Key, empty = key && Text.Length == 0;
        bool group = style == DeckStyle.Group, primary = style == DeckStyle.Primary;
        int inset = pressed ? 3 : 1;
        int lift = key ? (int)Math.Round(amount * 2) : 0;
        var r = new Rectangle(inset, inset + (key ? 2 : 0) - lift, Width - inset * 2 - 1, Height - inset * 2 - (key ? 3 : 1));
        if (r.Width < 2 || r.Height < 2) return;
        int d = Math.Min(Math.Min(r.Width, r.Height), key ? 24 : 12);
        using var path = new GraphicsPath();
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        var idle = style switch
        {
            DeckStyle.Key => empty ? Color.FromArgb(32, 33, 35) : Color.FromArgb(50, 52, 56),
            DeckStyle.Group => Color.FromArgb(42, 43, 47),
            DeckStyle.Action => Rail,
            DeckStyle.Primary => Accent,
            _ => Raised
        };
        var fill = Blend(idle, primary ? Color.FromArgb(222, 255, 160) : Color.FromArgb(64, 68, 73));
        if (CaptionButton) fill = Blend(Rail, Symbol == "\uE8BB" ? Color.FromArgb(190, 49, 60) : Raised);
        if (HighlightReceiver) fill = Blend(Color.FromArgb(48, 59, 42), Color.FromArgb(65, 81, 50));
        using var brush = new SolidBrush(fill);
        g.FillPath(brush, path);
        if (key || (Focused && ShowFocusCues))
        {
            using var pen = new Pen(Focused && ShowFocusCues ? Accent :
                Blend(empty ? Color.FromArgb(75, 76, 80) : Color.FromArgb(98, 101, 107), Accent), 2);
            g.DrawPath(pen, path);
        }
        var ink = !Enabled ? Color.Gray : primary ? Rail : Color.WhiteSmoke;
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        void Draw(string text, Font font, Rectangle rect, Color color, bool center = true) =>
            TextRenderer.DrawText(g, text, font, rect, color, flags | (center ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left));
        if (key)
        {
            if (empty)
            {
                using var plus = new Font("Segoe UI Light", 20);
                Draw("+", plus, r, Blend(Color.FromArgb(89, 91, 97), Accent));
                return;
            }
            var area = Rectangle.Inflate(r, -4, -4);
            if (area.Width < 1 || area.Height < 1) return;
            if (Image is { } artwork)
            {
                float scale = Math.Min((float)area.Width / artwork.Width, (float)area.Height / artwork.Height);
                int w = (int)Math.Round(artwork.Width * scale), h = (int)Math.Round(artwork.Height * scale);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(artwork, new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
            }
            else if (Symbol == "▶")
            {
                int side = Math.Min(area.Width, area.Height);
                int x = area.Left + (area.Width - side) / 2;
                int y = area.Top + (area.Height - side) / 2;
                using var play = new SolidBrush(Accent);
                g.FillPolygon(play, new PointF[] {
                    new(x + side * .12f, y + side * .06f),
                    new(x + side * .90f, y + side * .50f),
                    new(x + side * .12f, y + side * .94f)
                });
            }
            else if (Symbol is { Length: > 0 } symbol)
            {
                var family = symbol[0] is >= '\uE000' and <= '\uF8FF' ? "Segoe MDL2 Assets" : "Segoe UI Symbol";
                using var sample = new Font(family, 64, GraphicsUnit.Pixel);
                var size = TextRenderer.MeasureText(g, symbol, sample, Size.Empty, flags & ~TextFormatFlags.EndEllipsis);
                float scale = Math.Min((float)area.Width / Math.Max(1, size.Width), (float)area.Height / Math.Max(1, size.Height));
                using var glyph = new Font(family, Math.Max(1, 64 * scale), GraphicsUnit.Pixel);
                Draw(symbol, glyph, r, Accent);
            }
            if (HasMenu)
            {
                using var dots = new SolidBrush(Muted);
                for (int i = 0; i < 3; i++) g.FillEllipse(dots, Width - 13 - 5 * i, r.Top + 9, 3, 3);
            }
            return;
        }
        using var icon = new Font("Segoe MDL2 Assets", CaptionButton ? 9 : 11);
        if (style is DeckStyle.Action or DeckStyle.Group)
        {
            if (HighlightReceiver)
            {
                Draw(Symbol!, icon, new Rectangle(12, 0, 22, Height), Accent);
                Draw(Text, Font, new Rectangle(44, 0, Width - 160, Height), Accent, false);
                if (!Expanded)
                {
                    using var hint = new Font("Segoe UI", 9);
                    Draw("Pair phone", hint, new Rectangle(Width - 119, 0, 85, Height), ForeColor);
                }
                Draw(Expanded ? "\uE70D" : "\uE76C", icon, new Rectangle(Width - 33, 0, 22, Height), Accent);
                return;
            }
            int x = group ? 12 : 26;
            Draw(Symbol ?? "", icon, new Rectangle(x, 0, 22, Height), group ? ink : Blend(Muted, Accent));
            Draw(Text, Font, new Rectangle(x + 32, 0, Width - x - 62, Height), group ? ink : Blend(Color.FromArgb(202, 204, 210), Color.White), false);
            if (group) Draw(Expanded ? "\uE70D" : "\uE76C", icon, new Rectangle(Width - 33, 0, 22, Height), Muted);
        }
        else if (Symbol != null && Text.Length == 0) Draw(Symbol, icon, r, ink);
        else Draw(Text, Font, r, ink);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}
