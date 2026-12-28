namespace PCDeck;

internal sealed record AppMenu(string Process, string[] Lines)
{
    public DeckAction? Command(int index)
    {
        if (index < 0 || index >= Lines.Length || index >= 24) return null;
        var parts = Lines[index].Split('=', 2, StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || parts[0].Length is 0 or > 36) return null;
        var keys = parts[1].Split('+', StringSplitOptions.TrimEntries);
        var action = new DeckAction("hotkey", keys, null, null, null, null, null);
        return ActionEngine.Valid(action) ? action : null;
    }

    public static AppMenu? For(DeckAction? action, string? displayName = null)
    {
        string? id = action?.Type switch
        {
            "launch" => Path.GetFileNameWithoutExtension(action.Path),
            "app" => action.Target,
            _ => null
        };
        return Preset(id) ?? (action?.Type == "app" ? Preset(displayName) : null);
    }

    private static AppMenu? Preset(string? id) => id?.ToLowerInvariant() switch
        {
            "chrome" or "google chrome" or "chrome.default" => Browser("chrome", "Incognito=Ctrl+Shift+N"),
            "msedge" or "microsoft edge" or "microsoft.microsoftedge.stable" => Browser("msedge", "InPrivate=Ctrl+Shift+N"),
            "firefox" or "mozilla firefox" or "308046b0af4a39cb" => Browser("firefox", "Private window=Ctrl+Shift+P"),
            "code" or "microsoft.visualstudiocode" or "visual studio code" => new("Code", [
                "Command palette=Ctrl+Shift+P", "Quick open=Ctrl+P", "New file=Ctrl+N", "Open file=Ctrl+O",
                "Save=Ctrl+S", "Close editor=Ctrl+W", "Find=Ctrl+F", "Replace=Ctrl+H",
                "Search files=Ctrl+Shift+F", "Go to line=Ctrl+G", "Definition=F12", "Rename symbol=F2",
                "Format file=Shift+Alt+F", "Sidebar=Ctrl+B", "Explorer=Ctrl+Shift+E", "Extensions=Ctrl+Shift+X",
                "Run debug=F5", "Stop debug=Shift+F5", "Breakpoint=F9", "Problems=Ctrl+Shift+M"]),
            "antigravity" or "antigravity.exe" or "antigravity ai" or "google antigravity" => new("Antigravity", [
                "Command palette=Ctrl+Shift+P", "Quick open=Ctrl+P", "New file=Ctrl+N", "Open file=Ctrl+O",
                "Save=Ctrl+S", "Close editor=Ctrl+W", "Find=Ctrl+F", "Replace=Ctrl+H",
                "Search files=Ctrl+Shift+F", "Go to line=Ctrl+G", "Go to symbol=Ctrl+Shift+O",
                "Definition=F12", "Rename symbol=F2", "Format file=Shift+Alt+F",
                "Sidebar=Ctrl+B", "Explorer=Ctrl+Shift+E", "Source control=Ctrl+Shift+G",
                "Terminal=Ctrl+`", "Run debug=F5", "Stop debug=Shift+F5", "Problems=Ctrl+Shift+M"]),
            "excel" or "microsoft.office.excel" => new("EXCEL", [
                "New workbook=Ctrl+N", "Save=Ctrl+S", "New sheet=Shift+F11", "Edit cell=F2",
                "Format cells=Ctrl+1", "Filter=Ctrl+Shift+L", "Fill down=Ctrl+D", "Create table=Ctrl+T"]),
            "word" or "winword" or "microsoft.office.winword" => new("WINWORD", [
                "New document=Ctrl+N", "Save=Ctrl+S", "Bold=Ctrl+B", "Italic=Ctrl+I",
                "Underline=Ctrl+U", "Center=Ctrl+E", "Page break=Ctrl+Enter", "Spelling=F7"]),
            _ => null
        };
    private static AppMenu Browser(string process, string privacy) => new(process, [
        "New tab=Ctrl+T", "Close tab=Ctrl+W", "Reopen tab=Ctrl+Shift+T", "Next tab=Ctrl+Tab",
        "Previous tab=Ctrl+Shift+Tab", "Last tab=Ctrl+9", "New window=Ctrl+N", privacy,
        "Back=Alt+Left", "Forward=Alt+Right", "Refresh=Ctrl+R", "Hard refresh=Ctrl+Shift+R",
        "Address bar=Ctrl+L", "Find=Ctrl+F", "Bookmark=Ctrl+D", "History=Ctrl+H",
        "Downloads=Ctrl+J", "Full screen=F11", "Print=Ctrl+P", "Developer tools=F12"]);
}
