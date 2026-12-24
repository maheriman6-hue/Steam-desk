namespace PCDeck;

internal sealed class MotionButton : Button
{
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 16 };
    private Color resting = Color.White;
    private bool hovering;
    private long started;
    private Color from;
    private bool menu;

    public MotionButton()
    {
        DoubleBuffered = true;
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
        FlatAppearance.BorderColor = Color.FromArgb(193, 204, 196);
        FlatAppearance.MouseDownBackColor = Color.FromArgb(193, 230, 126);
        ForeColor = Color.FromArgb(27, 47, 36);
        BackColor = FlatAppearance.MouseOverBackColor = resting;
        MouseEnter += (_, _) => Transition(true);
        MouseLeave += (_, _) => Transition(false);
        timer.Tick += (_, _) => Animate();
    }

    public void StyleTile(bool filled, bool hasMenu)
    {
        menu = hasMenu;
        resting = filled ? Color.FromArgb(233, 243, 231) : Color.FromArgb(249, 250, 249);
        BackColor = FlatAppearance.MouseOverBackColor = resting;
        Margin = new Padding(4);
    }

    private void Transition(bool inside)
    {
        hovering = inside;
        from = BackColor;
        started = Environment.TickCount64;
        timer.Start();
    }

    private void Animate()
    {
        var to = hovering ? Color.FromArgb(215, 246, 164) : resting;
        var t = Math.Min(1, (Environment.TickCount64 - started) / 115.0);
        int Mix(int a, int b) => (int)Math.Round(a + (b - a) * t);
        BackColor = FlatAppearance.MouseOverBackColor = Color.FromArgb(Mix(from.R, to.R), Mix(from.G, to.G), Mix(from.B, to.B));
        if (t >= 1) timer.Stop();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!menu) return;
        using var brush = new SolidBrush(Color.FromArgb(52, 105, 63));
        for (int i = 0; i < 3; i++) e.Graphics.FillEllipse(brush, Width - 12 - i * 6, 8, 4, 4);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}
