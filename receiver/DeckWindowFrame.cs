using System.Runtime.InteropServices;

namespace PCDeck;

internal sealed partial class DeckManager
{
    private const int Grip = 5;

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hwnd);

    // Reserve the full window for the dark UI and route edge and caption
    // hit tests to Windows for resizing and moving the window.
    protected override void WndProc(ref Message message)
    {
        const int calculateClient = 0x83, hitTest = 0x84;
        if (message.Msg == calculateClient && message.LParam != 0)
        {
            if (IsZoomed(message.HWnd))
            {
                var rect = Marshal.PtrToStructure<FrameBounds>(message.LParam);
                var work = Screen.FromRectangle(Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom)).WorkingArea;
                rect.Left = Math.Max(rect.Left, work.Left);
                rect.Top = Math.Max(rect.Top, work.Top);
                rect.Right = Math.Min(rect.Right, work.Right);
                rect.Bottom = Math.Min(rect.Bottom, work.Bottom);
                Marshal.StructureToPtr(rect, message.LParam, false);
            }
            message.Result = 0;
            return;
        }
        if (message.Msg == hitTest)
        {
            var point = PointToClient(new Point(unchecked((int)message.LParam)));
            bool resize = WindowState == FormWindowState.Normal;
            bool left = resize && point.X < Grip, right = resize && point.X >= ClientSize.Width - Grip;
            bool top = resize && point.Y < Grip, bottom = resize && point.Y >= ClientSize.Height - Grip;
            // HTTOPLEFT ... HTBOTTOMRIGHT, HTLEFT, HTRIGHT, HTCAPTION, HTCLIENT.
            message.Result = top ? left ? 13 : right ? 14 : 12 :
                bottom ? left ? 16 : right ? 17 : 15 :
                left ? 10 : right ? 11 : point.Y < Grip + 31 ? 2 : 1;
            return;
        }
        base.WndProc(ref message);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameBounds { public int Left, Top, Right, Bottom; }

    private sealed class CaptionStrip : Panel
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84) { m.Result = -1; return; } // Drag via the parent caption.
            base.WndProc(ref m);
        }
    }

    private void AddWindowBar()
    {
        Padding = new Padding(Grip);
        BackColor = DeckControl.Rail;
        var caption = new CaptionStrip { Dock = DockStyle.Top, Height = 31, BackColor = DeckControl.Rail };
        var minimize = Tool("Minimize", () => WindowState = FormWindowState.Minimized, "\uE921");
        var maximize = Tool("Maximize", () => WindowState = WindowState == FormWindowState.Maximized
            ? FormWindowState.Normal : FormWindowState.Maximized, "\uE922");
        var close = Tool("Close to tray", Close, "\uE8BB");
        var controls = new[] { minimize, maximize, close };
        foreach (var control in controls)
        {
            control.TabStop = false;
            control.Cursor = Cursors.Default;
            control.CaptionButton = true;
            tips.SetToolTip(control, control.AccessibleName);
        }
        caption.Controls.AddRange(controls);
        caption.Resize += (_, _) =>
        {
            for (int i = 0; i < controls.Length; i++)
                controls[i].SetBounds(caption.Width - (3 - i) * 44, 0, 44, 30);
        };
        Resize += (_, _) =>
        {
            bool full = WindowState == FormWindowState.Maximized;
            maximize.Symbol = full ? "\uE923" : "\uE922";
            maximize.AccessibleName = full ? "Restore" : "Maximize";
            tips.SetToolTip(maximize, maximize.AccessibleName);
            maximize.Invalidate();
        };
        Controls.Add(caption);
    }
}
