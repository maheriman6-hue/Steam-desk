using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PCDeck;

internal static class WindowsClipboard
{
    public static (bool Ok, string? Text, string[] Files) Read()
    {
        bool ok = true;
        string? text = null;
        string[] files = [];
        var thread = new Thread(() =>
        {
            try
            {
                text = Clipboard.ContainsText() ? Clipboard.GetText() : null;
                if (Clipboard.ContainsFileDropList())
                {
                    StringCollection drops = Clipboard.GetFileDropList();
                    files = drops.Cast<string>().ToArray();
                }
            }
            catch (Exception error) when (error is ExternalException or InvalidOperationException) { ok = false; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return (ok, text, files);
    }

    public static void SetText(string text)
    {
        var thread = new Thread(() =>
        {
            try { Clipboard.SetText(text); }
            catch (Exception error) when (error is ExternalException or InvalidOperationException) { }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
    }
}
