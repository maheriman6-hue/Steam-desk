using System.Runtime.InteropServices;

namespace PCDeck;

internal static class InputFocus
{
    private static readonly Guid CUIAutomationClsId = new("FF48DBA4-60EF-4201-AA87-54103EEF594E");
    private static readonly Guid IUIAutomationGuid = new("30CBE57D-D9D9-4E3A-9F54-09D2E2D901B6");

    [ComImport, Guid("30CBE57D-D9D9-4E3A-9F54-09D2E2D901B6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        int CompareElements(object element1, object element2, out bool equal);
        int CompareRuntimeIds(object runtimeId1, object runtimeId2, out bool equal);
        int GetRootElement(out IUIAutomationElement element);
        int ElementFromHandle(IntPtr hwnd, out IUIAutomationElement element);
        int ElementFromPoint(tagPOINT point, out IUIAutomationElement element);
        int GetFocusedElement(out IUIAutomationElement element);
    }

    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        int SetFocus();
        int GetRuntimeId(out object runtimeId);
        int FindFirst(int scope, object condition, out IUIAutomationElement element);
        int FindAll(int scope, object condition, out object found);
        int GetCurrentPropertyValue(int propertyId, out object value);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct tagPOINT { public int X, Y; }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint context,
        ref Guid iid, out IUIAutomation automation);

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
        try
        {
            Guid clsid = CUIAutomationClsId;
            Guid iid = IUIAutomationGuid;
            if (CoCreateInstance(ref clsid, IntPtr.Zero, 1, ref iid, out IUIAutomation automation) == 0 &&
                automation.GetFocusedElement(out IUIAutomationElement focused) == 0 &&
                focused.GetCurrentPropertyValue(30003, out object value) == 0)
            {
                int controlType = value is int number ? number : Convert.ToInt32(value);
                if (controlType is 50004 or 50030 or 50003) return true;
            }
        }
        catch (Exception error) when (error is InvalidOperationException or COMException or
            ArgumentException or InvalidCastException) { }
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
