using System.Runtime.InteropServices;

namespace PCDeck;

internal static class InputFocus
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint CbSize;
        public uint Flags;
        public nint HwndActive;
        public nint HwndFocus;
        public nint HwndCapture;
        public nint HwndMenuOwner;
        public nint HwndMoveSize;
        public nint HwndCaret;
        public Rect RcCaret;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint hwnd, char[] name, int length);

    public static bool TextInputActive()
    {
        nint foreground = GetForegroundWindow();
        if (foreground == 0) return false;
        uint thread = GetWindowThreadProcessId(foreground, out _);
        if (thread == 0) return false;
        var info = new GuiThreadInfo { CbSize = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        if (!GetGUIThreadInfo(thread, ref info) || info.HwndFocus == 0) return false;

        char[] name = new char[128];
        int length = GetClassName(info.HwndFocus, name, name.Length);
        string className = length > 0 ? new string(name, 0, length) : "";
        if (className is "Edit" or "TextBox" or "RichEdit" or "RichEdit20W" or "RichEdit50W")
            return true;

        int caretWidth = info.RcCaret.Right - info.RcCaret.Left;
        int caretHeight = info.RcCaret.Bottom - info.RcCaret.Top;
        return caretWidth <= 16 && caretHeight >= 8 &&
            (info.Flags & 0x00000001) != 0;
    }
}
