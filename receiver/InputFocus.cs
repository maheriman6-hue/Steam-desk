using System.Runtime.InteropServices;

namespace PCDeck;

internal static class InputFocus
{
    private const int ControlTypeId = 30003, ClassNameId = 30012, HasTextId = 30040, HasValueId = 30043, ReadOnlyId = 30046;
    private const int ComboBox = 50003, Edit = 50004, Custom = 50025, Group = 50026, Document = 50030;
    private static IUIAutomation? automation;

    [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        [PreserveSig] int CompareElements();
        [PreserveSig] int CompareRuntimeIds();
        [PreserveSig] int GetRootElement();
        [PreserveSig] int ElementFromHandle();
        [PreserveSig] int ElementFromPoint();
        [PreserveSig] int GetFocusedElement(out IUIAutomationElement? element);
    }

    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        [PreserveSig] int SetFocus();
        [PreserveSig] int GetRuntimeId();
        [PreserveSig] int FindFirst();
        [PreserveSig] int FindAll();
        [PreserveSig] int FindFirstBuildCache();
        [PreserveSig] int FindAllBuildCache();
        [PreserveSig] int BuildUpdatedCache();
        [PreserveSig] int GetCurrentPropertyValue(int propertyId, [MarshalAs(UnmanagedType.Struct)] out object? value);
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint context,
        ref Guid iid, out IUIAutomation? instance);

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

    public static bool TextInputActive() => FromAutomation() ?? FromWin32();

    private static bool? FromAutomation()
    {
        try
        {
            if (automation is null)
            {
                var clsid = new Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E");
                var iid = typeof(IUIAutomation).GUID;
                if (CoCreateInstance(ref clsid, IntPtr.Zero, 1, ref iid, out automation) != 0) return null;
            }
            if (automation!.GetFocusedElement(out var element) != 0 || element is null) return null;
            object? Get(int id) => element.GetCurrentPropertyValue(id, out var value) == 0 ? value : null;

            if (Get(ClassNameId) as string == "TermControl") return true;
            int type = Get(ControlTypeId) as int? ?? 0;
            bool hasValue = Get(HasValueId) is true;
            bool readOnly = hasValue && Get(ReadOnlyId) is true;
            bool hasText = Get(HasTextId) is true;
            return type switch
            {
                Edit => !readOnly,
                ComboBox => hasValue ? !readOnly : null,
                Document => hasValue ? !readOnly : hasText ? true : null,
                Group or Custom => hasText && hasValue && !readOnly ? true : null,
                _ => null
            };
        }
        catch (Exception error) when (error is COMException or InvalidCastException or ArgumentException or
            InvalidOperationException or UnauthorizedAccessException or TimeoutException)
        {
            automation = null;
            return null;
        }
    }

    private static bool FromWin32()
    {
        nint foreground = GetForegroundWindow();
        if (foreground == 0) return false;
        char[] window = new char[64];
        int windowLength = GetClassName(foreground, window, window.Length);
        if (new string(window, 0, Math.Max(windowLength, 0)) == "ConsoleWindowClass") return true;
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
