namespace PCDeck;

// Keep native keyboard navigation, accessible values and selection events.
internal sealed class DeckPicker : ComboBox
{
    private bool hover;

    public DeckPicker()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
        FlatStyle = FlatStyle.Flat;
        ItemHeight = 23;
        DropDownWidth = 228;
        BackColor = DeckControl.Raised;
        ForeColor = Color.WhiteSmoke;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        MouseEnter += (_, _) => { hover = true; Invalidate(); };
        MouseLeave += (_, _) => { hover = false; Invalidate(); };
        SelectedIndexChanged += (_, _) => Invalidate();
        DropDownClosed += (_, _) => Invalidate();
        GotFocus += (_, _) => Invalidate();
        LostFocus += (_, _) => Invalidate();
    }

    private const TextFormatFlags Flags = TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine |
        TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(hover || DroppedDown ? Color.FromArgb(69, 71, 76) : BackColor);
        TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(6, 0, Width - 27, Height), ForeColor, Flags);
        using var pen = new Pen(hover || Focused ? DeckControl.Accent : DeckControl.Muted, 1.5f);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int x = Width - 15, y = Height / 2;
        e.Graphics.DrawLines(pen, new Point[] { new(x - 4, y - 2), new(x, y + 2), new(x + 4, y - 2) });
        if (Focused && ShowFocusCues) e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count) return;
        bool selected = e.State.HasFlag(DrawItemState.Selected);
        using var brush = new SolidBrush(selected ? DeckControl.Raised : DeckControl.Rail);
        e.Graphics.FillRectangle(brush, e.Bounds);
        var bounds = e.Bounds;
        bounds.Inflate(-4, 0);
        TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, bounds,
            selected ? DeckControl.Accent : ForeColor, Flags);
    }
}
